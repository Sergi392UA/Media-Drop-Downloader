using System.Globalization;

namespace Bajatodo.Nucleo;

/// <summary>De dónde salen las cookies: la carpeta de un perfil de Firefox o un archivo cookies.txt. Solo guarda la ruta.</summary>
public sealed record Sesion(string Ruta, bool EsArchivo)
{
    /// <summary>
    /// Las opciones que necesita el motor. <paramref name="carpeta"/> es temporal y de un solo uso: ahí va una copia
    /// que solo tiene las cookies de esa red. Al motor nunca se le da el original: en un cookies.txt también escribe,
    /// y de Firefox no lee lo más reciente mientras está abierto.
    /// </summary>
    internal IReadOnlyList<string> Argumentos(string motor, Red red, string carpeta)
    {
        if (EsArchivo)
        {
            string copia = Path.Combine(carpeta, "cookies.txt");
            File.WriteAllLines(copia, ["# Netscape HTTP Cookie File", .. CookiesTxt.Leer(Ruta).Where(c => red.EsSuya(c.Dominio)).Select(c => c.Linea)]);
            return ["--cookies", copia];
        }
        using (var db = Sesiones.Copia(Ruta, carpeta))
        {
            foreach (var d in db.Pedir("SELECT DISTINCT host FROM moz_cookies", f => f.Texto(0) ?? "").Where(d => !red.EsSuya(d)))
                db.Hacer("DELETE FROM moz_cookies WHERE host = ?", d);
            db.Hacer("PRAGMA journal_mode=DELETE"); // Lo junta todo en un solo archivo.
        }
        // yt-dlp mira todos los contenedores de Firefox; a gallery-dl hay que pedírselo.
        return ["--cookies-from-browser", motor == Nucleo.Argumentos.GalleryDl
            ? $"firefox{(red.CookiesSesion.Count > 0 ? "/" + red.Dominios[0] : "")}:{carpeta}::all" : "firefox:" + carpeta];
    }
}

public enum EstadoSesion
{
    /// <summary>No se ha mirado.</summary>
    SinMirar,
    Disponible,
    /// <summary>Hay cookies de esa web, pero no se sabe cuál es la de la sesión.</summary>
    Posible,
    NoHay,
    /// <summary>El usuario ha apagado la sesión de Firefox y no hay archivo de cookies.</summary>
    Apagada,
    /// <summary>Ya se ha probado con la sesión.</summary>
    Usada
}

/// <summary>Lo que contiene un cookies.txt, el formato que exportan los navegadores.</summary>
static class CookiesTxt
{
    internal readonly record struct Cookie(string Dominio, string Nombre, long Caduca, string Linea);

    internal static IEnumerable<Cookie> Leer(string archivo)
    {
        foreach (var l in File.ReadLines(archivo))
        {
            string t = l.StartsWith("#HttpOnly_") ? l["#HttpOnly_".Length..] : l;
            if (t.StartsWith('#') || t.Split('\t') is not { Length: 7 } p) continue;
            if (double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double caduca)) yield return new(p[0], p[5], (long)caduca, l);
        }
    }
}

/// <summary>
/// Dice si hay sesión iniciada en una red. Solo mira si existe la cookie: nunca pide su valor a la base de
/// datos, ni lo guarda ni lo enseña.
/// </summary>
/// <param name="carpetaFirefox">Dónde están los perfiles. Sin valor, donde los pone Firefox.</param>
public sealed class Sesiones(Ubicaciones sitio, string? carpetaFirefox = null)
{
    /// <summary>El perfil que se ha usado más recientemente, o null si no hay Firefox.</summary>
    public string? Perfil()
    {
        try
        {
            return Raices().Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories).Where(d => File.Exists(Base(d)))
                .MaxBy(d => new[] { Base(d), Base(d) + "-wal" }.Max(File.GetLastWriteTimeUtc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string Base(string perfil) => Path.Combine(perfil, "cookies.sqlite");

    IEnumerable<string> Raices()
    {
        if (carpetaFirefox != null) return [carpetaFirefox];
        const string Dentro = @"Mozilla\Firefox\Profiles";
        string normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Dentro);
        // El Firefox de la tienda de Microsoft guarda los perfiles en su propia carpeta.
        string tienda = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        return [normal, .. Directory.Exists(tienda) ? Directory.EnumerateDirectories(tienda, "Mozilla.Firefox*").Select(d => Path.Combine(d, @"LocalCache\Roaming", Dentro)) : []];
    }

    /// <summary>El archivo de cookies si se ha elegido uno; si no, Firefox. Null si no hay de dónde sacarla.</summary>
    public Sesion? Origen(Ajustes a) => a.ArchivoCookies is { } f ? new(f.Resolver(sitio.Programa), true)
        : a.SesionFirefox && Perfil() is { } p ? new(p, false) : null;

    public EstadoSesion Estado(Ajustes a, Red red) => Estados(a, [red])[0];

    public IReadOnlyList<EstadoSesion> Estados(Ajustes a, IReadOnlyList<Red> redes)
    {
        IReadOnlyList<EstadoSesion> Todas(EstadoSesion e) => [.. redes.Select(_ => e)];
        if (a is { ArchivoCookies: null, SesionFirefox: false }) return Todas(EstadoSesion.Apagada);
        if (Origen(a) is not { } s) return Todas(EstadoSesion.NoHay);
        try { return s.EsArchivo ? EnArchivo(s.Ruta, redes) : EnFirefox(s.Ruta, redes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Todas(EstadoSesion.NoHay); }
    }

    static EstadoSesion[] Decir(IReadOnlyList<Red> redes, IReadOnlyList<(string Dominio, string Nombre)> vivas) => [.. redes.Select(r =>
        !vivas.Any(c => r.EsSuya(c.Dominio) && (r.CookiesSesion.Count == 0 || r.CookiesSesion.Contains(c.Nombre))) ? EstadoSesion.NoHay
            : r.CookiesSesion.Count > 0 ? EstadoSesion.Disponible : EstadoSesion.Posible)];

    static EstadoSesion[] EnArchivo(string archivo, IReadOnlyList<Red> redes)
    {
        long ahora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var vivas = CookiesTxt.Leer(archivo).Where(c => c.Caduca <= 0 || c.Caduca > ahora).Select(c => (c.Dominio, c.Nombre)).ToArray();
        return Decir(redes, vivas);
    }

    EstadoSesion[] EnFirefox(string perfil, IReadOnlyList<Red> redes)
    {
        // Con Firefox abierto lo último está en un archivo aparte (-wal). Leerlo ahí mismo escribiría en el perfil:
        // se hace una copia, que se borra al salir de aquí. Sin él se lee el original sin tocarlo.
        string original = Base(perfil), wal = original + "-wal";
        if (new FileInfo(wal) is not { Exists: true, Length: > 0 })
        {
            using var directa = Sqlite.SoloLeer(original);
            return Mirar(directa);
        }
        using var tmp = new CarpetaTemporal(sitio.Temporal);
        using var db = Copia(perfil, tmp.Ruta);
        return Mirar(db);

        EstadoSesion[] Mirar(Sqlite db)
        {
            long ahora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Firefox guardaba la caducidad en segundos y ahora en milésimas.
            var vivas = db.Pedir("SELECT DISTINCT host, name FROM moz_cookies WHERE (CASE WHEN expiry > 100000000000 THEN expiry / 1000 ELSE expiry END) > ?",
                f => (f.Texto(0) ?? "", f.Texto(1) ?? ""), ahora);
            return Decir(redes, vivas);
        }
    }

    /// <summary>Copia en esa carpeta las cookies de un perfil, con lo que Firefox todavía no ha pasado al archivo principal.</summary>
    internal static Sqlite Copia(string perfil, string carpeta)
    {
        string original = Base(perfil), copia = Path.Combine(carpeta, "cookies.sqlite");
        if (File.Exists(original + "-wal")) Copiar(original + "-wal", copia + "-wal");
        Copiar(original, copia);
        return new(copia);
    }

    /// <summary>Copia un archivo que otro programa tiene abierto.</summary>
    static void Copiar(string de, string a)
    {
        using var e = new FileStream(de, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var s = File.Create(a);
        e.CopyTo(s);
    }

    /// <summary>Falso si el archivo no es un cookies.txt o no se puede leer.</summary>
    public static bool EsCookiesTxt(string archivo)
    {
        try { return new FileInfo(archivo).Length < 50_000_000 && CookiesTxt.Leer(archivo).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
