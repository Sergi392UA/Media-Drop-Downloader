using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>«Lista» es algo que lleva a otras publicaciones, como un tablero o un disco: se abre, no se descarga.</summary>
public enum ClaseElemento { Video, Audio, Foto, Carrusel, Lista }

/// <summary>Una publicación de una lista o de un perfil, con lo poco que se sabe sin abrirla.</summary>
/// <param name="Numero">Su posición en la lista, empezando por 1.</param>
public sealed record Elemento(int Numero, ClaseElemento Clase)
{
    /// <summary>Null si no tiene dirección propia, como una foto dentro de un álbum: se pide por su posición.</summary>
    public Uri? Enlace { get; init; }
    public string? Titulo { get; init; }
    public string? Autor { get; init; }
    public string? Clave { get; init; }
    /// <summary>Cómo empieza la clave de lo que no tiene dirección propia: una foto de un álbum o una publicación de una red que no la da.</summary>
    public const string PorArchivo = "archivo:", PorSitio = "sitio:";
    /// <summary>Con qué se reconoce la próxima vez.</summary>
    public string Id => Clave ?? (Enlace is null ? "" : Redes.Normalizar(Enlace));
    public double? Segundos { get; init; }
    public DateOnly? Fecha { get; init; }
    /// <summary>YouTube solo dice «hace 3 semanas» en sus listas.</summary>
    public bool FechaAproximada { get; init; }
    public Uri? Miniatura { get; init; }
    public int Archivos { get; init; } = 1;
    public bool EnDirecto { get; init; }
    /// <summary>Un directo que todavía no ha empezado.</summary>
    public bool Programado { get; init; }
}

/// <summary>Cada apartado de un canal: vídeos, directos, Shorts.</summary>
public sealed record Seccion(string Nombre, Uri Enlace) { public override string ToString() => Nombre; }

/// <summary>Convierte lo que cuentan los motores en elementos para elegir.</summary>
static partial class LectorListas
{
    /// <summary>Cuántas publicaciones se piden cada vez.</summary>
    public const int Pagina = 30;
    /// <summary>Tope de archivos en la primera lectura, para no recorrer entero un álbum enorme.</summary>
    public const int TopeArchivos = 300;
    /// <summary>Ninguna red admite tantas fotos en una sola publicación: si hay más, es un álbum.</summary>
    const int MaximoCarrusel = 35;

    static string? T(JsonElement o, params string[] campos) => campos.Select(c => LectorAnalisis.Texto(o, c)).FirstOrDefault(t => t != null);

    // ---------- yt-dlp ----------

    public static Analisis YtDlp(Analisis a, JsonElement r, int desde)
    {
        var entradas = r.GetProperty("entries").EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToArray();
        Seccion[] secciones = [];
        Uri? fuente = null;
        // Un canal trae varias listas dentro: se enseña la primera y las demás quedan para elegir.
        if (entradas.Length > 0 && entradas.All(e => T(e, "_type") == "playlist" && T(e, "webpage_url") != null && e.TryGetProperty("entries", out _)))
        {
            secciones = [.. entradas.Select(e => new Seccion(NombreSeccion(T(e, "title") ?? ""), new Uri(T(e, "webpage_url")!)))];
            fuente = secciones[0].Enlace;
            entradas = [.. entradas[0].GetProperty("entries").EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)];
        }
        int hasta = desde - 1 + entradas.Length;
        int? total = secciones.Length > 0 ? null : (int?)LectorAnalisis.Numero(r, "playlist_count");
        var elementos = entradas.Select((e, i) => (e, i)).Where(x => T(x.e, "url") != null || T(x.e, "webpage_url") != null)
            .Select(x => DeYtDlp(x.e, desde + x.i)).OfType<Elemento>().ToArray();
        return a with
        {
            EsLista = true, Titulo = T(r, "title"), Autor = T(r, "uploader", "channel"), Clave = null, Segundos = null, Directo = false,
            Contenido = elementos, Elementos = elementos.Length, Secciones = secciones, Fuente = fuente,
            Total = total >= hasta ? total : null, HayMas = entradas.Length >= Pagina && (total is null || total > hasta)
        };
    }

    static Elemento? DeYtDlp(JsonElement e, int numero)
    {
        if (LectorAnalisis.Direccion(T(e, "url") ?? T(e, "webpage_url")) is not { } enlace) return null;
        string? tipo = T(e, "ie_key"), estado = T(e, "live_status");
        var clase = tipo is null || OtraLista().IsMatch(tipo) ? ClaseElemento.Lista
            : tipo.StartsWith("Soundcloud") || tipo.StartsWith("Bandcamp") ? ClaseElemento.Audio : ClaseElemento.Video;
        return new(numero, clase)
        {
            Enlace = enlace, Titulo = T(e, "title"), Autor = LectorAnalisis.SinTopic(T(e, "uploader", "channel")),
            Clave = tipo != null && T(e, "id") is { } id ? tipo + ":" + id : null,
            Segundos = LectorAnalisis.Numero(e, "duration") is > 0 and { } s ? s : null,
            Fecha = LectorAnalisis.Numero(e, "timestamp") is { } t and > 0 and < 1e11 ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds((long)t).LocalDateTime) : null,
            Miniatura = LectorAnalisis.ParaLista(e), FechaAproximada = tipo == "Youtube", EnDirecto = estado == "is_live", Programado = estado == "is_upcoming"
        };
    }

    static string NombreSeccion(string titulo)
    {
        string t = titulo[(titulo.LastIndexOf(" - ", StringComparison.Ordinal) is >= 0 and var i ? i + 3 : 0)..];
        return t switch { "Videos" => Frase("Vídeos"), "Live" => Frase("Directos"), "" => Frase("Otros"), _ => t };
    }

    [GeneratedRegex("(Tab|Playlist|Set|User|Album|Channel)$")] private static partial Regex OtraLista();

    // ---------- gallery-dl ----------

    /// <summary>
    /// Agrupa los archivos por publicación. Null si todos son de una sola, que es un carrusel normal.
    /// Las historias y los álbumes llegan como una sola publicación, pero se elige archivo por archivo.
    /// </summary>
    public static Analisis? GalleryDl(Analisis a, JsonElement[] mensajes, int desde)
    {
        var grupos = new List<(int Numero, List<JsonElement> Archivos)>();
        var otros = new List<Elemento>();
        foreach (var m in mensajes)
            switch (m[0].GetInt32())
            {
                case 2: grupos.Add((desde + grupos.Count, [])); break;
                case 3: if (grupos.Count == 0) grupos.Add((desde, [])); grupos[^1].Archivos.Add(m); break;
                case 6 when LectorAnalisis.Direccion(m[1].GetString()) is { } u:
                    otros.Add(new(desde + otros.Count, ClaseElemento.Lista) { Enlace = u, Titulo = T(m[2], "title", "name") ?? Uri.UnescapeDataString(u.AbsolutePath.Trim('/')) }); break;
            }
        bool llena = grupos.Count >= Pagina;
        // Una publicación solo de texto ocupa sitio en la cuenta, aunque no se enseñe.
        grupos.RemoveAll(g => g.Archivos.Count == 0);
        int archivos = grupos.Sum(g => g.Archivos.Count);
        if (archivos == 0)
            // Son otras listas, como los tableros de Pinterest: el texto de la primera no sirve de título.
            return a with { EsLista = true, Titulo = null, Contenido = otros, Elementos = otros.Count, HayMas = false, TieneImagenes = false, Miniatura = null };

        var primero = grupos[0].Archivos[0][2];
        bool porArchivos = grupos.Count == 1 && (archivos > MaximoCarrusel || T(primero, "subcategory") is "stories" or "highlights");
        if (grupos.Count == 1 && !porArchivos && desde == 1) return null;
        // Si se ha llegado al tope, la última publicación puede estar a medias: vendrá entera en la página siguiente.
        bool cortada = !porArchivos && archivos >= TopeArchivos && grupos.Count > 1;
        if (cortada) grupos.RemoveAt(grupos.Count - 1);
        Elemento[] elementos = porArchivos
            ? [.. grupos[0].Archivos.Select((f, i) => DeGalleryDl([f], desde + i, false))]
            : [.. grupos.Select(g => DeGalleryDl(g.Archivos, g.Numero, true))];
        return a with
        {
            EsLista = true, Titulo = Cuenta(primero) ?? a.Titulo, Autor = Cuenta(primero) ?? a.Autor, Contenido = elementos, Elementos = elementos.Length,
            PorArchivos = porArchivos, HayMas = cortada || (porArchivos ? archivos >= (desde > 1 ? Pagina : TopeArchivos) : llena)
        };
    }

    /// <summary>Lo que ha escrito el autor. En Facebook «title» es siempre «Photos», y en Bluesky «description» describe la foto.</summary>
    internal static string? Titular(JsonElement d) => T(d, "caption", "grid_title", "title", "text", "description", "content", "desc");

    static string? Cuenta(JsonElement d) => LectorAnalisis.Nombre(d, "user") ?? LectorAnalisis.Nombre(d, "author") ?? T(d, "fullname", "username");

    static Elemento DeGalleryDl(IReadOnlyList<JsonElement> archivos, int numero, bool conEnlace)
    {
        var d = archivos[0][2];
        var foto = archivos.FirstOrDefault(LectorAnalisis.EsImagen);
        var enlace = conEnlace ? EnlacePropio(d) : null;
        return new(numero, archivos.Count > 1 ? ClaseElemento.Carrusel : foto.ValueKind == JsonValueKind.Array ? ClaseElemento.Foto
            : T(d, "extension") is "mp3" or "m4a" ? ClaseElemento.Audio : ClaseElemento.Video)
        {
            Enlace = enlace, Archivos = archivos.Count, Clave = enlace is null ? DeArchivo(archivos[0][1].GetString(), conEnlace) : null,
            Titulo = Titular(d), Autor = Cuenta(d),
            Fecha = DateTime.TryParse(T(d, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var f) && f.Year > 1990 ? DateOnly.FromDateTime(f) : null,
            Miniatura = foto.ValueKind == JsonValueKind.Array ? LectorAnalisis.Direccion(foto[1].GetString()) : null,
            Segundos = LectorAnalisis.Numero(d, "duration") is > 0 and { } s ? s : null
        };
    }

    /// <summary>Lo que no tiene dirección propia se reconoce por el nombre de su archivo en la red. El servidor y la firma cambian cada vez.</summary>
    static string? DeArchivo(string? direccion, bool publicacion)
    {
        if (LectorAnalisis.Direccion(direccion) is not { } u) return null;
        // Un nombre corto, como «1.jpg», se repite en otros álbumes: se usa la ruta entera.
        string nombre = u.Segments[^1].Trim('/');
        return (publicacion ? Elemento.PorSitio : Elemento.PorArchivo) + (nombre.Length >= 14 ? nombre : u.AbsolutePath);
    }

    /// <summary>La dirección de la publicación. En las redes que no se conocen se pide por su posición.</summary>
    static Uri? EnlacePropio(JsonElement d)
    {
        string? De(string campo) => d.TryGetProperty("author", out var a) ? T(a, campo) : null;
        return LectorAnalisis.Direccion(T(d, "category") switch
        {
            "twitter" when Entero(d, "tweet_id") is { } id && De("name") is { } n => $"https://x.com/{n}/status/{id}",
            "instagram" => T(d, "post_url") ?? (T(d, "post_shortcode") is { } c ? $"https://www.instagram.com/p/{c}/" : null),
            "bluesky" when T(d, "post_id") is { } id && De("handle") is { } h => $"https://bsky.app/profile/{h}/post/{id}",
            "facebook" when T(d, "id") is { } id => $"https://www.facebook.com/photo/?fbid={id}",
            _ => null
        });
    }

    /// <summary>Los identificadores de X no caben en un número con decimales: se copian tal cual.</summary>
    static string? Entero(JsonElement d, string campo) => d.TryGetProperty(campo, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetRawText() : T(d, campo) : null;
}
