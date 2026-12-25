using System.Text.Json;
using System.Text.Json.Serialization;

namespace MediaDropDownloader.Core;

/// <summary>
/// Una descarga de la cola, apuntada para seguir con ella si la aplicación se cierra. Lleva el enlace de la publicación y lo
/// que se eligió. Nunca la sesión, ni las direcciones de los archivos, que van firmadas y caducan: al volver se busca otra vez.
/// </summary>
public sealed record Pendiente
{
    [JsonIgnore] public long Id { get; init; }
    /// <summary>La colección a la que va, o cero.</summary>
    [JsonIgnore] public long Coleccion { get; init; }
    /// <summary>Ya se descargó. Se guarda hasta que acabe su lista, para saber por dónde iba.</summary>
    [JsonIgnore] public bool Hecho { get; init; }

    public RutaGuardada Destino { get; init; } = new("", null);
    /// <summary>Null si no se puede recuperar: un directo o un enlace firmado. Entonces solo sirve para limpiar su carpeta.</summary>
    public Uri? Enlace { get; init; }
    public Uri? Fuente { get; init; }
    public string Motor { get; init; } = "";
    public bool Empezado { get; init; }
    public string? Titulo { get; init; }
    public string? Autor { get; init; }
    public string? Clave { get; init; }
    public DateOnly? Publicado { get; init; }
    public double? Segundos { get; init; }
    public int Elementos { get; init; }
    public bool TieneVideo { get; init; }
    public bool TieneAudio { get; init; }
    public bool TieneImagenes { get; init; }
    public string? Solo { get; init; }
    public bool PorArchivos { get; init; }
    public Opciones Opciones { get; init; } = new();
    public Subtitulo? Subtitulo { get; init; }
    /// <summary>En segundos.</summary>
    public double[]? Fragmento { get; init; }
    public IReadOnlyList<Elemento> Piezas { get; init; } = [];

    public static Pendiente De(Busqueda b, Opciones o, RutaGuardada destino, IReadOnlyList<Elemento> piezas, bool empezado)
    {
        var a = b.Mejor;
        if (a.Directo || !Redes.SePuedeGuardar(b.Enlace)) return new() { Destino = destino };
        return new()
        {
            Destino = destino, Enlace = b.Enlace, Fuente = a.Fuente is { } f && Redes.SePuedeGuardar(f) ? f : null, Motor = a.Motor, Empezado = empezado,
            Titulo = a.Titulo, Autor = a.Autor, Clave = a.Clave, Publicado = a.Publicado, Segundos = a.Segundos, Elementos = a.Elementos,
            TieneVideo = a.TieneVideo, TieneAudio = a.TieneAudio, TieneImagenes = a.TieneImagenes, Solo = a.Solo, PorArchivos = a.PorArchivos,
            Opciones = o, Subtitulo = o.Subtitulo, Fragmento = o.Fragmento is { } g ? [g.Inicio.TotalSeconds, g.Fin.TotalSeconds] : null,
            // La miniatura es una dirección firmada en muchas redes.
            Piezas = [.. piezas.Select(e => e with { Miniatura = null, Enlace = e.Enlace is { } u && Redes.SePuedeGuardar(u) ? u : null })]
        };
    }

    /// <summary>Para la cola. Se busca de nuevo cuando le toque; lo que se pide por su sitio en un álbum no hace falta buscarlo.</summary>
    [JsonIgnore] public Busqueda Busqueda => new(Enlace!, Redes.Identificar(Enlace!), new(Motor, Fallo.Ninguno, "")
    {
        SinAbrir = Solo is null, Fuente = Solo is null ? null : Fuente, Titulo = Titulo, Autor = Autor, Clave = Clave, Publicado = Publicado, Segundos = Segundos,
        Elementos = Elementos, TieneVideo = TieneVideo, TieneAudio = TieneAudio, TieneImagenes = TieneImagenes, Solo = Solo, PorArchivos = PorArchivos
    }, []);

    [JsonIgnore] public Opciones ConTodo => Opciones with { Subtitulo = Subtitulo, Fragmento = Fragmento is [var de, var a] ? (TimeSpan.FromSeconds(de), TimeSpan.FromSeconds(a)) : null };
}

public sealed partial class Historial
{
    // Puede haber dos ventanas abiertas con los mismos datos. Cada una tiene abierto un archivo mientras vive: lo que
    // está bajando una no se le ofrece a la otra. Windows lo borra solo aunque el programa se cierre de golpe.
    readonly string ventana = Guid.NewGuid().ToString("N")[..12];
    readonly Lock abriendo = new();
    FileStream? viva;
    string Senal(string cual) => Path.Combine(temporal, "queue-" + cual + ".open");

    void Vivir()
    {
        lock (abriendo)
        {
            if (viva != null) return;
            Directory.CreateDirectory(temporal);
            viva = new(Senal(ventana), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
    }

    bool SigueAbierta(string cual)
    {
        if (cual == ventana) return true;
        // Si no estaba cerrada bien, el archivo sigue ahí pero ya no lo tiene nadie.
        try { File.Delete(Senal(cual)); return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    static readonly JsonSerializerOptions Corto = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    /// <summary>Apunta una descarga de la cola, o la cambia si ya tiene número. Devuelve el número.</summary>
    public long Guardar(Pendiente p)
    {
        Vivir();
        string datos = JsonSerializer.Serialize(p, Corto);
        if (p.Id == 0) return db.Insertar("INSERT INTO pendientes(coleccion, ventana, datos) VALUES(?,?,?)", p.Coleccion, ventana, datos);
        db.Hacer("INSERT INTO pendientes(id, coleccion, ventana, datos) VALUES(?,?,?,?) ON CONFLICT(id) DO UPDATE SET datos = excluded.datos, hecho = 0", p.Id, p.Coleccion, ventana, datos);
        return p.Id;
    }

    /// <summary>Muchas de una vez: o se apuntan todas o ninguna, y tarda lo que una.</summary>
    public void Junto(Action hacer) => db.EnBloque(hacer);

    /// <summary>Ya se ha descargado. Si es de una colección se recuerda hasta que no quede nada suyo por bajar.</summary>
    public void PendienteHecho(long id, long coleccion) => db.EnBloque(() =>
    {
        if (coleccion == 0) db.Hacer("DELETE FROM pendientes WHERE id = ?", id);
        else db.Hacer("UPDATE pendientes SET hecho = 1 WHERE id = ?", id);
        Vaciar(coleccion);
    });

    /// <summary>Ya no se quiere, o no se va a poder.</summary>
    public void QuitarPendiente(long id, long coleccion) => db.EnBloque(() => { db.Hacer("DELETE FROM pendientes WHERE id = ?", id); Vaciar(coleccion); });

    void Vaciar(long coleccion)
    {
        if (coleccion != 0) db.Hacer("DELETE FROM pendientes WHERE coleccion = ?1 AND hecho = 1 AND ventana = ?2 AND NOT EXISTS(SELECT 1 FROM pendientes WHERE coleccion = ?1 AND hecho = 0 AND ventana = ?2)", coleccion, ventana);
    }

    /// <summary>Lo que dejó a medias una ventana que ya no está abierta. Desde ahora es de esta.</summary>
    public IReadOnlyList<Pendiente> RecogerPendientes()
    {
        List<Pendiente> r = [];
        Vivir();
        foreach (var f in Directory.EnumerateFiles(temporal, "queue-*.open")) SigueAbierta(Path.GetFileNameWithoutExtension(f)["queue-".Length..]); // Restos de un apagón.
        db.EnBloque(() =>
        {
            foreach (var otra in db.Pedir("SELECT DISTINCT ventana FROM pendientes", l => l.Texto(0)!).Where(v => !SigueAbierta(v)))
            {
                foreach (var (id, coleccion, hecho, datos) in db.Pedir("SELECT id, coleccion, hecho, datos FROM pendientes WHERE ventana = ? ORDER BY id", l => (l.Numero(0), l.Numero(1), l.Numero(2) != 0, l.Texto(3)!), otra))
                    try { r.Add(JsonSerializer.Deserialize<Pendiente>(datos)! with { Id = id, Coleccion = coleccion, Hecho = hecho }); }
                    catch (JsonException) { db.Hacer("DELETE FROM pendientes WHERE id = ?", id); } // De una versión que lo guardaba de otra forma.
                db.Hacer("UPDATE pendientes SET ventana = ? WHERE ventana = ?", ventana, otra);
            }
        });
        return r;
    }

    /// <summary>Borra las imágenes de lo que ya no está en la cola, por si la aplicación se cerró de golpe.</summary>
    public void LimpiarMiniaturasPendientes()
    {
        var hay = db.Pedir("SELECT id FROM pendientes", l => MiniaturaPendiente(l.Numero(0))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(miniaturas, "p*.jpg").Where(f => !hay.Contains(f)))
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>La imagen que se enseña en la cola. Se borra al terminar.</summary>
    public string MiniaturaPendiente(long id) => Path.Combine(miniaturas, "p" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".jpg");
}
