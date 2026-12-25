using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

public sealed record MotorExterno(string Nombre, string Para, params string[] Archivos);

/// <summary>Una versión publicada: qué se baja y dónde está su suma SHA-256.</summary>
public sealed record Publicacion(string Version, Uri Archivo, Uri Suma);

public sealed class ErrorActualizacion(string mensaje) : Exception(mensaje);

/// <summary>
/// Actualiza los motores solo desde sus publicaciones oficiales. Cada archivo se comprueba con su SHA-256,
/// se prueba antes de ponerlo en su sitio y la versión que había se guarda en bin/previous.
/// </summary>
public partial class Actualizador(Motores motores, HttpMessageHandler? red = null)
{
    public static readonly IReadOnlyList<MotorExterno> Todos =
    [
        new("yt-dlp", Frase("vídeo y audio"), "yt-dlp.exe"), new("gallery-dl", Frase("fotos y álbumes"), "gallery-dl.exe"),
        new("FFmpeg", Frase("conversión"), "ffmpeg.exe", "ffprobe.exe"), new("Deno", Frase("ayuda con YouTube"), "deno.exe")
    ];

    readonly HttpClient web = new(red ?? new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromMinutes(20), DefaultRequestHeaders = { { "User-Agent", "descargador-portable/1.0" } }
    };
    string Bin => motores.Sitio.Motores;
    string Anterior => Path.Combine(Bin, "previous");

    [GeneratedRegex(@"\d+(?:\.\d+)+")] private static partial Regex Numeros();
    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")] private static partial Regex Suma();

    // ---------- Versiones ----------

    public Task<string?> Instalada(MotorExterno m) => LeerVersion(Path.Combine(Bin, m.Archivos[0]));
    public async Task<string?> Guardada(MotorExterno m) =>
        m.Archivos.All(f => File.Exists(Path.Combine(Anterior, f))) ? await LeerVersion(Path.Combine(Anterior, m.Archivos[0])) : null;

    /// <summary>Ejecuta el programa para que diga su versión. Null si falta o no funciona.</summary>
    protected virtual async Task<string?> LeerVersion(string programa)
    {
        if (!File.Exists(programa)) return null;
        bool ff = Path.GetFileName(programa).StartsWith("ff");
        var s = await motores.Ejecutor.Lanzar(programa, [ff ? "-version" : "--version"], limite: TimeSpan.FromSeconds(40));
        return s.Codigo == 0 && Numeros().Match(s.Texto) is { Success: true } n ? n.Value : null;
    }

    /// <summary>Compara por números: 1.32.10 es posterior a 1.32.9.</summary>
    public static bool EsPosterior(string nueva, string? actual)
    {
        if (actual is null) return true;
        int[] a = Partes(nueva), b = Partes(actual);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
        static int[] Partes(string v) => [.. v.Split('.').Select(p => int.TryParse(p, out int n) ? n : 0)];
    }

    /// <summary>Pregunta por la última versión estable. No descarga el motor.</summary>
    public async Task<Publicacion> Ultima(MotorExterno m, CancellationToken cancelar = default)
    {
        try
        {
            if (m.Nombre == "FFmpeg")
            {
                const string b = "https://www.gyan.dev/ffmpeg/builds/";
                string v = Numeros().Match(await web.GetStringAsync(b + "release-version", cancelar)).Value;
                return v.Length > 0 ? new(v, new(b + "ffmpeg-release-essentials.zip"), new(b + "ffmpeg-release-essentials.zip.sha256"))
                    : throw new ErrorActualizacion(Tr("La página de FFmpeg no dice su versión."));
            }
            var (api, archivo, suma) = m.Nombre switch
            {
                "yt-dlp" => ("https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest", "yt-dlp.exe", "SHA2-256SUMS"),
                "gallery-dl" => ("https://codeberg.org/api/v1/repos/mikf/gallery-dl/releases/latest", "gallery-dl.exe", "SHA256SUMS"),
                _ => ("https://api.github.com/repos/denoland/deno/releases/latest", "deno-x86_64-pc-windows-msvc.zip", "deno-x86_64-pc-windows-msvc.zip.sha256sum")
            };
            using var doc = JsonDocument.Parse(await web.GetStringAsync(api, cancelar));
            var piezas = doc.RootElement.GetProperty("assets").EnumerateArray()
                .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("browser_download_url").GetString()!);
            string version = Numeros().Match(doc.RootElement.GetProperty("tag_name").GetString()!).Value;
            if (version.Length == 0 || !piezas.TryGetValue(archivo, out var u) || !piezas.TryGetValue(suma, out var s))
                throw new ErrorActualizacion(Tr("La publicación de {0} no trae el archivo de Windows o su suma de comprobación.", m.Nombre));
            return new(version, Oficial(u, api), Oficial(s, api));
        }
        catch (HttpRequestException) { throw new ErrorActualizacion(Tr("No se ha podido consultar la página de {0}. Revisa tu internet.", m.Nombre)); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new ErrorActualizacion(Tr("La página de {0} ha contestado algo inesperado.", m.Nombre)); }
    }

    /// <summary>La descarga tiene que estar en el mismo sitio oficial que la publicación, y con conexión cifrada.</summary>
    static Uri Oficial(string direccion, string api)
    {
        string sitio = new Uri(api).Host == "api.github.com" ? "github.com" : new Uri(api).Host;
        var u = new Uri(direccion);
        return u.Scheme == Uri.UriSchemeHttps && u.Host == sitio ? u : throw new ErrorActualizacion(Tr("La dirección de descarga no es la oficial."));
    }

    // ---------- Instalar ----------

    public async Task Instalar(MotorExterno m, Publicacion p, Action<double>? alAvanzar = null, CancellationToken cancelar = default)
    {
        using var tmp = new CarpetaTemporal(motores.Sitio.Temporal);
        string bajado = Path.Combine(tmp.Ruta, "bajado");
        try
        {
            string suma = LeerSuma(await web.GetStringAsync(p.Suma, cancelar), Path.GetFileName(p.Archivo.AbsolutePath))
                ?? throw new ErrorActualizacion(Tr("No se ha encontrado la suma de comprobación de {0}. No se ha cambiado nada.", m.Nombre));
            await Bajar(p.Archivo, bajado, alAvanzar, cancelar);
            await using var f = File.OpenRead(bajado);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(f, cancelar)).Equals(suma, StringComparison.OrdinalIgnoreCase))
                throw new ErrorActualizacion(Tr("El archivo de {0} no coincide con su suma de comprobación. Se ha descartado y no se ha cambiado nada.", m.Nombre));
        }
        catch (HttpRequestException) { throw new ErrorActualizacion(Tr("Se ha cortado la descarga de {0}. No se ha cambiado nada.", m.Nombre)); }
        catch (TaskCanceledException) when (!cancelar.IsCancellationRequested) { throw new ErrorActualizacion(Tr("{0} ha tardado demasiado. No se ha cambiado nada.", m.Nombre)); }

        string nuevos = Directory.CreateDirectory(Path.Combine(tmp.Ruta, "nuevos")).FullName;
        if (!p.Archivo.AbsolutePath.EndsWith(".zip")) File.Move(bajado, Path.Combine(nuevos, m.Archivos[0]));
        else
        {
            using var zip = ZipFile.OpenRead(bajado);
            // Solo se saca lo que hace falta, y con el nombre que ponemos nosotros.
            foreach (var a in m.Archivos)
                (zip.Entries.FirstOrDefault(e => e.Name == a) ?? throw new ErrorActualizacion(Tr("Falta {0} en lo descargado. No se ha cambiado nada.", a)))
                    .ExtractToFile(Path.Combine(nuevos, a));
        }
        // Se prueba antes de sustituir al que funciona.
        foreach (var a in m.Archivos)
            if (await LeerVersion(Path.Combine(nuevos, a)) is null)
                throw new ErrorActualizacion(Tr("La versión nueva de {0} no arranca en este equipo. Se queda la que había.", m.Nombre));
        await Cambiar(m, nuevos);
    }

    /// <summary>Vuelve a la versión guardada; la que se quita queda guardada en su lugar.</summary>
    public async Task Restaurar(MotorExterno m)
    {
        using var tmp = new CarpetaTemporal(motores.Sitio.Temporal);
        foreach (var a in m.Archivos) File.Copy(Path.Combine(Anterior, a), Path.Combine(tmp.Ruta, a));
        await Cambiar(m, tmp.Ruta);
    }

    Task Cambiar(MotorExterno m, string nuevos) => motores.Ejecutor.SinMotoresEnMarcha(() =>
    {
        Directory.CreateDirectory(Anterior);
        var hechos = new List<string>();
        try
        {
            foreach (var a in m.Archivos)
            {
                string actual = Path.Combine(Bin, a);
                if (File.Exists(actual)) File.Move(actual, Path.Combine(Anterior, a), overwrite: true);
                hechos.Add(a);
                File.Move(Path.Combine(nuevos, a), actual);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var a in hechos)
                if (File.Exists(Path.Combine(Anterior, a))) File.Move(Path.Combine(Anterior, a), Path.Combine(Bin, a), overwrite: true);
            throw new ErrorActualizacion(Tr("Windows no ha dejado cambiar {0}. Se queda la versión que había.", m.Nombre));
        }
    });

    async Task Bajar(Uri u, string archivo, Action<double>? alAvanzar, CancellationToken cancelar)
    {
        using var r = await web.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, cancelar);
        r.EnsureSuccessStatusCode();
        double? total = r.Content.Headers.ContentLength;
        await using var de = await r.Content.ReadAsStreamAsync(cancelar);
        await using var a = File.Create(archivo);
        var trozo = new byte[128 * 1024];
        long hecho = 0, avisado = 0;
        for (int n; (n = await de.ReadAsync(trozo, cancelar)) > 0;)
        {
            await a.WriteAsync(trozo.AsMemory(0, n), cancelar);
            hecho += n;
            if (total is > 0 && hecho - avisado > total / 100) { avisado = hecho; alAvanzar?.Invoke(hecho / total.Value); }
        }
    }

    /// <summary>Cada proyecto publica la suma a su manera: una lista con nombres, o una sola.</summary>
    public static string? LeerSuma(string texto, string archivo)
    {
        foreach (var l in texto.Split('\n'))
            if (l.Trim().Split([' ', '*', '\t'], StringSplitOptions.RemoveEmptyEntries) is [var s, var n] && n == archivo && Suma().IsMatch(s)) return s;
        var todas = Suma().Matches(texto).Select(x => x.Value).Distinct().ToArray();
        return todas.Length == 1 ? todas[0] : null;
    }
}
