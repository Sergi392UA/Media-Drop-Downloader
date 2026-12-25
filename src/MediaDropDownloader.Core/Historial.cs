using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>Una descarga terminada. No contiene cookies ni datos de sesión.</summary>
public sealed record Entrada
{
    public long Id { get; init; }
    public DateTime Fecha { get; init; }
    public string Red { get; init; } = "";
    public string Titulo { get; init; } = "";
    public string Autor { get; init; } = "";
    public string Enlace { get; init; } = "";
    /// <summary>Identifica la publicación aunque el enlace se escriba de otra forma.</summary>
    public string Clave { get; init; } = "";
    /// <summary>«MP4», «MP3», «9 fotos».</summary>
    public string Formato { get; init; } = "";
    /// <summary>«Vídeo 1080p, 14:32».</summary>
    public string Detalle { get; init; } = "";
    public long Bytes { get; init; }
    public IReadOnlyList<string> Archivos { get; init; } = [];
}

/// <summary>Un grupo que hace el usuario con cosas del historial. Los archivos no se mueven de sitio.</summary>
public sealed record Coleccion(long Id, string Nombre, int Cuantas, long Bytes);

/// <summary>El historial, en data/history.db. Quitar algo de aquí no borra el archivo descargado.</summary>
public sealed partial class Historial : IDisposable
{
    const string Columnas = "id, fecha, red, titulo, autor, enlace, clave, formato, detalle, bytes, archivos";
    readonly Sqlite db;
    readonly string programa, miniaturas;

    /// <summary>Verdadero si el archivo estaba estropeado y se ha empezado uno nuevo. El viejo se conserva.</summary>
    public bool Recuperado { get; }

    public Historial(Ubicaciones sitio)
    {
        programa = sitio.Programa;
        miniaturas = Path.Combine(sitio.Datos, "thumbnails");
        Directory.CreateDirectory(miniaturas);
        string archivo = Path.Combine(sitio.Datos, "history.db");
        try { db = Abrir(archivo); }
        catch (ErrorSqlite e) when (e.Estropeada)
        {
            File.Move(archivo, $"{archivo}.estropeado-{DateTime.Now:yyyyMMddHHmmss}");
            db = Abrir(archivo);
            Recuperado = true;
        }
    }

    static Sqlite Abrir(string archivo)
    {
        var db = new Sqlite(archivo);
        try
        {
            db.Hacer("""
                CREATE TABLE IF NOT EXISTS descargas(id INTEGER PRIMARY KEY AUTOINCREMENT, fecha INTEGER NOT NULL, red TEXT NOT NULL,
                titulo TEXT NOT NULL, autor TEXT NOT NULL, enlace TEXT NOT NULL, clave TEXT NOT NULL, formato TEXT NOT NULL,
                detalle TEXT NOT NULL, bytes INTEGER NOT NULL, archivos TEXT NOT NULL, busca TEXT NOT NULL)
                """);
            db.Hacer("CREATE INDEX IF NOT EXISTS por_fecha ON descargas(fecha)");
            db.Hacer("CREATE INDEX IF NOT EXISTS por_clave ON descargas(clave)");
            db.Hacer("CREATE TABLE IF NOT EXISTS colecciones(id INTEGER PRIMARY KEY AUTOINCREMENT, nombre TEXT NOT NULL, busca TEXT NOT NULL UNIQUE)");
            db.Hacer("CREATE TABLE IF NOT EXISTS en_coleccion(coleccion INTEGER NOT NULL, descarga INTEGER NOT NULL, PRIMARY KEY(coleccion, descarga)) WITHOUT ROWID");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public Entrada Anadir(Entrada e)
    {
        string rutas = JsonSerializer.Serialize(e.Archivos.Select(f => RutaGuardada.De(f, programa)));
        long id = db.Insertar("INSERT INTO descargas(fecha, red, titulo, autor, enlace, clave, formato, detalle, bytes, archivos, busca) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
            e.Fecha.ToUniversalTime().Ticks, e.Red, e.Titulo, e.Autor, e.Enlace, e.Clave, e.Formato, e.Detalle, e.Bytes, rutas,
            SinTildes($"{e.Titulo} {e.Autor} {e.Enlace}"));
        return e with { Id = id };
    }

    Entrada Leer(Sqlite.Lector l) => new()
    {
        Id = l.Numero(0), Fecha = new DateTime(l.Numero(1), DateTimeKind.Utc).ToLocalTime(), Red = l.Texto(2)!, Titulo = l.Texto(3)!,
        Autor = l.Texto(4)!, Enlace = l.Texto(5)!, Clave = l.Texto(6)!, Formato = l.Texto(7)!, Detalle = l.Texto(8)!, Bytes = l.Numero(9),
        Archivos = [.. JsonSerializer.Deserialize<RutaGuardada[]>(l.Texto(10)!)!.Select(r => r.Resolver(programa))]
    };

    /// <summary>De la más reciente a la más antigua, por páginas.</summary>
    public IReadOnlyList<Entrada> Buscar(string texto = "", string? red = null, int cuantas = 60, int desde = 0, long? coleccion = null)
    {
        var palabras = SinTildes(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string donde = string.Concat(palabras.Select(_ => " AND busca LIKE ? ESCAPE '\\'")) + (red is null ? "" : " AND red = ?")
            + (coleccion is null ? "" : " AND id IN (SELECT descarga FROM en_coleccion WHERE coleccion = ?)");
        object?[] valores = [.. palabras.Select(p => "%" + Comodines().Replace(p, @"\$0") + "%"), .. red is null ? Array.Empty<object>() : [red], .. coleccion is null ? Array.Empty<object>() : [coleccion], cuantas, desde];
        return db.Pedir($"SELECT {Columnas} FROM descargas WHERE 1{donde} ORDER BY fecha DESC, id DESC LIMIT ? OFFSET ?", Leer, valores);
    }

    public Entrada? Ultima(string clave) => db.Pedir($"SELECT {Columnas} FROM descargas WHERE clave = ? ORDER BY fecha DESC LIMIT 1", Leer, clave).FirstOrDefault();

    /// <summary>Lo que se conserva de una red: sus claves y enlaces, si el archivo sigue en su sitio.</summary>
    public IReadOnlySet<string> Guardadas(string red) => db.Pedir($"SELECT {Columnas} FROM descargas WHERE red = ?", Leer, red)
        .Where(e => e.Archivos.Any(File.Exists)).SelectMany(e => new[] { e.Clave, Core.Redes.LeerEnlace(e.Enlace) is { } u ? Core.Redes.Normalizar(u) : e.Clave }).ToHashSet();

    /// <summary>Las redes que hay en el historial, de más a menos usada.</summary>
    public IReadOnlyList<string> Redes() => db.Pedir("SELECT red FROM descargas GROUP BY red ORDER BY COUNT(*) DESC, red", l => l.Texto(0)!);

    public (long Cuantas, long Bytes) EsteMes(DateTime ahora) =>
        db.Pedir("SELECT COUNT(*), COALESCE(SUM(bytes), 0) FROM descargas WHERE fecha >= ?", l => (l.Numero(0), l.Numero(1)),
            new DateTime(ahora.Year, ahora.Month, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime().Ticks)[0];

    /// <summary>Solo quita la anotación y su miniatura. El archivo descargado no se toca.</summary>
    public void Quitar(long id)
    {
        db.Hacer("DELETE FROM descargas WHERE id = ?", id);
        db.Hacer("DELETE FROM en_coleccion WHERE descarga = ?", id);
        try { File.Delete(Miniatura(id)); } catch (IOException) { }
    }

    // ---------- Colecciones ----------
    public const int LargoNombre = 60;

    public IReadOnlyList<Coleccion> Colecciones() => db.Pedir("""
        SELECT c.id, c.nombre, COUNT(d.id), COALESCE(SUM(d.bytes), 0) FROM colecciones c LEFT JOIN en_coleccion e ON e.coleccion = c.id
        LEFT JOIN descargas d ON d.id = e.descarga GROUP BY c.id ORDER BY c.busca
        """, l => new Coleccion(l.Numero(0), l.Texto(1)!, (int)l.Numero(2), l.Numero(3)));

    static string NombreLimpio(string n) => string.Join(' ', n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var t && t.Length > LargoNombre ? t[..LargoNombre].Trim() : t;
    long? DeNombre(string nombre) => db.Pedir("SELECT id FROM colecciones WHERE busca = ?", l => (long?)l.Numero(0), SinTildes(nombre)).FirstOrDefault();

    /// <summary>Crea una colección, o devuelve la que ya tenga ese nombre. Null si el nombre está vacío.</summary>
    public long? CrearColeccion(string nombre)
    {
        nombre = NombreLimpio(nombre);
        return nombre.Length == 0 ? null : DeNombre(nombre) ?? db.Insertar("INSERT INTO colecciones(nombre, busca) VALUES(?, ?)", nombre, SinTildes(nombre));
    }

    /// <summary>Falso si el nombre está vacío o ya lo tiene otra.</summary>
    public bool RenombrarColeccion(long id, string nombre)
    {
        nombre = NombreLimpio(nombre);
        if (nombre.Length == 0 || DeNombre(nombre) is { } otra && otra != id) return false;
        db.Hacer("UPDATE colecciones SET nombre = ?, busca = ? WHERE id = ?", nombre, SinTildes(nombre), id);
        return true;
    }

    /// <summary>Deshace el grupo. Las descargas siguen en el historial y los archivos no se tocan.</summary>
    public void BorrarColeccion(long id)
    {
        db.Hacer("DELETE FROM en_coleccion WHERE coleccion = ?", id);
        db.Hacer("DELETE FROM colecciones WHERE id = ?", id);
    }

    public void Meter(long coleccion, long descarga) => db.Hacer("INSERT OR IGNORE INTO en_coleccion(coleccion, descarga) VALUES(?, ?)", coleccion, descarga);
    public void Sacar(long coleccion, long descarga) => db.Hacer("DELETE FROM en_coleccion WHERE coleccion = ? AND descarga = ?", coleccion, descarga);
    /// <summary>En qué colecciones está una descarga.</summary>
    public IReadOnlySet<long> ColeccionesDe(long descarga) => db.Pedir("SELECT coleccion FROM en_coleccion WHERE descarga = ?", l => l.Numero(0), descarga).ToHashSet();

    public string Miniatura(long id) => Path.Combine(miniaturas, id.ToString(CultureInfo.InvariantCulture) + ".jpg");

    public void Dispose() => db.Dispose();

    /// <summary>Para que «cancion» encuentre «Canción».</summary>
    static string SinTildes(string t) => string.Concat(t.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    [GeneratedRegex(@"[%_\\]")] private static partial Regex Comodines();
}
