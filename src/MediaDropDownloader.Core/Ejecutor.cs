using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MediaDropDownloader.Core;

public sealed record Salida(int Codigo, string Texto, string Errores, bool Agotado = false);

/// <summary>Lanza un motor como programa externo y recoge lo que escribe.</summary>
public sealed class Ejecutor(string carpetaTemporal)
{
    readonly SemaphoreSlim puerta = new(1);
    readonly CancellationTokenSource cierre = new();
    int enMarcha;

    /// <summary>Para lo que quede en marcha y espera a que se borren sus carpetas temporales. Después no arranca nada más.</summary>
    public async Task Cerrar()
    {
        cierre.Cancel();
        for (int i = 0; i < 50 && Volatile.Read(ref enMarcha) > 0; i++) await Task.Delay(100);
    }

    /// <summary>Espera a que no haya ningún motor en marcha y, mientras se cambia el archivo, no deja arrancar otro.</summary>
    internal async Task SinMotoresEnMarcha(Action hacer)
    {
        await puerta.WaitAsync();
        try
        {
            for (int i = 0; Volatile.Read(ref enMarcha) > 0; i++)
                if (i == 100) throw new ErrorActualizacion(Tr("Hay un motor trabajando. Espera a que termine y vuelve a intentarlo."));
                else await Task.Delay(100);
            hacer();
        }
        finally { puerta.Release(); }
    }

    /// <param name="enBruto">Para lo que no es texto, como imágenes o sonido: lee la salida tal como llega. Si acaba antes, se para el programa.</param>
    public async Task<Salida> Lanzar(string programa, IEnumerable<string> argumentos, string? carpetaTrabajo = null,
        TimeSpan? limite = null, Action<string>? alLeer = null, CancellationToken cancelar = default, Func<Stream, Task>? enBruto = null)
    {
        await puerta.WaitAsync(cancelar);
        if (cierre.IsCancellationRequested) { puerta.Release(); throw new OperationCanceledException(cierre.Token); }
        Interlocked.Increment(ref enMarcha);
        puerta.Release();
        try { return await Ejecutar(programa, argumentos, carpetaTrabajo, limite, alLeer, enBruto, cancelar); }
        finally { Interlocked.Decrement(ref enMarcha); }
    }

    async Task<Salida> Ejecutar(string programa, IEnumerable<string> argumentos, string? carpetaTrabajo,
        TimeSpan? limite, Action<string>? alLeer, Func<Stream, Task>? enBruto, CancellationToken cancelar)
    {
        // Una carpeta TEMP por proceso: yt-dlp copia ahí las cookies y, si se le mata, no las borra.
        using var tmp = new CarpetaTemporal(carpetaTemporal);
        var psi = new ProcessStartInfo(programa)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = carpetaTrabajo ?? tmp.Ruta,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in argumentos) psi.ArgumentList.Add(a);
        psi.Environment["TEMP"] = psi.Environment["TMP"] = tmp.Ruta;
        psi.Environment["DENO_DIR"] = Path.Combine(tmp.Ruta, "deno");
        psi.Environment["PYTHONUTF8"] = "1"; // gallery-dl no tiene --encoding.

        using var reloj = new CancellationTokenSource(limite ?? Timeout.InfiniteTimeSpan);
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(cancelar, reloj.Token, cierre.Token);
        using var trabajo = new TrabajoWindows();
        using var p = new Process { StartInfo = psi };
        // Falta el archivo, o un antivirus no lo deja abrir.
        try { p.Start(); }
        catch (Win32Exception e) { return new Salida(-1, "", $"ERROR: motor no disponible: {Path.GetFileName(programa)}: {e.Message}"); }
        trabajo.Agregar(p);
        p.StandardInput.Close(); // Ningún motor debe quedarse esperando a que alguien escriba.

        using var _ = parar.Token.Register(trabajo.CerrarTodo);
        var salida = enBruto is null ? Leer(p.StandardOutput, alLeer) : EnBruto();
        async Task<string> EnBruto()
        {
            try { await enBruto(p.StandardOutput.BaseStream); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
            finally { trabajo.CerrarTodo(); }
            return "";
        }
        var errores = Leer(p.StandardError, null);
        await p.WaitForExitAsync(CancellationToken.None);
        trabajo.CerrarTodo(); // Si queda algún hijo suelto, se cierra también.
        await Task.WhenAll(salida, errores);
        cancelar.ThrowIfCancellationRequested();
        cierre.Token.ThrowIfCancellationRequested();
        return new Salida(p.ExitCode, salida.Result, errores.Result, reloj.IsCancellationRequested);
    }

    static async Task<string> Leer(StreamReader r, Action<string>? alLeer)
    {
        var sb = new StringBuilder();
        while (await r.ReadLineAsync() is { } l)
        {
            // Lo que ya se lee sobre la marcha no se guarda: un directo escribe durante horas.
            if (alLeer != null) alLeer(l); else sb.Append(l).Append('\n');
        }
        return sb.ToString();
    }
}
