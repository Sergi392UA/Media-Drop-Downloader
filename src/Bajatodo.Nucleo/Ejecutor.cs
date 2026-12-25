using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Bajatodo.Nucleo;

public sealed record Salida(int Codigo, string Texto, string Errores, bool Agotado = false);

/// <summary>Lanza un motor como programa externo y recoge lo que escribe.</summary>
public sealed class Ejecutor(string carpetaTemporal)
{
    public async Task<Salida> Lanzar(string programa, IEnumerable<string> argumentos, string? carpetaTrabajo = null,
        TimeSpan? limite = null, Action<string>? alLeer = null, CancellationToken cancelar = default)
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
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(cancelar, reloj.Token);
        using var trabajo = new TrabajoWindows();
        using var p = new Process { StartInfo = psi };
        // Falta el archivo, o un antivirus no lo deja abrir.
        try { p.Start(); }
        catch (Win32Exception e) { return new Salida(-1, "", $"ERROR: motor no disponible: {Path.GetFileName(programa)}: {e.Message}"); }
        trabajo.Agregar(p);
        p.StandardInput.Close(); // Ningún motor debe quedarse esperando a que alguien escriba.

        using var _ = parar.Token.Register(trabajo.CerrarTodo);
        var salida = Leer(p.StandardOutput, alLeer);
        var errores = Leer(p.StandardError, null);
        await p.WaitForExitAsync(CancellationToken.None);
        trabajo.CerrarTodo(); // Si queda algún hijo suelto, se cierra también.
        await Task.WhenAll(salida, errores);
        cancelar.ThrowIfCancellationRequested();
        return new Salida(p.ExitCode, salida.Result, errores.Result, reloj.IsCancellationRequested);
    }

    static async Task<string> Leer(StreamReader r, Action<string>? alLeer)
    {
        var sb = new StringBuilder();
        while (await r.ReadLineAsync() is { } l)
        {
            alLeer?.Invoke(l);
            sb.Append(l).Append('\n');
        }
        return sb.ToString();
    }
}
