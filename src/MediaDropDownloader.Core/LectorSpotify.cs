using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

public enum TipoSpotify { Lista, Album, Cancion }

/// <summary>Una canción tal como la nombra Spotify. Es lo único que se lee de allí.</summary>
/// <param name="Posicion">Su sitio en la lista, empezando por 1.</param>
public sealed record CancionPedida(int Posicion, string Titulo, IReadOnlyList<string> Artistas, double Segundos)
{
    /// <summary>Identificador en Spotify, para reconocerla al volver a leer la lista. No sirve para descargarla.</summary>
    public string Clave { get; init; } = "";
    /// <summary>Está publicada como episodio de un pódcast, no como canción.</summary>
    public bool Podcast { get; init; }
    public string Artista => string.Join(", ", Artistas);
}

public sealed record ListaSpotify(TipoSpotify Tipo, string Titulo, IReadOnlyList<CancionPedida> Canciones, Uri Enlace)
{
    /// <summary>Quien firma el álbum. En una lista va vacío.</summary>
    public string? Autor { get; init; }
    public Uri? Caratula { get; init; }
    public int? Ano { get; init; }
    /// <summary>La página enseña como mucho 100: si llega a ese tope, no se sabe si la lista sigue.</summary>
    public bool PuedeHaberMas { get; init; }
}

/// <summary>
/// Lee los títulos de una lista, un álbum o una canción de Spotify en la página pública que Spotify ofrece para
/// incrustarlos en otras webs. Una sola lectura, sin cookies, sin sesión y sin hacerse pasar por un navegador. La
/// página trae una clave de acceso temporal y avances de 30 segundos: no se usan, no se guardan y no se registran.
/// Si Spotify la cambia o la cierra, se dice; no se prueban otras vías.
/// </summary>
public static partial class LectorSpotify
{
    public const string Red = "Spotify";
    /// <summary>Cómo se llama en redes.json, junto a los motores de verdad.</summary>
    public const string Motor = "spotify-publico";

    /// <summary>Lo mismo, como lo entiende el resto de la aplicación: algo que se abre para elegir.</summary>
    internal static async Task<Analisis> Analizar(Uri enlace, CancellationToken cancelar, HttpMessageHandler? red)
    {
        var (l, fallo, detalle) = await Leer(enlace, cancelar, red);
        return new(Motor, fallo, detalle) { Titulo = l?.Titulo, Autor = l?.Autor, EsLista = l != null, Total = l?.Canciones.Count, TieneAudio = l != null, Canciones = l };
    }

    /// <summary>Lo máximo que enseña la página.</summary>
    public const int Tope = 100;

    static HttpClient CrearWeb(HttpMessageHandler? red)
    {
        var w = new HttpClient(red ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 10 << 20 };
        w.DefaultRequestHeaders.UserAgent.ParseAdd("descargador-portable/1.0");
        return w;
    }

    public static bool EsSuyo(Uri u) => u.Host.ToLowerInvariant() is "open.spotify.com" or "play.spotify.com" or "spotify.link";

    /// <summary>Qué es y su identificador, o null si es otra cosa (un artista, un perfil...).</summary>
    public static (TipoSpotify Tipo, string Id)? LeerId(Uri enlace)
    {
        if (!EsSuyo(enlace) || Forma().Match(enlace.AbsolutePath) is not { Success: true } m) return null;
        return (m.Groups[1].Value switch { "playlist" => TipoSpotify.Lista, "album" => TipoSpotify.Album, _ => TipoSpotify.Cancion }, m.Groups[2].Value);
    }

    static string Nombre(TipoSpotify t) => t switch { TipoSpotify.Lista => "playlist", TipoSpotify.Album => "album", _ => "track" };

    /// <summary>El enlace sin lo que añade Spotify al compartirlo, que identifica a quien lo comparte.</summary>
    public static Uri Limpio(TipoSpotify tipo, string id) => new($"https://open.spotify.com/{Nombre(tipo)}/{id}");

    /// <param name="red">Solo en las pruebas, para no salir a internet.</param>
    public static async Task<(ListaSpotify? Lista, Fallo Fallo, string Detalle)> Leer(Uri enlace, CancellationToken cancelar = default, HttpMessageHandler? red = null)
    {
        if (LeerId(enlace) is not var (tipo, id)) return (null, Fallo.NoCompatible, "");
        using var web = CrearWeb(red);
        try
        {
            using var r = await web.GetAsync($"https://open.spotify.com/embed/{Nombre(tipo)}/{id}", cancelar);
            if (!r.IsSuccessStatusCode)
                return (null, DeEstado((int)r.StatusCode), $"open.spotify.com ha contestado {(int)r.StatusCode}.");
            return LeerPagina(await r.Content.ReadAsStringAsync(cancelar), tipo, id);
        }
        catch (HttpRequestException e) { return (null, Fallo.SinConexion, Fallos.Limpiar(e.Message)); }
        catch (TaskCanceledException) when (!cancelar.IsCancellationRequested) { return (null, Fallo.TiempoAgotado, ""); }
    }

    static Fallo DeEstado(int estado) => estado switch
    {
        429 => Fallo.DemasiadasPeticiones,
        404 => Fallo.Eliminado,
        >= 500 => Fallo.TiempoAgotado, // Le falla el servidor: se arregla solo, y no con otra versión de la aplicación.
        _ => Fallo.PaginaCambiada
    };

    /// <summary>Saca los títulos de la página. Del resto de lo que trae no se guarda nada, ni en los detalles de un error.</summary>
    public static (ListaSpotify? Lista, Fallo Fallo, string Detalle) LeerPagina(string html, TipoSpotify tipo, string id)
    {
        (ListaSpotify?, Fallo, string) Cambiada(string que) => (null, Fallo.PaginaCambiada, que);
        if (Datos().Match(html) is not { Success: true } m) return Cambiada("sin __NEXT_DATA__");
        try
        {
            using var doc = JsonDocument.Parse(m.Groups[1].Value);
            var p = doc.RootElement.GetProperty("props").GetProperty("pageProps");
            // Contesta 200 aunque no exista: el código de verdad va dentro. A una lista privada le pasa lo mismo.
            if (p.TryGetProperty("status", out var s) && s.TryGetInt32(out int estado))
                return (null, DeEstado(estado), $"estado {estado}");
            var e = p.GetProperty("state").GetProperty("data").GetProperty("entity");
            string titulo = Texto(e, "title") ?? Texto(e, "name") ?? "";
            var pedidas = new List<CancionPedida>();
            if (tipo == TipoSpotify.Cancion)
                pedidas.Add(new(1, titulo, [.. e.GetProperty("artists").EnumerateArray().Select(a => Texto(a, "name")).OfType<string>()], e.GetProperty("duration").GetDouble() / 1000) { Clave = id });
            else
                foreach (var c in e.GetProperty("trackList").EnumerateArray())
                {
                    string uri = Texto(c, "uri") ?? "";
                    // Los artistas van separados por una coma y un espacio duro; «Tyler, The Creator» lleva uno normal.
                    pedidas.Add(new(pedidas.Count + 1, Texto(c, "title") ?? "", (Texto(c, "subtitle") ?? "").Split(",\u00a0", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                        c.GetProperty("duration").GetDouble() / 1000) { Clave = uri[(uri.LastIndexOf(':') + 1)..], Podcast = uri.Contains(":episode:") });
                }
            if (titulo.Length == 0 || pedidas.Any(c => c.Titulo.Length == 0)) return Cambiada("sin títulos");
            if (pedidas.Count == 0) return (null, Fallo.SinContenido, "");
            return (new(tipo, titulo, pedidas, Limpio(tipo, id))
            {
                Autor = tipo == TipoSpotify.Album ? Texto(e, "subtitle") : null, Caratula = Imagen(e), Ano = LeerAno(e), PuedeHaberMas = tipo != TipoSpotify.Cancion && pedidas.Count >= Tope
            }, Fallo.Ninguno, "");
        }
        catch (Exception x) when (x is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return Cambiada(x.GetType().Name); }
    }

    /// <summary>Lo que hay que decir cuando no se puede leer.</summary>
    public static Mensaje Explicar(Fallo f) => f switch
    {
        Fallo.Eliminado => new(Tr("Spotify no enseña ese enlace: no existe o es privado."),
            Tr("Si la lista es tuya, ábrela en Spotify, pulsa los tres puntos y hazla pública. Después, pulsa «Reintentar»."), Remedio.Reintentar),
        Fallo.NoCompatible => new(Tr("De Spotify solo se leen listas, álbumes y canciones."),
            Tr("Abre una de ellas en Spotify, elige Compartir y copia su enlace."), Remedio.Ninguno),
        _ => Fallos.Explicar(f, Red)
    };

    static string? Texto(JsonElement o, string campo) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } t ? t : null;

    static int? LeerAno(JsonElement e) => e.TryGetProperty("releaseDate", out var f) && Texto(f, "isoString") is { Length: >= 4 } t && int.TryParse(t[..4], out int a) ? a : null;

    /// <summary>La carátula. Solo se acepta si está en un servidor de imágenes de Spotify.</summary>
    static Uri? Imagen(JsonElement e)
    {
        var todas = new List<(int Ancho, string Direccion)>();
        if (e.TryGetProperty("coverArt", out var c) && c.ValueKind == JsonValueKind.Object && c.TryGetProperty("sources", out var s) && s.ValueKind == JsonValueKind.Array)
            foreach (var i in s.EnumerateArray()) if (Texto(i, "url") is { } u) todas.Add((int.MaxValue, u));
        if (e.TryGetProperty("visualIdentity", out var v) && v.ValueKind == JsonValueKind.Object && v.TryGetProperty("image", out var l) && l.ValueKind == JsonValueKind.Array)
            foreach (var i in l.EnumerateArray()) if (Texto(i, "url") is { } u) todas.Add((i.TryGetProperty("maxWidth", out var w) && w.TryGetInt32(out int n) ? n : 0, u));
        return todas.OrderByDescending(i => i.Ancho).Select(i => Uri.TryCreate(i.Direccion, UriKind.Absolute, out var u) ? u : null)
            .FirstOrDefault(u => u is { Scheme: "https" } && (u.Host.EndsWith(".spotifycdn.com") || u.Host.EndsWith(".scdn.co")));
    }

    [GeneratedRegex(@"/(playlist|album|track)/([A-Za-z0-9]{22})/?$")] private static partial Regex Forma();
    [GeneratedRegex(@"<script id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline)] private static partial Regex Datos();
}
