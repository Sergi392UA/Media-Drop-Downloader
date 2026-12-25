using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>
/// Lee publicaciones de Reddit sin cuenta. yt-dlp y gallery-dl usan una vía que Reddit bloquea sin
/// sesión; esta usa la página que Reddit ofrece para incrustar publicaciones en otras webs. No envía
/// cookies ni se hace pasar por un navegador. Si Reddit la cierra, hay que decir que pide sesión.
/// </summary>
public static partial class LectorReddit
{
    public const string Motor = "reddit-publico";

    static readonly HttpClient Web = CrearWeb();

    static HttpClient CrearWeb()
    {
        var w = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = TimeSpan.FromSeconds(30) };
        w.DefaultRequestHeaders.UserAgent.ParseAdd("descargador-portable/1.0");
        return w;
    }

    /// <summary>Lo que hay en la página: un vídeo, o una o varias imágenes en su tamaño original.</summary>
    public sealed record Pagina(string? Permanente, Uri? Video, IReadOnlyList<Uri> Imagenes);

    /// <summary>Identificador de la publicación, o null si el enlace es otra cosa (perfil, comunidad...).</summary>
    public static string? LeerId(Uri enlace)
    {
        var m = enlace.Host.ToLowerInvariant() is "redd.it" or "www.redd.it"
            ? IdCorto().Match(enlace.AbsolutePath) : IdLargo().Match(enlace.AbsolutePath);
        return m.Success ? m.Groups[1].Value : null;
    }

    static bool EsReddit(Uri u) => u.Scheme == "https" && (u.Host == "reddit.com" || u.Host.EndsWith(".reddit.com"));

    public static Pagina LeerPagina(string html)
    {
        string? permanente = Permanente().Match(html) is { Success: true } p ? WebUtility.HtmlDecode(p.Groups[1].Value) : null;
        Uri? video = Reproductor().Match(html) is { Success: true } v ? new Uri(WebUtility.HtmlDecode(v.Groups[1].Value)) : null;
        // La página muestra copias reducidas (preview.redd.it/titulo-v0-ID.jpg); la original es i.redd.it/ID.jpg.
        var imagenes = video != null ? [] : Imagen().Matches(html).Select(m => $"https://i.redd.it/{m.Groups[1].Value}")
            .Distinct().Select(u => new Uri(u)).ToList();
        return new(permanente, video, imagenes);
    }

    public static async Task<Analisis> Analizar(Uri enlace, CancellationToken cancelar)
    {
        Analisis Mal(Fallo f, string detalle) => new(Motor, f, Fallos.Limpiar(detalle));
        try
        {
            string host = enlace.Host.ToLowerInvariant();
            if (host == "v.redd.it" && enlace.Segments.Length > 1)
                return Bien(new Uri($"https://v.redd.it/{enlace.Segments[1].Trim('/')}/HLSPlaylist.m3u8"), []);
            if (host == "i.redd.it") return Bien(null, [new Uri("https://i.redd.it" + enlace.AbsolutePath)]);

            if (EsReddit(enlace) && enlace.AbsolutePath.Contains("/s/")) // Enlace que copia el móvil.
            {
                using var r = await Web.GetAsync(enlace, HttpCompletionOption.ResponseHeadersRead, cancelar);
                if (r.Headers.Location is { } l && new Uri(enlace, l) is var destino && EsReddit(destino)) enlace = destino;
            }
            if (LeerId(enlace) is not { } id) return Mal(Fallo.RequiereSesion, Tr("Sin sesión solo se pueden leer publicaciones sueltas, no perfiles ni comunidades."));

            Pagina pagina;
            for (int intento = 1; ; intento++)
            {
                // Reddit encuentra la publicación por su identificador, sea cual sea la comunidad que se indique.
                using var res = await Web.GetAsync($"https://embed.reddit.com/r/aww/comments/{id}/", cancelar);
                if (!res.IsSuccessStatusCode)
                    return Mal(res.StatusCode switch
                    {
                        HttpStatusCode.TooManyRequests => Fallo.DemasiadasPeticiones,
                        HttpStatusCode.NotFound => Fallo.Eliminado,
                        HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => Fallo.RequiereSesion,
                        _ => Fallo.Desconocido
                    }, Tr("embed.reddit.com ha contestado {0}.", (int)res.StatusCode));
                pagina = LeerPagina(await res.Content.ReadAsStringAsync(cancelar));
                // La primera vez que se pide una publicación, Reddit a veces manda la página a medias.
                if (pagina.Video != null || pagina.Imagenes.Count > 0 || intento == 3) break;
                await Task.Delay(TimeSpan.FromSeconds(2), cancelar);
            }
            if (pagina.Permanente is null) return Mal(Fallo.Eliminado, Tr("Reddit no muestra la publicación: no existe, está borrada o es privada."));
            if (pagina.Video is null && pagina.Imagenes.Count == 0)
                return Mal(Fallo.SinContenido, Tr("La publicación no tiene vídeo ni imágenes alojados en Reddit."));
            var (titulo, autor) = await LeerFicha(pagina.Permanente, cancelar);
            return Bien(pagina.Video, pagina.Imagenes) with { Titulo = titulo, Autor = autor };
        }
        catch (HttpRequestException e) { return Mal(Fallo.SinConexion, e.Message); }
        catch (TaskCanceledException) when (!cancelar.IsCancellationRequested) { return Mal(Fallo.TiempoAgotado, ""); }

        static Analisis Bien(Uri? video, IReadOnlyList<Uri> imagenes) => new(Motor, Fallo.Ninguno, "")
        {
            Video = video, Imagenes = imagenes, Elementos = video != null ? 1 : imagenes.Count, TieneImagenes = video is null, Miniatura = imagenes.FirstOrDefault()
        };
    }

    /// <summary>Título y autor. Si fallan, la descarga sigue: solo afectan al nombre del archivo.</summary>
    static async Task<(string?, string?)> LeerFicha(string permanente, CancellationToken cancelar)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Web.GetStringAsync(
                "https://www.reddit.com/oembed?url=" + Uri.EscapeDataString(permanente), cancelar));
            string? Campo(string c) => doc.RootElement.TryGetProperty(c, out var v) ? v.GetString() : null;
            return (Campo("title"), Campo("author_name"));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
            || (e is TaskCanceledException && !cancelar.IsCancellationRequested))
        {
            return (permanente.TrimEnd('/').Split('/')[^1].Replace('_', ' '), null);
        }
    }

    /// <summary>Baja las imágenes que falten; si se pausó, no repite las que ya están completas.</summary>
    public static async Task<(Fallo, string)> DescargarImagenes(Analisis a, string carpeta, Action<Avance>? alAvanzar, CancellationToken cancelar)
    {
        try
        {
            for (int i = 0; i < a.Imagenes.Count; i++)
            {
                var u = a.Imagenes[i];
                string archivo = Path.Combine(carpeta, $"{i + 1:00000}{Path.GetExtension(u.AbsolutePath)}");
                if (!File.Exists(archivo))
                {
                    using var r = await Web.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, cancelar);
                    if (!r.IsSuccessStatusCode || r.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true)
                        return (r.StatusCode == HttpStatusCode.TooManyRequests ? Fallo.DemasiadasPeticiones : Fallo.Eliminado,
                            $"{u.Host} ha contestado {(int)r.StatusCode} ({r.Content.Headers.ContentType?.MediaType}).");
                    await using (var f = File.Create(archivo + ".part")) await r.Content.CopyToAsync(f, cancelar);
                    File.Move(archivo + ".part", archivo);
                }
                alAvanzar?.Invoke(new(Etapa.Descargando, (i + 1.0) / a.Imagenes.Count) { Hechos = i + 1 });
            }
            return (Fallo.Ninguno, "");
        }
        catch (HttpRequestException e) { return (Fallo.SinConexion, Fallos.Limpiar(e.Message)); }
        catch (TaskCanceledException) when (!cancelar.IsCancellationRequested) { return (Fallo.TiempoAgotado, ""); }
    }

    [GeneratedRegex(@"/(?:comments|gallery)/([A-Za-z0-9]+)")] private static partial Regex IdLargo();
    [GeneratedRegex(@"^/([A-Za-z0-9]+)/?$")] private static partial Regex IdCorto();
    [GeneratedRegex(@"\bpermalink=""(https://www\.reddit\.com/[^""]+)""")] private static partial Regex Permanente();
    [GeneratedRegex(@"<shreddit-player\b[^>]*?\ssrc=""(https://(?:[a-z]+\.)?v\.redd\.it/[^""]+)""")] private static partial Regex Reproductor();
    [GeneratedRegex(@"https://(?:i|preview)\.redd\.it/(?:[^\s""'<>?/]*-v0-)?([A-Za-z0-9]+\.(?:jpe?g|png|gif|webp))\b")] private static partial Regex Imagen();
}
