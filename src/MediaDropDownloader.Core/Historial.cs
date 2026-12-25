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
    public string Album { get; init; } = "";
    public int Segundos { get; init; }
    public Clase Clase { get; init; }
    /// <summary>La colección con la que se bajó, para enseñar junto lo que se bajó junto. Cero si se bajó suelta.</summary>
    public long Origen { get; init; }
    /// <summary>Su sitio en la colección que se está leyendo. Cero si no tiene.</summary>
    public int Posicion { get; init; }
}

/// <summary>Las descargas de un día que salieron de la misma lista, o una suelta.</summary>
/// <param name="E">La última de ellas.</param>
public sealed record Monton(Entrada E, int Cuantas, long Bytes)
{
    /// <summary>Con una sola no hay montón.</summary>
    public long? Coleccion => Cuantas > 1 ? E.Origen : null;
}

/// <summary>El historial, en data/history.db. Quitar algo de aquí no borra el archivo descargado.</summary>
public sealed partial class Historial : IDisposable
{
    const string Columnas = "id, fecha, red, titulo, autor, enlace, clave, formato, detalle, bytes, archivos, album, segundos, clase, origen";
    readonly Sqlite db;
    readonly string programa, miniaturas, temporal;

    /// <summary>Verdadero si el archivo estaba estropeado y se ha empezado uno nuevo. El viejo se conserva.</summary>
    public bool Recuperado { get; }

    public Historial(Ubicaciones sitio)
    {
        programa = sitio.Programa;
        temporal = sitio.Temporal;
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
            db.EnBloque(() => Ampliar(db));
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    /// <summary>
    /// Lo que añade la 1.3. Solo se añaden columnas con un valor por defecto y tablas: la 1.2 nombra siempre las columnas que
    /// usa, así que puede seguir abriendo el mismo archivo. No cambiar ni quitar nunca nada de lo que ella usa.
    /// </summary>
    static void Ampliar(Sqlite db)
    {
        void Columna(string tabla, string nombre, string tipo)
        {
            if (!db.Pedir($"PRAGMA table_info({tabla})", l => l.Texto(1)).Contains(nombre)) db.Hacer($"ALTER TABLE {tabla} ADD COLUMN {nombre} {tipo}");
        }
        const string Texto = "TEXT NOT NULL DEFAULT ''", Numero = "INTEGER NOT NULL DEFAULT 0";
        Columna("descargas", "album", Texto); Columna("descargas", "segundos", Numero); Columna("descargas", "clase", Numero); Columna("descargas", "origen", Numero);
        foreach (var c in new[] { "enlace", "red", "autor" }) Columna("colecciones", c, Texto);
        foreach (var c in new[] { "tipo", "total", "conlista", "fecha" }) Columna("colecciones", c, Numero);
        Columna("colecciones", "clave", "TEXT"); Columna("colecciones", "carpeta", "TEXT");
        Columna("en_coleccion", "posicion", Numero);
        // Quién es en la lista original, si allí se llama de otra forma: una canción de Spotify se baja de YouTube.
        Columna("en_coleccion", "clave", Texto);
        // El nombre se puede repetir; el enlace de origen, no. Las hechas por el usuario no tienen.
        db.Hacer("CREATE UNIQUE INDEX IF NOT EXISTS por_origen ON colecciones(clave) WHERE clave IS NOT NULL");
        db.Hacer("CREATE INDEX IF NOT EXISTS por_descarga ON en_coleccion(descarga)");
        db.Hacer("""
            CREATE TABLE IF NOT EXISTS faltan(coleccion INTEGER NOT NULL, clave TEXT NOT NULL, posicion INTEGER NOT NULL, titulo TEXT NOT NULL,
            autor TEXT NOT NULL, enlace TEXT NOT NULL, motivo TEXT NOT NULL, opciones TEXT NOT NULL, PRIMARY KEY(coleccion, clave)) WITHOUT ROWID
            """);
        // La cola, para seguir con ella al volver a abrir. Los números no se reutilizan: con ellos se llama la miniatura.
        db.Hacer("CREATE TABLE IF NOT EXISTS pendientes(id INTEGER PRIMARY KEY AUTOINCREMENT, coleccion INTEGER NOT NULL, hecho INTEGER NOT NULL DEFAULT 0, ventana TEXT NOT NULL, datos TEXT NOT NULL)");
        // Lo apuntado por la 1.2, o por ella después de haber usado la 1.3: qué es se sabe por el archivo, y cuánto dura, por el detalle.
        foreach (var (id, archivos, detalle) in db.Pedir("SELECT id, archivos, detalle FROM descargas WHERE clase = 0", l => (l.Numero(0), l.Texto(1)!, l.Texto(2)!)))
        {
            var clase = Clases.De(JsonSerializer.Deserialize<RutaGuardada[]>(archivos)!.Select(r => r.Completa));
            db.Hacer("UPDATE descargas SET clase = ?, segundos = MAX(segundos, ?) WHERE id = ?", (long)clase, LeerDuracion(detalle), id);
        }
    }

    static int LeerDuracion(string detalle) => Duracion().Match(detalle) is { Success: true } m ? m.Value.Split(':').Aggregate(0, (t, p) => t * 60 + int.Parse(p, CultureInfo.InvariantCulture)) : 0;
    [GeneratedRegex(@"\b(\d{1,3}:)?\d{1,2}:\d\d\b")] private static partial Regex Duracion();

    public Entrada Anadir(Entrada e)
    {
        if (e.Clase == Clase.SinMirar) e = e with { Clase = Clases.De(e.Archivos) };
        string rutas = JsonSerializer.Serialize(e.Archivos.Select(f => RutaGuardada.De(f, programa)));
        long id = db.Insertar("INSERT INTO descargas(fecha, red, titulo, autor, enlace, clave, formato, detalle, bytes, archivos, busca, album, segundos, clase, origen) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
            e.Fecha.ToUniversalTime().Ticks, e.Red, e.Titulo, e.Autor, e.Enlace, e.Clave, e.Formato, e.Detalle, e.Bytes, rutas,
            Buscable(e), e.Album, e.Segundos, (long)e.Clase, e.Origen);
        return e with { Id = id };
    }

    Entrada Leer(Sqlite.Lector l) => new()
    {
        Id = l.Numero(0), Fecha = new DateTime(l.Numero(1), DateTimeKind.Utc).ToLocalTime(), Red = l.Texto(2)!, Titulo = l.Texto(3)!,
        Autor = l.Texto(4)!, Enlace = l.Texto(5)!, Clave = l.Texto(6)!, Formato = l.Texto(7)!, Detalle = l.Texto(8)!, Bytes = l.Numero(9),
        Archivos = [.. JsonSerializer.Deserialize<RutaGuardada[]>(l.Texto(10)!)!.Select(r => r.Resolver(programa))],
        Album = l.Texto(11)!, Segundos = (int)l.Numero(12), Clase = (Clase)l.Numero(13), Origen = l.Numero(14)
    };

    // Una descarga también se encuentra por el nombre de las colecciones en las que está.
    const string EnNombre = " OR id IN (SELECT e.descarga FROM en_coleccion e JOIN colecciones c ON c.id = e.coleccion WHERE c.busca LIKE ? ESCAPE '\\')";

    static (string Donde, List<object?> Valores) Filtro(string texto, string? red, Clase? clase, bool porColeccion)
    {
        var (donde, valores) = ("1", new List<object?>());
        foreach (var p in Palabras(texto))
        {
            donde += $" AND (busca LIKE ? ESCAPE '\\'{(porColeccion ? EnNombre : "")})";
            valores.AddRange(porColeccion ? [p, p] : [p]);
        }
        if (red != null) { donde += " AND red = ?"; valores.Add(red); }
        if (clase is { } c) { donde += " AND clase = ?"; valores.Add((long)c); }
        return (donde, valores);
    }

    static string[] Palabras(string texto) => [.. SinTildes(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => "%" + Comodines().Replace(p, @"\$0") + "%")];

    const string Sueltas = " AND id NOT IN (SELECT descarga FROM en_coleccion)";

    /// <summary>De la más reciente a la más antigua, por páginas.</summary>
    /// <param name="sueltas">Solo las que no están en ninguna colección.</param>
    public IReadOnlyList<Entrada> Buscar(string texto = "", string? red = null, int cuantas = 60, int desde = 0, Clase? clase = null, bool sueltas = false)
    {
        var (donde, valores) = Filtro(texto, red, clase, false);
        return db.Pedir($"SELECT {Columnas} FROM descargas WHERE {donde}{(sueltas ? Sueltas : "")} ORDER BY fecha DESC, id DESC LIMIT ? OFFSET ?", Leer, [.. valores, cuantas, desde]);
    }

    public int Contar(string texto = "", string? red = null, Clase? clase = null, bool sueltas = false)
    {
        var (donde, valores) = Filtro(texto, red, clase, false);
        return db.Pedir($"SELECT COUNT(*) FROM descargas WHERE {donde}{(sueltas ? Sueltas : "")}", l => (int)l.Numero(0), [.. valores])[0];
    }

    /// <summary>Lo que hay en una colección, en su orden. Lo que no tiene sitio va detrás, de lo más nuevo a lo más antiguo.</summary>
    public IReadOnlyList<Entrada> DeColeccion(long id, string texto = "", int cuantas = int.MaxValue, int desde = 0)
    {
        var (donde, valores) = Filtro(texto, null, null, false);
        return db.Pedir($"SELECT {Columnas}, posicion FROM descargas JOIN (SELECT descarga, posicion FROM en_coleccion WHERE coleccion = ?) ON descarga = id WHERE {donde} ORDER BY posicion = 0, posicion, fecha DESC, id DESC LIMIT ? OFFSET ?",
            l => Leer(l) with { Posicion = (int)l.Numero(15) }, [id, .. valores, cuantas, desde]);
    }

    /// <summary>Por días: lo que se bajó junto de una lista sale una vez, con cuántas son.</summary>
    public IReadOnlyList<Monton> PorDias(string texto = "", string? red = null, Clase? clase = null, int cuantas = 60, int desde = 0)
    {
        var (donde, valores) = Filtro(texto, red, clase, true);
        // El SQLite de Windows viene sin hora local: el día se calcula aquí, y así cuenta también el cambio de hora.
        var pilas = db.Pedir($"SELECT id, fecha, bytes, CASE WHEN origen IN (SELECT id FROM colecciones) THEN origen ELSE -id END FROM descargas WHERE {donde} ORDER BY fecha DESC, id DESC",
                l => (Id: l.Numero(0), Dia: new DateTime(l.Numero(1), DateTimeKind.Utc).ToLocalTime().Date, Bytes: l.Numero(2), De: l.Numero(3)), [.. valores])
            .GroupBy(x => (x.De, x.Dia)).Skip(desde).Take(cuantas).ToArray();
        if (pilas.Length == 0) return [];
        var primeras = db.Pedir($"SELECT {Columnas} FROM descargas WHERE id IN ({string.Join(',', pilas.Select(p => p.First().Id))})", Leer).ToDictionary(e => e.Id);
        return [.. pilas.Select(p => new Monton(primeras[p.First().Id], p.Count(), p.Sum(x => x.Bytes)))];
    }

    public Entrada? Ultima(string clave) => db.Pedir($"SELECT {Columnas} FROM descargas WHERE clave = ? ORDER BY fecha DESC LIMIT 1", Leer, clave).FirstOrDefault();

    /// <summary>Lo que se conserva de una red, si el archivo sigue en su sitio: por su clave y por su enlace.</summary>
    /// <param name="musica">Solo lo guardado como audio, o solo lo demás: tener el vídeo no es tener la canción.</param>
    public IReadOnlyDictionary<string, long> Guardadas(string red, bool musica)
    {
        var r = new Dictionary<string, long>();
        foreach (var e in db.Pedir($"SELECT {Columnas} FROM descargas WHERE red = ? AND (clase = 1) = ? ORDER BY fecha DESC", Leer, red, musica).Where(e => e.Archivos.Any(File.Exists)))
        {
            r.TryAdd(e.Clave, e.Id);
            if (Core.Redes.LeerEnlace(e.Enlace) is { } u) r.TryAdd(Core.Redes.Normalizar(u), e.Id);
        }
        return r;
    }

    /// <summary>Las redes que hay en el historial, de más a menos usada.</summary>
    public IReadOnlyList<string> Redes() => db.Pedir("SELECT red FROM descargas GROUP BY red ORDER BY COUNT(*) DESC, red", l => l.Texto(0)!);

    public (long Cuantas, long Bytes) EsteMes(DateTime ahora) =>
        db.Pedir("SELECT COUNT(*), COALESCE(SUM(bytes), 0) FROM descargas WHERE fecha >= ?", l => (l.Numero(0), l.Numero(1)),
            new DateTime(ahora.Year, ahora.Month, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime().Ticks)[0];

    /// <summary>Apunta lo que se ha cambiado en las etiquetas del archivo. Lo que es null se queda como está.</summary>
    public void CambiarDatos(Entrada e, string? titulo, string? autor, string? album)
    {
        e = e with { Titulo = titulo ?? e.Titulo, Autor = autor ?? e.Autor, Album = album ?? e.Album, Bytes = e.Archivos.Where(File.Exists).Sum(f => new FileInfo(f).Length) };
        db.Hacer("UPDATE descargas SET titulo = ?, autor = ?, album = ?, bytes = ?, busca = ? WHERE id = ?", e.Titulo, e.Autor, e.Album, e.Bytes, Buscable(e), e.Id);
    }
    static string Buscable(Entrada e) => SinTildes($"{e.Titulo} {e.Autor} {e.Enlace} {e.Album}".TrimEnd());

    /// <summary>Solo quita la anotación y su miniatura. El archivo descargado no se toca.</summary>
    public void Quitar(long id)
    {
        db.Hacer("DELETE FROM descargas WHERE id = ?", id);
        db.Hacer("DELETE FROM en_coleccion WHERE descarga = ?", id);
        try { File.Delete(Miniatura(id)); } catch (IOException) { }
    }

    // ---------- Colecciones ----------
    public const int LargoNombre = 60;

    /// <summary>Las colecciones, empezando por la última en la que ha entrado algo.</summary>
    /// <param name="texto">Palabras de su nombre.</param>
    /// <param name="red">Solo las que tienen algo de esa red.</param>
    /// <param name="clase">Solo las que tienen algo de esa clase.</param>
    public IReadOnlyList<Coleccion> Colecciones(string texto = "", string? red = null, Clase? clase = null)
    {
        var palabras = Palabras(texto);
        string donde = string.Concat(palabras.Select(_ => " AND c.busca LIKE ? ESCAPE '\\'"))
            + (red is null ? "" : " AND (c.red = ? OR c.id IN (SELECT e.coleccion FROM en_coleccion e JOIN descargas d ON d.id = e.descarga WHERE d.red = ?))");
        return [.. db.Pedir($"""
            SELECT c.id, c.nombre, COUNT(d.id), COALESCE(SUM(d.bytes), 0), c.tipo, c.enlace, c.red, c.autor, c.total, c.carpeta, c.conlista,
            (SELECT COUNT(*) FROM faltan f WHERE f.coleccion = c.id), SUM(d.clase = 1), SUM(d.clase = 2), SUM(d.clase = 3), SUM(d.segundos)
            FROM colecciones c LEFT JOIN en_coleccion e ON e.coleccion = c.id LEFT JOIN descargas d ON d.id = e.descarga WHERE 1{donde}
            GROUP BY c.id ORDER BY MAX(c.fecha, COALESCE(MAX(d.fecha), 0)) DESC, c.busca
            """, l => new Coleccion(l.Numero(0), l.Texto(1)!, (int)l.Numero(2), l.Numero(3))
            {
                Tipo = (TipoColeccion)l.Numero(4), Enlace = l.Texto(5)!, Red = l.Texto(6)!, Autor = l.Texto(7)!, Total = (int)l.Numero(8),
                Carpeta = l.Texto(9) is { } c ? JsonSerializer.Deserialize<RutaGuardada>(c)!.Resolver(programa) : null, ConLista = l.Numero(10) != 0, Faltan = (int)l.Numero(11),
                Musica = (int)l.Numero(12), Videos = (int)l.Numero(13), Fotos = (int)l.Numero(14), Segundos = l.Numero(15)
            }, [.. palabras, .. red is null ? Array.Empty<object>() : [red, red]])
            .Where(c => clase switch { Clase.Musica => c.Musica > 0, Clase.Video => c.Videos > 0, Clase.Foto => c.Fotos > 0, _ => true })];
    }

    public Coleccion? Coleccion(long id) => Colecciones().FirstOrDefault(c => c.Id == id);

    /// <summary>La que se hizo con ese mismo enlace, se llame como se llame ahora.</summary>
    public Coleccion? DeOrigen(OrigenColeccion o) => db.Pedir("SELECT id FROM colecciones WHERE clave = ?", l => l.Numero(0), o.Clave) is [var id, ..] ? Coleccion(id) : null;

    /// <summary>Crea la colección de una lista o devuelve la que ya hay de ese enlace, con los datos al día. No le cambia el nombre, que puede ser del usuario.</summary>
    public Coleccion Abrir(OrigenColeccion o)
    {
        long id = 0;
        db.EnBloque(() =>
        {
            long ahora = DateTime.UtcNow.Ticks;
            if (db.Pedir("SELECT id FROM colecciones WHERE clave = ?", l => l.Numero(0), o.Clave) is [var esta, ..])
            {
                id = esta;
                db.Hacer("UPDATE colecciones SET total = CASE WHEN ? > 0 THEN ? ELSE total END, fecha = ? WHERE id = ?", o.Total, o.Total, ahora, id);
                return;
            }
            string nombre = NombreLimpio(o.Nombre) is { Length: > 0 } n ? n : o.Red;
            id = db.Insertar("INSERT INTO colecciones(nombre, busca, tipo, enlace, clave, red, autor, total, fecha) VALUES(?,?,?,?,?,?,?,?,?)",
                nombre, Libre(nombre, 0), (long)o.Tipo, o.Enlace.OriginalString, o.Clave, o.Red, o.Autor, o.Total, ahora);
        });
        return Coleccion(id)!;
    }

    /// <summary>
    /// La columna «busca» no admite repetidos desde la 1.1, y quitarlo obligaría a rehacer la tabla. A la que repite nombre se le
    /// añade detrás una marca que no se ve en ningún sitio y no estorba al buscar.
    /// </summary>
    string Libre(string nombre, long menos)
    {
        string b = SinTildes(nombre);
        for (int n = 1; ; n++)
            if ((n == 1 ? b : $"{b}\u0001{n}") is var s && db.Pedir("SELECT 1 FROM colecciones WHERE busca = ? AND id <> ?", _ => 1, s, menos).Count == 0) return s;
    }

    /// <summary>Muchos álbumes no dicen de quién son hasta que se abre su primera canción.</summary>
    public void PonerAutor(long id, string autor) => db.Hacer("UPDATE colecciones SET autor = ? WHERE id = ? AND autor = ''", autor, id);
    public void PonerCarpeta(long id, string carpeta) => db.Hacer("UPDATE colecciones SET carpeta = ? WHERE id = ?", JsonSerializer.Serialize(RutaGuardada.De(carpeta, programa)), id);
    public void PonerConLista(long id, bool si) => db.Hacer("UPDATE colecciones SET conlista = ? WHERE id = ?", si, id);

    /// <summary>
    /// Pone al día el orden con el que tiene ahora la lista. Lo que no se ha llegado a cargar se corre lo mismo que lo último que sí:
    /// en un perfil, lo nuevo entra por delante y empuja a todo lo demás.
    /// </summary>
    public void Ordenar(long id, IReadOnlyDictionary<string, int> sitios) => db.EnBloque(() =>
    {
        int Nuevo(string clave, string enlace, string suya = "") => sitios.TryGetValue(clave, out int n) || sitios.TryGetValue(suya, out n) || Core.Redes.LeerEnlace(enlace) is { } u && sitios.TryGetValue(Core.Redes.Normalizar(u), out n) ? n : 0;
        var hay = db.Pedir("SELECT d.id, d.clave, d.enlace, e.posicion, e.clave FROM en_coleccion e JOIN descargas d ON d.id = e.descarga WHERE e.coleccion = ? AND e.posicion > 0", l => (Id: l.Numero(0), Antes: (int)l.Numero(3), Ahora: Nuevo(l.Texto(1)!, l.Texto(2)!, l.Texto(4)!)), id);
        var faltan = db.Pedir("SELECT clave, posicion FROM faltan WHERE coleccion = ? AND posicion > 0", l => (Clave: l.Texto(0)!, Antes: (int)l.Numero(1), Ahora: Nuevo(l.Texto(0)!, "")), id);
        var (hasta, corre) = hay.Select(x => (x.Antes, x.Ahora)).Concat(faltan.Select(x => (x.Antes, x.Ahora))).Where(x => x.Ahora > 0).OrderByDescending(x => x.Antes).Select(x => (x.Antes, x.Ahora - x.Antes)).FirstOrDefault();
        int Sitio(int antes, int ahora) => ahora > 0 ? ahora : antes > hasta ? Math.Max(1, antes + corre) : antes;
        foreach (var x in hay) if (Sitio(x.Antes, x.Ahora) is var s && s != x.Antes) db.Hacer("UPDATE en_coleccion SET posicion = ? WHERE coleccion = ? AND descarga = ?", s, id, x.Id);
        foreach (var x in faltan) if (Sitio(x.Antes, x.Ahora) is var s && s != x.Antes) db.Hacer("UPDATE faltan SET posicion = ? WHERE coleccion = ? AND clave = ?", s, id, x.Clave);
    });

    // ---------- Lo que falta ----------
    public void AnotarFalta(long coleccion, Falta f) => db.Hacer("INSERT OR REPLACE INTO faltan(coleccion, clave, posicion, titulo, autor, enlace, motivo, opciones) SELECT id,?,?,?,?,?,?,? FROM colecciones WHERE id = ?", f.Clave, f.Posicion, f.Titulo, f.Autor, f.Enlace, f.Motivo, f.Opciones is null ? "" : JsonSerializer.Serialize(f.Opciones), coleccion);
    /// <summary>Ya está, o el usuario ha dicho que no lo quiere.</summary>
    /// <param name="sinIntentar">Solo si todavía no se había intentado: lo que ha fallado sigue faltando.</param>
    public void QuitarFalta(long coleccion, string clave, bool sinIntentar = false) => db.Hacer("DELETE FROM faltan WHERE coleccion = ? AND clave = ?" + (sinIntentar ? " AND motivo = ''" : ""), coleccion, clave);
    public IReadOnlyList<Falta> Faltas(long coleccion) => db.Pedir("SELECT clave, posicion, titulo, autor, enlace, motivo, opciones FROM faltan WHERE coleccion = ? ORDER BY posicion, clave",
        l => new Falta(l.Texto(0)!, (int)l.Numero(1), l.Texto(2)!, l.Texto(3)!, l.Texto(4)!, l.Texto(5)!) { Opciones = l.Texto(6) is { Length: > 0 } o ? JsonSerializer.Deserialize<Opciones>(o) : null }, coleccion);

    // ---------- Portadas ----------
    public string Caratula(long coleccion) => Path.Combine(miniaturas, "c" + coleccion.ToString(CultureInfo.InvariantCulture) + ".jpg");

    /// <summary>Con qué se dibuja la portada: su carátula, cuatro miniaturas o una. Un álbum tiene la misma en todas sus canciones.</summary>
    public IReadOnlyList<string> Portada(Coleccion c)
    {
        if (File.Exists(Caratula(c.Id))) return [Caratula(c.Id)];
        var hay = db.Pedir("SELECT descarga FROM en_coleccion WHERE coleccion = ? ORDER BY posicion = 0, posicion, descarga DESC LIMIT 24", l => Miniatura(l.Numero(0)), c.Id).Where(File.Exists).Take(4).ToArray();
        return hay.Length < 4 || c.Tipo == TipoColeccion.Album && c.EsMusica ? [.. hay.Take(1)] : hay;
    }

    static string NombreLimpio(string n) => string.Join(' ', n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var t && t.Length > LargoNombre ? t[..LargoNombre].Trim() : t;
    /// <summary>La hecha por el usuario que se llama así. Las de una lista pueden repetir nombre entre ellas y con estas.</summary>
    long? DeNombre(string nombre) => db.Pedir("SELECT id FROM colecciones WHERE (busca = ? OR busca LIKE ? ESCAPE '\\') AND clave IS NULL", l => (long?)l.Numero(0), SinTildes(nombre), Comodines().Replace(SinTildes(nombre), @"\$0") + "\u0001%").FirstOrDefault();

    /// <summary>Crea una colección, o devuelve la que ya haya hecho el usuario con ese nombre. Null si el nombre está vacío.</summary>
    public long? CrearColeccion(string nombre)
    {
        nombre = NombreLimpio(nombre);
        return nombre.Length == 0 ? null : DeNombre(nombre) ?? db.Insertar("INSERT INTO colecciones(nombre, busca, fecha) VALUES(?, ?, ?)", nombre, Libre(nombre, 0), DateTime.UtcNow.Ticks);
    }

    /// <summary>Falso si el nombre está vacío o si las dos las ha hecho el usuario y no las podría distinguir.</summary>
    public bool RenombrarColeccion(long id, string nombre)
    {
        nombre = NombreLimpio(nombre);
        if (nombre.Length == 0 || DeNombre(nombre) is { } otra && otra != id && Coleccion(id)?.Tipo == TipoColeccion.Mia) return false;
        db.Hacer("UPDATE colecciones SET nombre = ?, busca = ? WHERE id = ?", nombre, Libre(nombre, id), id);
        return true;
    }

    /// <summary>Deshace el grupo. Las descargas siguen en el historial y los archivos no se tocan.</summary>
    public void BorrarColeccion(long id)
    {
        db.Hacer("DELETE FROM en_coleccion WHERE coleccion = ?", id);
        db.Hacer("DELETE FROM faltan WHERE coleccion = ?", id);
        db.Hacer("DELETE FROM colecciones WHERE id = ?", id);
        try { File.Delete(Caratula(id)); } catch (IOException) { }
    }

    /// <summary>Si ya estaba, solo se le pone el sitio.</summary>
    /// <param name="clave">Con qué se reconoce en la lista original.</param>
    public void Meter(long coleccion, long descarga, int posicion = 0, string clave = "")
    {
        // Pueden haberla deshecho mientras se descargaba.
        db.Hacer("INSERT OR IGNORE INTO en_coleccion(coleccion, descarga, posicion) SELECT id, ?, ? FROM colecciones WHERE id = ?", descarga, posicion, coleccion);
        if (posicion > 0) db.Hacer("UPDATE en_coleccion SET posicion = ? WHERE coleccion = ? AND descarga = ?", posicion, coleccion, descarga);
        if (clave.Length > 0) db.Hacer("UPDATE en_coleccion SET clave = ? WHERE coleccion = ? AND descarga = ? AND clave = ''", clave, coleccion, descarga);
    }

    /// <summary>Lo que ya se tiene de una lista y sigue en el disco, por su clave en ella.</summary>
    public IReadOnlyDictionary<string, long> ClavesDe(long coleccion)
    {
        var r = new Dictionary<string, long>();
        foreach (var (clave, id, archivos) in db.Pedir("SELECT e.clave, d.id, d.archivos FROM en_coleccion e JOIN descargas d ON d.id = e.descarga WHERE e.coleccion = ? AND e.clave <> ''", l => (l.Texto(0)!, l.Numero(1), l.Texto(2)!), coleccion))
            if (JsonSerializer.Deserialize<RutaGuardada[]>(archivos)!.Any(a => File.Exists(a.Resolver(programa)))) r.TryAdd(clave, id);
        return r;
    }

    public void Sacar(long coleccion, long descarga) => db.Hacer("DELETE FROM en_coleccion WHERE coleccion = ? AND descarga = ?", coleccion, descarga);
    /// <summary>En qué colecciones está una descarga.</summary>
    public IReadOnlySet<long> ColeccionesDe(long descarga) => db.Pedir("SELECT coleccion FROM en_coleccion WHERE descarga = ?", l => l.Numero(0), descarga).ToHashSet();

    public string Miniatura(long id) => Path.Combine(miniaturas, id.ToString(CultureInfo.InvariantCulture) + ".jpg");

    public void Dispose() { db.Dispose(); viva?.Dispose(); }

    /// <summary>Para que «cancion» encuentre «Canción».</summary>
    static string SinTildes(string t) => string.Concat(t.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    [GeneratedRegex(@"[%_\\]")] private static partial Regex Comodines();
}
