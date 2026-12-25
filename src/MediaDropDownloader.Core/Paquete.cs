using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <param name="Nombre">Con «/», desde la carpeta del programa.</param>
public sealed record ArchivoPaquete(string Nombre, long Bytes, string Sha256);

/// <summary>
/// Lo que se firma de cada versión: cuál es, su ZIP y la lista cerrada de archivos que trae. Va en un archivo «.sig»: en la
/// primera línea la firma y debajo este contenido, tal cual se firmó. Quien no tenga la clave privada no puede hacer otro.
/// </summary>
public sealed partial record Paquete(string Producto, string Version, string Zip, long Bytes, string Sha256, IReadOnlyList<ArchivoPaquete> Archivos)
{
    /// <summary>Qué trae, en cada idioma: «es», «en»... Va también firmado, y se enseña como texto, sin enlaces.</summary>
    public Dictionary<string, string[]> Novedades { get; init; } = [];
    public IReadOnlyList<string> NovedadesEn(string idioma) => Novedades.GetValueOrDefault(idioma) ?? Novedades.GetValueOrDefault("en") ?? [];
    /// <summary>La carpeta que hay dentro del ZIP.</summary>
    public const string Carpeta = "Media Drop Downloader/";
    public const string Programa = "MediaDropDownloader.exe";
    const long Tope = 600L << 20;

    /// <summary>Los archivos que pone esta versión. publish.ps1 comprueba que la lista está al día.</summary>
    public static readonly IReadOnlyList<string> Propios =
    [
        Programa, "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "PresentationNative_cor3.dll", "vcruntime140_cor3.dll", "wpfgfx_cor3.dll", "LEEME.txt", "README.txt",
        "licenses/GPL-2.0.txt", "licenses/GPL-3.0.txt", "licenses/NET-ThirdParty.txt", "licenses/NET.txt", "licenses/OFL.txt"
    ];

    public static string NombreZip(string version) => $"Media-Drop-Downloader-{version}-win-x64-app.zip";

    // Ni bin, ni data, ni downloads, ni salir de la carpeta: aunque lo firmado lo pidiera, no se escribe ahí.
    [GeneratedRegex(@"^(MediaDropDownloader\.exe|\w[\w.-]*_cor3\.dll|LEEME\.txt|README\.txt|licenses/\w[\w.-]*\.txt)\z", RegexOptions.ECMAScript)] private static partial Regex Sitios();
    public static bool Admitido(string nombre) => Sitios().IsMatch(nombre) && !nombre.Contains("..");

    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}\z", RegexOptions.ECMAScript)] private static partial Regex Numero();
    public static bool EsVersion(string v) => Numero().IsMatch(v);

    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex Suma();

    bool Valido => Producto == Idiomas.Aplicacion && EsVersion(Version) && Zip == NombreZip(Version) && Bytes is > 0 and < Tope && Suma().IsMatch(Sha256)
        && Archivos.All(a => Admitido(a.Nombre) && a.Bytes >= 0 && Suma().IsMatch(a.Sha256)) && Archivos.Sum(a => a.Bytes) < Tope
        && Novedades.Values.All(n => n.Length <= 12 && n.All(t => t.Length <= 300))
        && Archivos.Select(a => a.Nombre.ToLowerInvariant()).Distinct().Count() == Archivos.Count && Archivos.Any(a => a.Nombre == Programa);

    static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Firmar(ECDsa privada)
    {
        if (!Valido) throw new InvalidOperationException("Hay algo en el paquete que la aplicación rechazaría.");
        string texto = JsonSerializer.Serialize(this, Formato);
        return Convert.ToBase64String(privada.SignData(Encoding.UTF8.GetBytes(texto), HashAlgorithmName.SHA256)) + "\n" + texto;
    }

    /// <summary>Null si no lo ha firmado el dueño de esa clave, o si dice algo que no debería.</summary>
    public static Paquete? Leer(string firmado, string clavePublica)
    {
        int n = firmado.IndexOf('\n');
        if (n <= 0) return null;
        try
        {
            using var clave = ECDsa.Create();
            clave.ImportSubjectPublicKeyInfo(Convert.FromBase64String(clavePublica), out _);
            string texto = firmado[(n + 1)..];
            if (!clave.VerifyData(Encoding.UTF8.GetBytes(texto), Convert.FromBase64String(firmado[..n]), HashAlgorithmName.SHA256)) return null;
            return JsonSerializer.Deserialize<Paquete>(texto) is { Archivos: not null, Novedades: not null } p && p.Valido ? p : null;
        }
        catch (Exception e) when (e is FormatException or CryptographicException or JsonException or NullReferenceException) { return null; }
    }

    /// <summary>La pública, la que lleva dentro la aplicación.</summary>
    public static string Clave { get; } = LeerClave();
    static string LeerClave()
    {
        using var s = typeof(Paquete).Assembly.GetManifestResourceStream("update-key.txt")!;
        return new StreamReader(s).ReadToEnd().Trim();
    }

    public static string SumaDe(string archivo) { using var f = File.OpenRead(archivo); return Convert.ToHexStringLower(SHA256.HashData(f)); }

    /// <summary>Si en esa carpeta están todos los archivos, enteros y sin tocar.</summary>
    public bool Entero(string carpeta) => Archivos.All(a => new FileInfo(Path.Combine(carpeta, a.Nombre)) is { Exists: true } f && f.Length == a.Bytes && SumaDe(f.FullName) == a.Sha256);
}
