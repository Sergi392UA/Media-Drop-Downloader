using System.Globalization;

namespace Bajatodo.Nucleo;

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

    public IReadOnlyList<string> Analizar(string motor, Uri enlace) =>
        [.. Comunes(motor), .. EsYtDlp(motor) ? new[] { "--flat-playlist", "-J" } : ["-j"], "--", enlace.AbsoluteUri];

    /// <summary>
    /// Las llamadas necesarias para descargar. Casi siempre es una; en un carrusel de Instagram, las fotos y
    /// los vídeos se piden por separado, porque juntos yt-dlp falla al llegar a una foto.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Descargar(Analisis a, Uri enlace, Opciones o, string carpeta)
    {
        string? limite = o.BytesPorSegundo?.ToString(CultureInfo.InvariantCulture);
        if (!EsYtDlp(a.Motor) && a.Video is null)
            return [[.. Comunes(GalleryDl), .. limite is null ? Array.Empty<string>() : ["-r", limite],
                "-D", carpeta, "-f", "{num:>05}_{filename[:40]}.{extension}", "--", enlace.AbsoluteUri]];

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

    static string Hora(TimeSpan t) => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
}
