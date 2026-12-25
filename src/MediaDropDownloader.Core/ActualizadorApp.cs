using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MediaDropDownloader.Core;

public enum PasoActualizar { Descargar, Comprobar, Guardar, Cambiar }

/// <summary>
/// Busca, baja y deja preparada la versión nueva de la propia aplicación. Solo habla con GitHub y solo acepta lo que venga firmado.
/// Los archivos no los cambia ella: con la aplicación abierta, Windows no deja. Lo hace <see cref="Relevo"/> desde la copia guardada.
/// </summary>
public class ActualizadorApp(string raiz, HttpMessageHandler? red = null, string? version = null, string? clave = null)
{
    const string Repositorio = "Sergi392UA/Media-Drop-Downloader";
    public const string Pagina = "https://github.com/" + Repositorio + "/releases";
    static readonly string[] Servidores = ["api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    // Las redirecciones se siguen a mano, para mirar a dónde llevan.
    readonly HttpClient web = new(red ?? Red())
    { Timeout = TimeSpan.FromMinutes(20), DefaultRequestHeaders = { { "User-Agent", "descargador-portable/1.0" } } };

    static HttpMessageHandler Red() =>
#if SERVIDOR_DE_PRUEBA
        new ServidorDePrueba();
#else
        new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false };
#endif

    public string Version { get; } = version ?? typeof(ActualizadorApp).Assembly.GetName().Version!.ToString(3);
    public Cambio Cambio { get; } = new(raiz);

    // ---------- Buscar ----------

    /// <summary>La versión publicada, si es posterior a esta. Null si no hay nada nuevo.</summary>
    /// <returns>Lo firmado, tal cual: así se puede guardar y volver a comprobar.</returns>
    public async Task<string?> Buscar(CancellationToken cancelar = default)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Pedir($"https://api.github.com/repos/{Repositorio}/releases/latest", 4 << 20, cancelar));
            string v = doc.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v');
            if (!Paquete.EsVersion(v) || !Actualizador.EsPosterior(v, Version)) return null;
            string firmado = Encoding.UTF8.GetString(await Pedir($"{Pagina}/download/v{v}/{Paquete.NombreZip(v)}.sig", 256 << 10, cancelar));
            return Leer(firmado)?.Version == v ? firmado : throw new ErrorActualizacion(Tr("La versión {0} no lleva la firma de esta aplicación. No se va a instalar.", v));
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { throw new ErrorActualizacion(Tr("La publicación en GitHub está incompleta. Prueba más tarde.")); }
        catch (Exception e) when (e is HttpRequestException or IOException || e is TaskCanceledException && !cancelar.IsCancellationRequested) { throw new ErrorActualizacion(Tr("No se ha podido consultar GitHub. Revisa tu internet.")); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or NullReferenceException) { throw new ErrorActualizacion(Tr("GitHub ha contestado algo inesperado.")); }
    }

    /// <summary>Null si la firma no vale o si ya no es más nueva que esta.</summary>
    public Paquete? Leer(string? firmado) => firmado != null && Paquete.Leer(firmado, clave ?? Paquete.Clave) is { } p && Actualizador.EsPosterior(p.Version, Version) ? p : null;

    static bool Oficial(Uri u) => u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && Servidores.Contains(u.Host);

    async Task<HttpResponseMessage> Abrir(string direccion, CancellationToken cancelar)
    {
        var u = new Uri(direccion);
        for (int saltos = 0; saltos < 6; saltos++)
        {
            if (!Oficial(u)) break;
            var r = await web.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, cancelar);
            if ((int)r.StatusCode is 301 or 302 or 303 or 307 or 308 && r.Headers.Location is { } l) { r.Dispose(); u = new(u, l); continue; }
            if (r.IsSuccessStatusCode) return r;
            using (r) r.EnsureSuccessStatusCode();
        }
        throw new ErrorActualizacion(Tr("La dirección de descarga no es la oficial."));
    }

    async Task<byte[]> Pedir(string direccion, int tope, CancellationToken cancelar)
    {
        using var r = await Abrir(direccion, cancelar);
        await using var de = await r.Content.ReadAsStreamAsync(cancelar);
        using var m = new MemoryStream();
        await Pasar(de, m, tope, null, cancelar);
        return m.ToArray();
    }

    /// <summary>Nunca escribe más de lo anunciado: lo que sobre es que no es lo que se esperaba.</summary>
    static async Task Pasar(Stream de, Stream a, long tope, Action<double>? alAvanzar, CancellationToken cancelar)
    {
        var trozo = new byte[128 << 10];
        long hecho = 0, avisado = 0;
        for (int n; (n = await de.ReadAsync(trozo, cancelar)) > 0;)
        {
            if ((hecho += n) > tope) throw new ErrorActualizacion(NoCoincide);
            await a.WriteAsync(trozo.AsMemory(0, n), cancelar);
            if (hecho - avisado > tope / 100) { avisado = hecho; alAvanzar?.Invoke((double)hecho / tope); }
        }
    }
    static string NoCoincide => Tr("Lo descargado no es lo que se publicó. Se ha tirado.");

    // ---------- Preparar ----------

    /// <summary>Baja la versión, la comprueba, prueba que arranca y guarda la actual. No cambia nada de la que está en uso.</summary>
    /// <param name="copiarHistorial">Guarda en ese archivo una copia del historial, que está abierto.</param>
    public async Task Preparar(string firmado, string datos, Action<string> copiarHistorial, IReadOnlyList<string> argumentos, Action<PasoActualizar, double> alAvanzar, CancellationToken cancelar)
    {
        var p = Leer(firmado) ?? throw new ErrorActualizacion(Tr("Esa versión no lleva la firma de esta aplicación. No se va a instalar."));
        if (!Paquete.Propios.Where(f => !f.EndsWith(".txt")).All(f => File.Exists(Path.Combine(raiz, f)))) throw new ErrorActualizacion(Tr("A esta copia le faltan archivos, así que no se puede actualizar sola. Descarga el ZIP completo."));
        if (OtraVentana()) throw new ErrorActualizacion(Tr("Hay otra ventana de la aplicación abierta. Ciérrala y vuelve a intentarlo."));
        string zip = Path.Combine(Cambio.Carpeta, "download.zip");
        try
        {
            long hace = p.Bytes + p.Archivos.Sum(a => a.Bytes) + Paquete.Propios.Select(f => new FileInfo(Path.Combine(raiz, f))).Where(f => f.Exists).Sum(f => f.Length) + (200 << 20);
            if (Libre() is { } libre && libre < hace) throw new ErrorActualizacion(Tr("No hay sitio en el disco: hacen falta {0} MB libres.", hace >> 20));
            using var cerrojo = Cambio.Coger("prepare") ?? throw new ErrorActualizacion(Cambio.Cogida("prepare") ? Tr("Hay otra ventana de la aplicación abierta. Ciérrala y vuelve a intentarlo.") : NoDeja);
            try
            {
                alAvanzar(PasoActualizar.Descargar, 0);
                using (var r = await Abrir($"{Pagina}/download/v{p.Version}/{p.Zip}", cancelar))
                await using (var de = await r.Content.ReadAsStreamAsync(cancelar))
                await using (var a = File.Create(zip)) await Pasar(de, a, p.Bytes, x => alAvanzar(PasoActualizar.Descargar, x), cancelar);

                alAvanzar(PasoActualizar.Comprobar, 0);
                await Sacar(zip, p, cancelar);
                File.WriteAllText(Cambio.Firma, firmado);
                if (!await Arranca(Path.Combine(Cambio.Nueva, Paquete.Programa), cancelar)) throw new ErrorActualizacion(Tr("La versión nueva no arranca en este equipo. Se queda la que tienes."));

                alAvanzar(PasoActualizar.Guardar, 0);
                await Task.Run(() =>
                {
                    var viejos = Cambio.GuardarPrograma(p.Archivos.Select(a => a.Nombre));
                    cancelar.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(Cambio.CopiaDatos);
                    copiarHistorial(Path.Combine(Cambio.CopiaDatos, "history.db"));
                    if (Path.Combine(datos, "settings.json") is var s && File.Exists(s)) File.Copy(s, Path.Combine(Cambio.CopiaDatos, "settings.json"), true);
                    Cambio.Escribir(new(Version, p.Version, PasoCambio.Lista) { Viejos = viejos, Datos = RutaGuardada.De(datos, raiz), Argumentos = [.. argumentos] });
                }, cancelar);
            }
            finally { try { File.Delete(zip); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }
        catch (HttpRequestException) { throw new ErrorActualizacion(Tr("Se ha cortado la descarga.")); }
        catch (TaskCanceledException) when (!cancelar.IsCancellationRequested) { throw new ErrorActualizacion(Tr("La descarga ha tardado demasiado.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new ErrorActualizacion(NoDeja); }
        catch (InvalidDataException) { throw new ErrorActualizacion(NoCoincide); }
    }
    static string NoDeja => Tr("Windows no ha dejado escribir en la carpeta de la aplicación. Puede que sea el antivirus o que no quede sitio.");

    /// <summary>Saca del ZIP solo lo que dice la firma, con esos nombres. Si trae algo más, o algo distinto, no vale nada.</summary>
    async Task Sacar(string zip, Paquete p, CancellationToken cancelar)
    {
        if (new FileInfo(zip).Length != p.Bytes || await Task.Run(() => Paquete.SumaDe(zip), cancelar) != p.Sha256) throw new ErrorActualizacion(NoCoincide);
        if (Directory.Exists(Cambio.Nueva)) Directory.Delete(Cambio.Nueva, true);
        var esperados = p.Archivos.ToDictionary(a => Paquete.Carpeta + a.Nombre);
        using var z = ZipFile.OpenRead(zip);
        if (z.Entries.Count != esperados.Count) throw new ErrorActualizacion(NoCoincide);
        foreach (var e in z.Entries)
        {
            if (!esperados.Remove(e.FullName, out var a)) throw new ErrorActualizacion(NoCoincide);
            string f = Path.Combine(Cambio.Nueva, a.Nombre);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            await using (var de = e.Open()) await using (var hacia = File.Create(f)) await Pasar(de, hacia, a.Bytes, null, cancelar);
        }
        if (!await Task.Run(() => p.Entero(Cambio.Nueva), cancelar)) throw new ErrorActualizacion(NoCoincide);
    }

    long? Libre() { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(raiz))!).AvailableFreeSpace; } catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; } }

    protected virtual bool OtraVentana() => Relevo.Abiertas(raiz).Any();

    /// <summary>Se abre un momento, sin ventana y sin tocar los datos, para ver si en este Windows funciona.</summary>
    protected virtual async Task<bool> Arranca(string programa, CancellationToken cancelar)
    {
        try
        {
            using var x = Process.Start(new ProcessStartInfo(programa, [Relevo.Probar]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(programa) })!;
            using var plazo = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
            plazo.CancelAfter(TimeSpan.FromSeconds(90));
            try { await x.WaitForExitAsync(plazo.Token); return x.ExitCode == Relevo.Bien; }
            catch (OperationCanceledException) { try { x.Kill(true); x.WaitForExit(5000); } catch (InvalidOperationException) { } cancelar.ThrowIfCancellationRequested(); return false; }
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // No lo deja abrir, o no es un programa.
    }

    /// <summary>Deja el cambio en manos de la copia guardada. Si devuelve true, hay que cerrar la aplicación.</summary>
    /// <param name="que"><see cref="Relevo.Aplicar"/> o <see cref="Relevo.Volver"/>.</param>
    public virtual async Task<bool> Relevar(string que)
    {
        if (que == Relevo.Volver && (Cambio.Leer() is not { } e || !await Task.Run(() => Cambio.SePuedeVolver(e)))) return false;
        return await Task.Run(() => Relevo.Empezar(Cambio, que));
    }
}
