namespace Bajatodo.Nucleo;

public enum TipoDescarga { Video, Audio, Imagen }
public enum FormatoVideo { Mp4, Mkv, Webm, Mov }
public enum FormatoAudio { Mp3, M4a, Opus, Flac, Wav }
public enum FormatoFoto { Original, Jpg, Png }

/// <summary>Una calidad que existe de verdad en el enlace, con el tamaño aproximado de lo que se bajaría.</summary>
public sealed record Calidad(int Alto, int? Fps, string? Codec, long? Bytes);

public sealed record Subtitulo(string Idioma, string Nombre, bool Automatico);

/// <summary>Lo que elige el usuario.</summary>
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
    public Subtitulo? Subtitulo { get; init; }
    public bool SubtituloDentro { get; init; }
    public bool GuardarMiniatura { get; init; }
    public (TimeSpan Inicio, TimeSpan Fin)? Fragmento { get; init; }
    public long? BytesPorSegundo { get; init; }
}

/// <summary>Lo que un motor cuenta de un enlace, o el motivo por el que no ha podido.</summary>
public sealed record Analisis(string Motor, Fallo Fallo, string Detalle)
{
    public string? Titulo { get; init; }
    public string? Autor { get; init; }
    public double? Segundos { get; init; }
    public bool Directo { get; init; }
    /// <summary>Lista, canal o perfil: se elige qué bajar en la fase 5.</summary>
    public bool EsLista { get; init; }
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
    /// <summary>Direcciones directas que ha encontrado LectorReddit. Llevan firma: no se registran.</summary>
    public Uri? Video { get; init; }
    public IReadOnlyList<Uri> Imagenes { get; init; } = [];
}

/// <summary>Resultado de buscar un enlace con todos los motores que hagan falta.</summary>
public sealed record Busqueda(Uri Enlace, Red Red, Analisis Mejor, IReadOnlyList<Analisis> Intentos);

public enum Etapa { Descargando, Convirtiendo, Guardando }

public sealed record Avance(Etapa Etapa, double? Fraccion)
{
    public double? BytesPorSegundo { get; init; }
    public TimeSpan? Queda { get; init; }
    public int Hechos { get; init; }
}

public sealed record Descarga(Fallo Fallo, string Detalle, IReadOnlyList<string> Archivos);
