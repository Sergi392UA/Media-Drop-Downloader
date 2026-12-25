using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>Un navegador del que se puede tomar la sesión. Todos menos Firefox guardan las cookies como Chromium.</summary>
/// <param name="Raices">Las carpetas donde puede tener sus perfiles.</param>
public sealed record Navegador(string Id, string Nombre, IReadOnlyList<string> Raices)
{
    public bool EsFirefox => Id == "firefox";
    public override string ToString() => Nombre;

    /// <summary>El perfil que se ha usado más recientemente, o null si no hay ninguno.</summary>
    public string? Perfil()
    {
        try
        {
            // Opera guardaba su único perfil directamente en la raíz.
            return Raices.Where(Directory.Exists).SelectMany(r => Directory.EnumerateDirectories(r).Append(r)).Where(d => Cookies(d) != null)
                .MaxBy(d => new[] { Cookies(d)!, Cookies(d) + "-wal" }.Max(File.GetLastWriteTimeUtc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>La base de cookies de un perfil. En los Chromium actuales está dentro de «Network».</summary>
    internal string? Cookies(string perfil) => (EsFirefox ? new[] { "cookies.sqlite" } : [@"Network\Cookies", "Cookies"])
        .Select(f => Path.Combine(perfil, f)).FirstOrDefault(File.Exists);

    /// <summary>
    /// De «Local State» solo se copia la clave con la que Windows protege las cookies de ese usuario, sin el resto
    /// de los datos del navegador. Sigue cifrada: quien la abre es el motor, con la sesión de Windows del usuario.
    /// </summary>
    internal static void CopiarClave(string perfil, string destino)
    {
        string? estado = new[] { Path.GetDirectoryName(perfil)!, perfil }.Select(d => Path.Combine(d, "Local State")).FirstOrDefault(File.Exists);
        if (estado is null) throw new FileNotFoundException("Falta «Local State».");
        try
        {
            using var f = new FileStream(estado, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var d = JsonDocument.Parse(f);
            string clave = d.RootElement.GetProperty("os_crypt").GetProperty("encrypted_key").GetString()!;
            File.WriteAllText(destino, JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = clave } }));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new IOException("«Local State» no se entiende."); }
    }
}

/// <summary>Los navegadores que hay en este equipo.</summary>
/// <param name="fingidos">Para las pruebas: una carpeta con una subcarpeta por navegador («firefox», «brave»...).</param>
public sealed class Navegadores(string? fingidos = null)
{
    static string Local(string r) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), r);
    static string Movil(string r) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), r);

    IEnumerable<Navegador> Conocidos()
    {
        Navegador N(string id, string nombre, params IEnumerable<string> raices) => new(id, nombre, fingidos is null ? [.. raices] : [Path.Combine(fingidos, id)]);
        const string Zorro = @"Mozilla\Firefox\Profiles";
        // El Firefox de la tienda de Microsoft guarda los perfiles en su propia carpeta.
        string tienda = Local("Packages");
        yield return N("firefox", "Firefox", [Movil(Zorro), .. fingidos is null && Directory.Exists(tienda)
            ? Directory.EnumerateDirectories(tienda, "Mozilla.Firefox*").Select(d => Path.Combine(d, @"LocalCache\Roaming", Zorro)) : []]);
        yield return N("brave", "Brave", Local(@"BraveSoftware\Brave-Browser\User Data"));
        yield return N("chrome", "Chrome", Local(@"Google\Chrome\User Data"));
        yield return N("edge", "Edge", Local(@"Microsoft\Edge\User Data"));
        yield return N("opera", "Opera", Movil(@"Opera Software\Opera Stable"));
        yield return N("opera-gx", "Opera GX", Movil(@"Opera Software\Opera GX Stable"));
        yield return N("vivaldi", "Vivaldi", Local(@"Vivaldi\User Data"));
        yield return N("chromium", "Chromium", Local(@"Chromium\User Data"));
    }

    public IReadOnlyList<Navegador> Instalados()
    {
        try { return [.. Conocidos().Where(n => n.Perfil() != null)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
