using System.Text;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>De dónde sale una colección. Los números se guardan en la base de datos: no cambiarlos de orden.</summary>
public enum TipoColeccion { Mia, Lista, Album, Perfil }

/// <summary>Qué es una descarga, para filtrar. También se guarda como número.</summary>
public enum Clase { SinMirar, Musica, Video, Foto }

/// <summary>Un grupo de cosas del historial. Los archivos no se mueven de sitio al meterlos, sacarlos o cambiarle el nombre.</summary>
public sealed record Coleccion(long Id, string Nombre, int Cuantas, long Bytes)
{
    public TipoColeccion Tipo { get; init; }
    /// <summary>La lista o el perfil del que sale. Vacío si la ha hecho el usuario.</summary>
    public string Enlace { get; init; } = "";
    public string Red { get; init; } = "";
    public string Autor { get; init; } = "";
    /// <summary>Cuántas publicaciones tiene la lista original, si la red lo dice. Cero si no se sabe.</summary>
    public int Total { get; init; }
    public string? Carpeta { get; init; }
    /// <summary>Se mantiene al día un archivo .m3u8 en su carpeta.</summary>
    public bool ConLista { get; init; }
    /// <summary>Lo que se pidió y no se ha conseguido.</summary>
    public int Faltan { get; init; }
    public int Musica { get; init; }
    public int Videos { get; init; }
    public int Fotos { get; init; }
    public long Segundos { get; init; }
    public bool EsMusica => Musica * 2 > Cuantas;
}

/// <summary>Algo que se pidió de una lista y no está. El motivo vacío es que todavía no se ha intentado.</summary>
public sealed record Falta(string Clave, int Posicion, string Titulo, string Autor, string Enlace, string Motivo)
{
    public Opciones? Opciones { get; init; }
}

/// <summary>El sitio de una descarga en su lista, para el nombre del archivo.</summary>
/// <param name="Numerar">Es música de una lista o de un álbum: el número va delante aunque el nombre elegido no lo lleve.</param>
public sealed record SitioEnLista(string Lista, int Posicion, int Total, bool Numerar)
{
    public string Album { get; init; } = "";
    public string Numero => Posicion <= 0 ? "" : Posicion.ToString(new string('0', Math.Max(2, Math.Max(Total, Posicion).ToString().Length)));
}

/// <summary>La lista, el álbum o el perfil del que se está descargando.</summary>
public sealed partial record OrigenColeccion(TipoColeccion Tipo, string Nombre, Uri Enlace, string Red)
{
    public string Autor { get; init; } = "";
    public int Total { get; init; }

    /// <summary>
    /// Lo que la identifica: dos listas pueden llamarse igual, y el mismo enlace se puede compartir escrito de varias formas.
    /// Los apartados de un canal (/videos, /shorts) son el mismo canal.
    /// </summary>
    public string Clave => EnYouTube(Enlace) && Parametro(Enlace, "list") is { } id ? "lista:" + id
        : Tipo == TipoColeccion.Perfil ? Apartado().Replace(Redes.Normalizar(Enlace), "") : Redes.Normalizar(Enlace);

    public static OrigenColeccion De(Busqueda b, string nombre) => new(TipoDe(b.Enlace, b.Mejor), nombre, b.Enlace, b.Red.Nombre) { Autor = b.Mejor.Autor ?? "", Total = b.Mejor.Total ?? 0 };

    /// <summary>Ningún motor dice con claridad si es un álbum, una lista o un perfil: se sabe por la forma del enlace.</summary>
    public static TipoColeccion TipoDe(Uri u, Analisis a)
    {
        string ruta = u.AbsolutePath.ToLowerInvariant();
        int partes = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
        if (EnYouTube(u) && Parametro(u, "list") is { } id) return id.StartsWith("OLAK5uy_") ? TipoColeccion.Album : TipoColeccion.Lista;
        if (a.Secciones.Count > 0) return TipoColeccion.Perfil;
        // En Vimeo «album» es el nombre antiguo de sus listas.
        if (DeLista().IsMatch(ruta) || Es(u, "vimeo.com") && ruta.Contains("/album/")) return TipoColeccion.Lista;
        if (DeAlbum().IsMatch(ruta)) return TipoColeccion.Album;
        if (ruta.Contains("/stories/")) return TipoColeccion.Perfil;
        if (a.PorArchivos) return TipoColeccion.Album;
        if (u.Host.Contains("pinterest.")) return partes > 1 ? TipoColeccion.Lista : TipoColeccion.Perfil;
        return a.Motor == Argumentos.GalleryDl || ruta.StartsWith("/@") || DePerfil().IsMatch(ruta) || Es(u, "soundcloud.com") ? TipoColeccion.Perfil : TipoColeccion.Lista;
    }

    static bool Es(Uri u, string dominio) => u.Host == dominio || u.Host.EndsWith("." + dominio);
    static bool EnYouTube(Uri u) => Es(u, "youtube.com") || Es(u, "youtu.be");
    static string? Parametro(Uri u, string cual) => u.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0] == cual && p[1].Length > 0)?[1];

    [GeneratedRegex(@"/(videos|shorts|streams|live|featured|tracks)$")] private static partial Regex Apartado();
    [GeneratedRegex(@"/(playlists?|sets|showcase|collections?|lists?)(/|$)")] private static partial Regex DeLista();
    [GeneratedRegex(@"/(albums?|media/set)(/|$)")] private static partial Regex DeAlbum();
    [GeneratedRegex(@"^/(channel|c|user|users|profile)/")] private static partial Regex DePerfil();
}

/// <summary>Una lista de reproducción: un archivo de texto con los nombres de los archivos en orden, que abren casi todos los reproductores.</summary>
public static class ListaM3u
{
    /// <param name="junto">Carpeta desde la que se escriben las rutas. Null para escribirlas enteras.</param>
    public static string Texto(IEnumerable<Entrada> entradas, string? junto)
    {
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var e in entradas)
            if (e.Archivos.FirstOrDefault(SeOye) is { } f)
            {
                string titulo = (e.Autor.Length > 0 ? $"{e.Autor} - {e.Titulo}" : e.Titulo).ReplaceLineEndings(" ");
                // En otra unidad no hay ruta relativa: Windows devuelve la completa.
                sb.Append($"#EXTINF:{(e.Segundos > 0 ? e.Segundos : -1)},{titulo}\n{(junto is null ? f : Path.GetRelativePath(junto, f))}\n");
            }
        return sb.ToString();
    }

    /// <summary>
    /// Lo mismo en el formato de Microsoft. Windows 11 no trae ningún programa para .m3u8, pero sí para este, y al ser XML
    /// no hay duda de cómo se leen las tildes.
    /// </summary>
    public static string Wpl(string nombre, IEnumerable<Entrada> entradas) => "<?wpl version=\"1.0\"?>\n" + new System.Xml.Linq.XElement("smil",
        new System.Xml.Linq.XElement("head", new System.Xml.Linq.XElement("title", nombre)),
        new System.Xml.Linq.XElement("body", new System.Xml.Linq.XElement("seq", entradas.Select(e => e.Archivos.FirstOrDefault(SeOye)).OfType<string>()
            .Select(f => new System.Xml.Linq.XElement("media", new System.Xml.Linq.XAttribute("src", f)))))) + "\n";

    public static bool SeOye(string archivo) => Clases.De(archivo) is Clase.Musica or Clase.Video;

    /// <summary>Escribe en otro archivo y lo cambia de golpe. Va en UTF-8 sin marca, que es lo que significa el 8 de .m3u8.</summary>
    public static void Guardar(string archivo, string texto)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        File.WriteAllText(archivo + ".nuevo", texto, new UTF8Encoding(false));
        File.Move(archivo + ".nuevo", archivo, overwrite: true);
    }
}

public static class Clases
{
    public static Clase De(string archivo) => Path.GetExtension(archivo).ToLowerInvariant() switch
    {
        ".mp3" or ".m4a" or ".opus" or ".flac" or ".wav" or ".ogg" or ".aac" or ".wma" => Clase.Musica,
        ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".avi" or ".flv" or ".ts" or ".3gp" => Clase.Video,
        ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".heic" or ".avif" or ".bmp" => Clase.Foto,
        _ => Clase.SinMirar
    };

    /// <summary>Un vídeo con su miniatura guardada es un vídeo; un carrusel con más fotos que vídeos, fotos.</summary>
    public static Clase De(IEnumerable<string> archivos)
    {
        var c = archivos.Select(De).ToArray();
        int videos = c.Count(x => x == Clase.Video), fotos = c.Count(x => x == Clase.Foto);
        return c.Contains(Clase.Musica) ? Clase.Musica : videos > 0 && videos >= fotos ? Clase.Video : Clase.Foto;
    }
}
