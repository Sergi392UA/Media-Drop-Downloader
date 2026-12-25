using System.Globalization;

namespace MediaDropDownloader.Core;

/// <summary>De dónde salen las cookies: la carpeta de un perfil de un navegador o un archivo cookies.txt. Solo guarda la ruta.</summary>
/// <param name="Navegador">Null si es un archivo.</param>
public sealed record Sesion(string Ruta, Navegador? Navegador)
{
    /// <summary>
    /// Las opciones que necesita el motor. <paramref name="carpeta"/> es temporal y de un solo uso: ahí va una copia
    /// que solo tiene las cookies de esa red. Al motor nunca se le da el original: en un cookies.txt también escribe,
    /// y de Firefox no lee lo más reciente mientras está abierto.
    /// </summary>
    internal IReadOnlyList<string> Argumentos(string motor, Red red, string carpeta)
    {
        if (Navegador is null)
        {
            string copia = Path.Combine(carpeta, "cookies.txt");
            File.WriteAllLines(copia, ["# Netscape HTTP Cookie File", .. CookiesTxt.Leer(Ruta).Where(c => red.EsSuya(c.Dominio)).Select(c => c.Linea)]);
            return ["--cookies", copia];
        }
        // Un Chromium necesita la misma forma de carpetas que el original.
        string perfil = Navegador.EsFirefox ? carpeta : Directory.CreateDirectory(Path.Combine(carpeta, "Default")).FullName;
        var (tabla, sitio) = Navegador.EsFirefox ? ("moz_cookies", "host") : ("cookies", "host_key");
        if (!Navegador.EsFirefox) Core.Navegador.CopiarClave(Ruta, Path.Combine(carpeta, "Local State"));
        using (var db = Sesiones.Copia(Navegador.Cookies(Ruta) ?? throw new FileNotFoundException("El perfil ya no tiene cookies."),
            Path.Combine(perfil, Navegador.EsFirefox ? "cookies.sqlite" : "Cookies")))
        {
            db.Hacer("PRAGMA secure_delete=ON"); // Lo quitado no queda ni en los huecos del archivo.
            foreach (var d in db.Pedir($"SELECT DISTINCT {sitio} FROM {tabla}", f => f.Texto(0) ?? "").Where(d => !red.EsSuya(d)))
                db.Hacer($"DELETE FROM {tabla} WHERE {sitio} = ?", d);
            db.Hacer("PRAGMA journal_mode=DELETE"); // Lo junta todo en un solo archivo.
        }
        bool galeria = motor == Core.Argumentos.GalleryDl;
        // En Windows todos los Chromium guardan las cookies igual: al motor se le da la carpeta y da lo mismo el nombre.
        if (!Navegador.EsFirefox) return ["--cookies-from-browser", "chrome:" + perfil];
        // yt-dlp mira todos los contenedores de Firefox; a gallery-dl hay que pedírselo.
        return ["--cookies-from-browser", galeria ? $"firefox{(red.CookiesSesion.Count > 0 ? "/" + red.Dominios[0] : "")}:{perfil}::all" : "firefox:" + perfil];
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
    /// <summary>El usuario no ha activado la sesión del navegador y no hay archivo de cookies.</summary>
    Apagada,
    /// <summary>La hay, pero el navegador la cifra para que ningún otro programa pueda leerla. No se intenta esquivar.</summary>
    Protegida,
    /// <summary>El navegador está abierto y no deja leer el archivo.</summary>
    EnUso,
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
public sealed class Sesiones(Ubicaciones sitio, Navegadores navegadores)
{
    const int EnUsoPorOtro = unchecked((int)0x80070020);
    readonly record struct Viva(string Dominio, string Nombre, bool Protegida);

    public IReadOnlyList<Navegador> Instalados() => navegadores.Instalados();

    /// <summary>El que ha elegido el usuario; si no está, el primero que haya.</summary>
    public Navegador? Elegido(Ajustes a) => Instalados() is var hay ? hay.FirstOrDefault(n => n.Id == a.Navegador) ?? hay.FirstOrDefault() : null;

    /// <summary>El archivo de cookies si se ha elegido uno; si no, el navegador. Null si no hay de dónde sacarla.</summary>
    public Sesion? Origen(Ajustes a) => a.ArchivoCookies is { } f ? new(f.Resolver(sitio.Programa), null)
        : a.SesionNavegador && Elegido(a) is { } n && n.Perfil() is { } p ? new(p, n) : null;

    public EstadoSesion Estado(Ajustes a, Red red) => Estados(a, [red])[0];

    public IReadOnlyList<EstadoSesion> Estados(Ajustes a, IReadOnlyList<Red> redes)
    {
        IReadOnlyList<EstadoSesion> Todas(EstadoSesion e) => [.. redes.Select(_ => e)];
        if (a is { ArchivoCookies: null, SesionNavegador: false }) return Todas(EstadoSesion.Apagada);
        if (Origen(a) is not { } s) return Todas(EstadoSesion.NoHay);
        try { var vivas = s.Navegador is null ? EnArchivo(s.Ruta) : EnNavegador(s.Navegador, s.Ruta); return [.. redes.Select(r => Decir(r, vivas))]; }
        catch (IOException e) when (e.HResult == EnUsoPorOtro) { return Todas(EstadoSesion.EnUso); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Todas(EstadoSesion.NoHay); }
    }

    static EstadoSesion Decir(Red r, IReadOnlyList<Viva> vivas)
    {
        var suyas = vivas.Where(c => r.EsSuya(c.Dominio) && (r.CookiesSesion.Count == 0 || r.CookiesSesion.Contains(c.Nombre))).ToArray();
        return suyas.Length == 0 ? EstadoSesion.NoHay : suyas.All(c => c.Protegida) ? EstadoSesion.Protegida
            : r.CookiesSesion.Count > 0 ? EstadoSesion.Disponible : EstadoSesion.Posible;
    }

    static IReadOnlyList<Viva> EnArchivo(string archivo)
    {
        long ahora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return [.. CookiesTxt.Leer(archivo).Where(c => c.Caduca <= 0 || c.Caduca > ahora).Select(c => new Viva(c.Dominio, c.Nombre, false))];
    }

    IReadOnlyList<Viva> EnNavegador(Navegador n, string perfil)
    {
        // Con Firefox abierto lo último está en un archivo aparte (-wal). Leerlo ahí mismo escribiría en el perfil:
        // se hace una copia, que se borra al salir de aquí. Sin él se lee el original sin tocarlo.
        string original = n.Cookies(perfil) ?? throw new FileNotFoundException();
        // Los Chromium abiertos no dejan leer el archivo: SQLite no diría por qué, y esto sí.
        new FileStream(original, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose();
        if (new FileInfo(original + "-wal") is not { Exists: true, Length: > 0 })
        {
            using var directa = Sqlite.SoloLeer(original);
            return Mirar(directa);
        }
        using var tmp = new CarpetaTemporal(sitio.Temporal);
        using var db = Copia(original, Path.Combine(tmp.Ruta, "cookies.sqlite"));
        return Mirar(db);

        List<Viva> Mirar(Sqlite db)
        {
            long ahora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Firefox guardaba la caducidad en segundos y ahora en milésimas.
            return n.EsFirefox ? db.Pedir("SELECT DISTINCT host, name FROM moz_cookies WHERE (CASE WHEN expiry > 100000000000 THEN expiry / 1000 ELSE expiry END) > ?",
                    f => new Viva(f.Texto(0) ?? "", f.Texto(1) ?? "", false), ahora)
                // Las tres primeras letras no son parte del valor: dicen con qué está cifrado. «v20» (763230) es la protección
                // que ata las cookies al propio navegador. La caducidad va en millonésimas desde 1601; 0 es hasta cerrar.
                : db.Pedir("SELECT DISTINCT host_key, name, hex(substr(encrypted_value, 1, 3)) FROM cookies WHERE expires_utc = 0 OR expires_utc > ?",
                    f => new Viva(f.Texto(0) ?? "", f.Texto(1) ?? "", f.Texto(2) == "763230"), (ahora + 11644473600) * 1_000_000);
        }
    }

    /// <summary>Copia una base de cookies, con lo que el navegador todavía no ha pasado al archivo principal.</summary>
    internal static Sqlite Copia(string original, string copia)
    {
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
