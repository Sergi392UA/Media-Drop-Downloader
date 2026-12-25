using System.Text.Json;
using System.Text.Json.Serialization;

namespace MediaDropDownloader.Core;

public enum Aspecto { Oscuro, Claro, Windows }
public enum VistaHistorial { Colecciones, PorDia }

/// <summary>
/// Una ruta que sobrevive a cambiar de equipo o de letra de unidad. Si está en la misma unidad que el
/// programa se guarda también relativa a su carpeta, para que funcione desde un USB; la completa sirve
/// por si lo que se mueve es la carpeta del programa.
/// </summary>
public sealed record RutaGuardada(string Completa, string? Relativa)
{
    public static RutaGuardada De(string ruta, string programa)
    {
        ruta = Path.GetFullPath(ruta);
        string r = Path.GetRelativePath(programa, ruta);
        return new(ruta, Path.IsPathRooted(r) ? null : r);
    }

    public string Resolver(string programa)
    {
        string? r = Relativa is null ? null : Path.GetFullPath(Relativa, programa);
        if (r != null && Path.Exists(r)) return r;
        if (r is null || Path.Exists(Completa)) return Completa;
        return Directory.Exists(Path.GetPathRoot(Completa)) ? Completa : r;
    }
}

public sealed record Ajustes
{
    /// <summary>Sin valor, la carpeta «downloads» del programa.</summary>
    public RutaGuardada? Carpeta { get; init; }
    /// <summary>Cómo se llaman los archivos: texto y datos entre llaves (ver <see cref="Plantilla"/>).</summary>
    public string Nombre { get; init; } = Plantilla.PorDefecto;
    public bool SubcarpetaPorRed { get; init; } = true;
    public bool AvisarRepetidos { get; init; } = true;
    public int ALaVez { get; init; } = 2;
    public int? LimiteMB { get; init; }
    public Aspecto Aspecto { get; init; }
    /// <summary>«en», «es»... Sin valor, el de Windows.</summary>
    public string? Idioma { get; init; }
    /// <summary>El tema de color. Cada uno tiene su versión oscura y clara.</summary>
    public string Tema { get; init; } = "Original";
    public bool AvisarAlTerminar { get; init; } = true;
    /// <summary>La última que se usó en el historial.</summary>
    public VistaHistorial Vista { get; init; }
    /// <summary>Permite mirar si hay sesión en el navegador y ofrecerla. Apagado de fábrica; usarla lo decide el usuario en cada red.</summary>
    public bool SesionNavegador { get; init; }
    /// <summary>De qué navegador. Sin valor, el primero que haya.</summary>
    public string? Navegador { get; init; }
    /// <summary>Solo la ruta: su contenido no se guarda en ningún sitio.</summary>
    public RutaGuardada? ArchivoCookies { get; init; }
    /// <summary>Redes en las que se ha elegido «Usar siempre en esta red».</summary>
    public IReadOnlyList<string> RedesConSesion { get; init; } = [];
    public Opciones UltimasOpciones { get; init; } = new() { Alto = 1080 };
    public DateTime? MotoresComprobados { get; init; }
    /// <summary>Versiones nuevas encontradas en la última comprobación.</summary>
    public Dictionary<string, string> MotoresNuevos { get; init; } = [];
    /// <summary>Mirar una vez al día si hay una versión nueva de la aplicación.</summary>
    public bool AvisarVersion { get; init; } = true;
    public DateTime? VersionComprobada { get; init; }
    /// <summary>La última encontrada, con su firma: se comprueba cada vez que se lee.</summary>
    public string? VersionNueva { get; init; }
    /// <summary>De esta ya no se avisa.</summary>
    public string? VersionSaltada { get; init; }
}

/// <summary>Lee y escribe data/settings.json.</summary>
public sealed class ArchivoAjustes(Ubicaciones sitio)
{
    static readonly JsonSerializerOptions Formato = new()
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };
    readonly string archivo = Path.Combine(sitio.Datos, "settings.json");

    /// <summary>Si el archivo está estropeado se aparta y se empieza con los valores de fábrica.</summary>
    public Ajustes Leer()
    {
        try
        {
            if (!File.Exists(archivo)) return new();
            var a = JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(archivo), Formato) ?? new();
            // Hasta la 1.0 el nombre se elegía entre tres fijos.
            string nombre = a.Nombre switch { "AutorTitulo" or "" or null => Plantilla.PorDefecto, "Titulo" => "{título}", "FechaAutorTitulo" => "{fecha} - {autor} - {título}", var n => n };
            return a with { Nombre = nombre, ALaVez = Math.Clamp(a.ALaVez, 1, 4), LimiteMB = a.LimiteMB is > 0 ? a.LimiteMB : null };
        }
        catch (JsonException)
        {
            try { File.Move(archivo, archivo + ".estropeado", overwrite: true); } catch (IOException) { }
            return new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Escribe primero en otro archivo: si se va la luz a medias, el anterior sigue entero.</summary>
    public void Guardar(Ajustes a)
    {
        Directory.CreateDirectory(sitio.Datos);
        File.WriteAllText(archivo + ".nuevo", JsonSerializer.Serialize(a, Formato));
        File.Move(archivo + ".nuevo", archivo, overwrite: true);
    }
}
