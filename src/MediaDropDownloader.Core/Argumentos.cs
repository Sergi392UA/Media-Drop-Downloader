using System.Globalization;

namespace MediaDropDownloader.Core;

/// <summary>
/// Traduce lo que se quiere hacer a las opciones de cada motor. El enlace va siempre el último, detrás
/// de «--», y cada opción es un elemento de la lista: nunca se monta una línea de texto (lección 8).
/// </summary>
public sealed class Argumentos(Ubicaciones sitio)
{
    public const string YtDlp = "yt-dlp", GalleryDl = "gallery-dl";

    /// <summary>
    /// Es yt-dlp pidiéndole también las publicaciones sin vídeo. Las fotos las entrega como miniaturas a
    /// tamaño completo. En Instagram es lo único que da fotos sin sesión.
    /// </summary>
    public const string Fotos = "yt-dlp-fotos";

    static readonly string[] SoloImagen = ["--skip-download", "--write-thumbnail"];

    public static bool EsYtDlp(string motor) => motor is YtDlp or Fotos;

    IEnumerable<string> Comunes(string motor) => EsYtDlp(motor)
        ? ["--ignore-config", "--encoding", "utf-8", "--color", "never", "--no-cache-dir", "--no-playlist",
           "--socket-timeout", "20", "--ffmpeg-location", sitio.Motores, "--js-runtimes", "deno:" + sitio.Motor("deno"),
           .. motor == Fotos ? ["--ignore-no-formats-error"] : Array.Empty<string>()]
        : ["--config-ignore", "--no-input", "--no-colors", "-o", "cache.file=:memory:",
           "--http-timeout", "20", "--retries", "2"];

    /// <param name="desde">Primera publicación que se quiere de una lista. Nunca se pide entera, sino por páginas.</param>
    /// <param name="porArchivos">Contar archivos y no publicaciones: es un álbum.</param>
    public IReadOnlyList<string> Analizar(string motor, Uri enlace, int desde = 1, bool porArchivos = false)
    {
        // En yt-dlp «1:30» llega hasta el 30; en gallery-dl se queda en el 29 y hay que escribir «1-30».
        int hasta = desde + LectorListas.Pagina - 1;
        string tramo = $"{desde}-{hasta}";
        return [.. Comunes(motor), .. EsYtDlp(motor)
            // YouTube no da la fecha en las listas, pero sí «hace 3 semanas»: yt-dlp la calcula a partir de eso.
            ? new[] { "--flat-playlist", "-I", $"{desde}:{hasta}", "--extractor-args", "youtubetab:approximate_date", "-J" }
            : porArchivos ? ["--range", tramo, "-j"]
            : desde > 1 ? ["--post-range", tramo, "-j"] : ["--post-range", tramo, "--range", $"1-{LectorListas.TopeArchivos}", "-j"],
            "--", enlace.AbsoluteUri];
    }

    /// <summary>
    /// Graba un directo. «Desde ahora» se guarda en MPEG-TS, que se puede leer aunque se corte de golpe;
    /// «desde el principio» va en dos pistas por trozos. Al parar, DescargaActiva lo convierte en un MP4 normal.
    /// </summary>
    public IReadOnlyList<string> Grabar(Uri enlace, Opciones o, string carpeta)
    {
        string orden = (o.Alto is { } h ? "res:" + h : "res") + ",fps,vcodec:h264,acodec:aac";
        return [.. Comunes(YtDlp), "--newline", "--progress-delta", "5", "-S", orden, "-P", carpeta, "-o", "0.%(ext)s",
            .. o.DesdeElPrincipio ? new[] { "--live-from-start", "-f", "bv*+ba/b", "--merge-output-format", "mp4" }
                : ["-f", "b/bv*+ba", "--hls-use-mpegts", "--no-part", "--downloader-args", "ffmpeg:-nostats -loglevel error"],
            "--", enlace.AbsoluteUri];
    }

    /// <summary>
    /// Las llamadas necesarias para descargar. Casi siempre es una; en un carrusel de Instagram, las fotos y
    /// los vídeos se piden por separado, porque juntos yt-dlp falla al llegar a una foto.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Descargar(Analisis a, Uri enlace, Opciones o, string carpeta)
    {
        string? limite = o.BytesPorSegundo?.ToString(CultureInfo.InvariantCulture);
        if (!EsYtDlp(a.Motor) && a.Video is null)
            return [[.. Comunes(GalleryDl), .. a.Solo is null ? Array.Empty<string>() : [a.PorArchivos ? "--range" : "--post-range", a.Solo], .. limite is null ? Array.Empty<string>() : ["-r", limite],
                "-D", carpeta, "-f", a.Solo is null ? "{num:>05}_{filename[:40]}.{extension}" : "{filename[:60]}_{num:>05}.{extension}", "--", enlace.AbsoluteUri]];

        IReadOnlyList<string> Con(params IEnumerable<string>[] partes) =>
            [.. Comunes(a.Video is null ? a.Motor : YtDlp), .. limite is null ? Array.Empty<string>() : ["-r", limite],
             "--newline", "--progress", "--progress-delta", "0.2",
             "--progress-template", "download:" + LectorAvance.Plantilla, "--progress-template", "postprocess:@C",
             "-P", carpeta, "-o", "%(playlist_index|0)05d.%(ext)s", .. partes.SelectMany(p => p),
             "--", (a.Video ?? enlace).AbsoluteUri];

        if (o.Tipo == TipoDescarga.Imagen || a.SoloFotos is [0]) return [Con(SoloImagen)];
        if (a.SoloFotos.Count == 0) return [Con(Medio(o))];
        var fotos = Con(SoloImagen, ["-I", string.Join(',', a.SoloFotos)]);
        var videos = Enumerable.Range(1, a.Elementos).Except(a.SoloFotos).ToArray();
        return videos.Length == 0 ? [fotos] : [fotos, Con(Medio(o), ["-I", string.Join(',', videos)])];
    }

    static IEnumerable<string> Medio(Opciones o)
    {
        var r = new List<string> { "--embed-metadata" };
        bool portada = false;
        if (o.Tipo == TipoDescarga.Audio)
        {
            string f = o.Audio.ToString().ToLowerInvariant();
            r.AddRange(["-f", o.Audio == FormatoAudio.M4a ? "ba[ext=m4a]/ba/b" : "ba/b", "-x", "--audio-format", f]);
            if (o.Cancion is { } c) r.AddRange(Etiquetas(c));
            if (o.Audio == FormatoAudio.Mp3) r.AddRange(["--audio-quality", o.Kbps is { } k ? k + "K" : "0"]);
            portada = o.Audio is FormatoAudio.Mp3 or FormatoAudio.M4a;
        }
        else
        {
            // Un MOV se baja como MKV y lo crea después DescargaActiva: yt-dlp no sabe meterle VP9, AV1 ni subtítulos.
            string f = o.Video == FormatoVideo.Mov ? "mkv" : o.Video.ToString().ToLowerInvariant(), res = o.Alto is { } h ? "res:" + h : "res";
            r.AddRange(o.Video switch
            {
                // Se respeta primero la resolución y, a igualdad, se prefieren H.264 y AAC.
                FormatoVideo.Mp4 or FormatoVideo.Mov => ["-f", "bv*+ba/b", "-S", res + ",fps,vcodec:h264,acodec:aac"],
                FormatoVideo.Mkv => ["-f", "bv*+ba/b", "-S", res],
                _ => new[] { "-f", "bv*[ext=webm]+ba[ext=webm]/b[ext=webm]", "-S", res }
            });
            r.AddRange(["--merge-output-format", f, "--remux-video", f]);
            if (o.Subtitulo is { } s)
            {
                r.AddRange([s.Automatico ? "--write-auto-subs" : "--write-subs", "--sub-langs", s.Idioma]);
                r.AddRange(o.SubtituloDentro ? ["--embed-subs"] : new[] { "--convert-subs", "srt" });
            }
        }
        if (portada) r.Add("--embed-thumbnail");
        if (o.GuardarMiniatura) r.Add("--write-thumbnail");
        if (portada || o.GuardarMiniatura) r.AddRange(["--convert-thumbnails", "jpg"]);
        if (o.Fragmento is { } g) r.AddRange(["--download-sections", $"*{Hora(g.Inicio)}-{Hora(g.Fin)}", "--force-keyframes-at-cuts"]);
        return r;
    }

    /// <summary>
    /// Escribe dentro del archivo el título y el artista de la lista, y no los del vídeo. Lo que empieza por «meta_» manda sobre
    /// lo que ponga --embed-metadata. El texto va entre dos «=» para que yt-dlp no confunda un título como «Numb» con un dato suyo.
    /// </summary>
    static IEnumerable<string> Etiquetas(Cancion c)
    {
        foreach (var (que, valor) in new[] { ("title", c.Titulo), ("artist", c.Artista), ("album", c.Album), ("album_artist", c.AutorAlbum), ("track", c.Pista?.ToString(CultureInfo.InvariantCulture)) })
            if (valor is { Length: > 0 }) { yield return "--parse-metadata"; yield return $"={valor.ReplaceLineEndings(" ").Replace("%", "%%").Replace(":", "\\:")}=:(?s)^=(?P<meta_{que}>.*)=$"; }
        // La fecha que pone yt-dlp es la de subida a YouTube: se vacía, porque es mejor ningún año que uno falso. La del disco la da
        // yt-dlp a veces, y YouTube Music la escribe casi siempre en la descripción. Manda la última que se encuentre.
        foreach (string fecha in new[] { ":(?P<meta_date>)", "%(release_year)s:(?P<meta_date>[0-9]{4})", "%(release_date)s:(?P<meta_date>[0-9]{4})", @"%(description)s:Released on:\s*(?P<meta_date>[0-9]{4})" })
        { yield return "--parse-metadata"; yield return fecha; }
    }

    /// <summary>
    /// La copia pequeña para elegir un fragmento viéndolo. La lee FFmpeg, así que vale cualquier formato: se pide el que menos ocupa,
    /// y antes el que lleve ya juntos la imagen y el sonido, que es una petición en vez de dos.
    /// </summary>
    /// <param name="alto">Cuántos puntos de alto como mucho; si no lo hay, el siguiente. Null si solo hay sonido.</param>
    public IReadOnlyList<string> VistaPrevia(Analisis a, Uri enlace, int? alto, long? bytesPorSegundo, string carpeta) =>
        [.. Comunes(YtDlp), .. bytesPorSegundo is { } l ? ["-r", l.ToString(CultureInfo.InvariantCulture)] : Array.Empty<string>(),
         "--newline", "--progress", "--progress-delta", "0.2", "--progress-template", "download:" + LectorAvance.Plantilla,
         .. alto is { } h ? new[] { "-f", $"b[height<={h}][height>={h * 2 / 3}]/bv*+ba/b", "-S", $"res:{h},+size,+br", "--merge-output-format", "mkv" } : ["-f", "ba/b", "-S", "+size,+br"],
         "-P", carpeta, "-o", "0.%(ext)s", "--", (a.Video ?? enlace).AbsoluteUri];

    // ---------- Buscar una canción ----------

    /// <summary>Lo que hace falta para comparar, en una línea por resultado. Sin direcciones de descarga, que llevan firma.</summary>
    const string Ficha = "%(.{id,title,channel,duration,artists,album,release_year})j";

    /// <summary>El apartado «Canciones» de YouTube Music. Sin abrirlas solo da el título y el identificador.</summary>
    /// <param name="idioma">En qué idioma se quieren los títulos: sin decirlo, los japoneses llegan escritos en letra latina.</param>
    public IReadOnlyList<string> BuscarEnCatalogo(string que, string? idioma = null) =>
        [.. Comunes(YtDlp), "--flat-playlist", .. idioma is null ? Array.Empty<string>() : ["--extractor-args", "youtube:lang=" + idioma], "-I", "1:4", "--print", Ficha, "--", $"https://music.youtube.com/search?q={Uri.EscapeDataString(que)}#songs"];

    /// <summary>Los primeros vídeos de YouTube, con su duración y su canal.</summary>
    public IReadOnlyList<string> BuscarEnYouTube(string que) => [.. Comunes(YtDlp), "--flat-playlist", "--print", Ficha, "--", "ytsearch6:" + que];

    /// <summary>Artista, álbum, año y duración de unas canciones. No se prepara la descarga, que es lo que más tarda.</summary>
    public IReadOnlyList<string> Detalles(IEnumerable<Uri> canciones, string? idioma = null) =>
        [.. Comunes(YtDlp), "--skip-download", "--ignore-no-formats-error", "--extractor-args", "youtube:player_skip=js" + (idioma is null ? "" : ";lang=" + idioma), "--print", Ficha, "--", .. canciones.Select(u => u.AbsoluteUri)];

    static string Hora(TimeSpan t) => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
}
