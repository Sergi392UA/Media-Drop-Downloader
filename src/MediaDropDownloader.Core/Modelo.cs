using System.Text.Json.Serialization;

namespace MediaDropDownloader.Core;

public enum TipoDescarga { Video, Audio, Imagen }
public enum FormatoVideo { Mp4, Mkv, Webm, Mov }
public enum FormatoAudio { Mp3, M4a, Opus, Flac, Wav }
public enum FormatoFoto { Original, Jpg, Png }

/// <summary>Una calidad que existe de verdad en el enlace, con el tamaño aproximado de lo que se bajaría.</summary>
public sealed record Calidad(int Alto, int? Fps, string? Codec, long? Bytes);

public sealed record Subtitulo(string Idioma, string Nombre, bool Automatico);

/// <summary>Lo que elige el usuario. Lo marcado con JsonIgnore es de cada descarga y no se recuerda.</summary>
public sealed record Opciones
{
    public TipoDescarga Tipo { get; init; }
    public FormatoVideo Video { get; init; }
    public FormatoAudio Audio { get; init; }
    public FormatoFoto Foto { get; init; }
    /// <summary>Resolución máxima (1080, 720...). Sin valor, la mejor que haya.</summary>
    public int? Alto { get; init; }
    /// <summary>Solo para MP3. Sin valor, la mejor calidad variable.</summary>
    public int? Kbps { get; init; }
    [JsonIgnore] public Subtitulo? Subtitulo { get; init; }
    public bool SubtituloDentro { get; init; }
    public bool GuardarMiniatura { get; init; }
    [JsonIgnore] public (TimeSpan Inicio, TimeSpan Fin)? Fragmento { get; init; }
    /// <summary>En un directo, bajar también lo ya emitido. Solo en las webs que lo permiten.</summary>
    [JsonIgnore] public bool DesdeElPrincipio { get; init; }
    [JsonIgnore] public long? BytesPorSegundo { get; init; }
    [JsonIgnore] public string Nombre { get; init; } = Plantilla.PorDefecto;
    /// <summary>Si se baja de una lista, cuál y en qué sitio va.</summary>
    [JsonIgnore] public SitioEnLista? Sitio { get; init; }
    /// <summary>De una canción buscada por su nombre: manda este y no el que tenga el vídeo. Se guarda con lo que falta, para reintentarlo igual.</summary>
    public Cancion? Cancion { get; init; }
}

/// <summary>Cómo se llama una canción en la lista de la que sale. El álbum solo se sabe si la lista es un álbum.</summary>
public sealed record Cancion(string Titulo, string Artista)
{
    public string? Album { get; init; }
    public string? AutorAlbum { get; init; }
    public int? Pista { get; init; }
}

/// <summary>Lo que un motor cuenta de un enlace, o el motivo por el que no ha podido.</summary>
public sealed record Analisis(string Motor, Fallo Fallo, string Detalle)
{
    public string? Titulo { get; init; }
    public string? Autor { get; init; }
    /// <summary>Identificador de la publicación en su red, si el motor lo da.</summary>
    public string? Clave { get; init; }
    /// <summary>De una canción, si la red lo dice.</summary>
    public string? Album { get; init; }
    public int? Pista { get; init; }
    public DateOnly? Publicado { get; init; }
    public double? Segundos { get; init; }
    public bool Directo { get; init; }
    /// <summary>Lista, canal o perfil: se elige qué bajar de <see cref="Contenido"/>.</summary>
    public bool EsLista { get; init; }
    public IReadOnlyList<Elemento> Contenido { get; init; } = [];
    public IReadOnlyList<Seccion> Secciones { get; init; } = [];
    /// <summary>Cuántas publicaciones tiene la lista entera, si la red lo dice.</summary>
    public int? Total { get; init; }
    public bool HayMas { get; init; }
    /// <summary>Los números de los elementos son de archivos (un álbum) y no de publicaciones.</summary>
    public bool PorArchivos { get; init; }
    /// <summary>Qué posiciones de la lista hay que bajar, separadas por comas.</summary>
    public string? Solo { get; init; }
    /// <summary>La dirección a la que ha llevado el enlace, si no es la misma.</summary>
    public Uri? Fuente { get; init; }
    /// <summary>Sale de una lista y todavía no se ha abierto: la cola la busca cuando le toca.</summary>
    public bool SinAbrir { get; init; }
    public int Elementos { get; init; }
    public bool TieneVideo { get; init; }
    public bool TieneAudio { get; init; }
    public bool TieneImagenes { get; init; }
    public IReadOnlyList<Calidad> Calidades { get; init; } = [];
    public IReadOnlyList<Subtitulo> Subtitulos { get; init; } = [];
    /// <summary>Tamaño de la mejor pista de sonido.</summary>
    public long? BytesAudio { get; init; }
    public bool HayWebm { get; init; }
    /// <summary>Imagen para enseñar en la ficha. Puede llevar firma: no se registra.</summary>
    public Uri? Miniatura { get; init; }
    public (int Ancho, int Alto)? TamanoImagen { get; init; }
    /// <summary>Posición de los elementos que solo son una foto (0 si la publicación tiene uno solo).</summary>
    public IReadOnlyList<int> SoloFotos { get; init; } = [];
    /// <summary>Los títulos leídos en Spotify. Todavía no se sabe de dónde se bajará cada uno.</summary>
    public ListaSpotify? Canciones { get; init; }
    /// <summary>Direcciones directas que ha encontrado LectorReddit. Llevan firma: no se registran.</summary>
    public Uri? Video { get; init; }
    public IReadOnlyList<Uri> Imagenes { get; init; } = [];
}

/// <summary>Resultado de buscar un enlace con todos los motores que hagan falta.</summary>
public sealed record Busqueda(Uri Enlace, Red Red, Analisis Mejor, IReadOnlyList<Analisis> Intentos)
{
    /// <summary>La sesión con la que se ha encontrado, para descargarlo con la misma. No pasa al historial.</summary>
    public Sesion? Sesion { get; init; }
    /// <summary>Para saber si ya se descargó: youtu.be/X y youtube.com/watch?v=X son lo mismo.</summary>
    public string Clave => Mejor.Clave ?? Redes.Normalizar(Enlace);
}

public enum Etapa { Descargando, Convirtiendo, Guardando, Grabando }

public sealed record Avance(Etapa Etapa, double? Fraccion)
{
    public double? BytesPorSegundo { get; init; }
    public TimeSpan? Queda { get; init; }
    public int Hechos { get; init; }
    /// <summary>De un directo: lo que ocupa y el tiempo que lleva.</summary>
    public long Bytes { get; init; }
    public TimeSpan Lleva { get; init; }
}

public sealed record Descarga(Fallo Fallo, string Detalle, IReadOnlyList<string> Archivos);
