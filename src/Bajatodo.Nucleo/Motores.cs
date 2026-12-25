using System.Globalization;
using System.Text.Json;

namespace Bajatodo.Nucleo;

public sealed record Calidad(int Alto, long? Bytes);

/// <summary>Lo que un motor cuenta de un enlace, o el motivo por el que no ha podido.</summary>
public sealed record Analisis(string Motor, Fallo Fallo, string Detalle)
{
    public string? Titulo { get; init; }
    public string? Autor { get; init; }
    public double? Segundos { get; init; }
    public bool Directo { get; init; }
    public int Elementos { get; init; }
    /// <summary>Posición de los elementos que solo son una foto (0 si la publicación tiene uno solo).</summary>
    public IReadOnlyList<int> SoloFotos { get; init; } = [];
    public IReadOnlyList<Calidad> Calidades { get; init; } = [];
    /// <summary>Direcciones directas que ha encontrado LectorReddit. Llevan firma: no se registran.</summary>
    public Uri? Video { get; init; }
    public IReadOnlyList<Uri> Imagenes { get; init; } = [];
}

public sealed record Descarga(string Motor, Fallo Fallo, string Detalle, IReadOnlyList<string> Archivos);

public sealed class Motores(Ubicaciones sitio)
{
    static readonly TimeSpan LimiteAnalisis = TimeSpan.FromMinutes(2);
    readonly Ejecutor ejecutor = new(sitio.Temporal);

    // ---------- Argumentos ----------

    /// <summary>
    /// «yt-dlp-fotos» es yt-dlp pidiéndole también las publicaciones sin vídeo. Las fotos las entrega
    /// como miniaturas a tamaño completo. En Instagram es lo único que da fotos sin sesión.
    /// </summary>
    const string Fotos = "yt-dlp-fotos";

    static bool EsYtDlp(string motor) => motor is "yt-dlp" or Fotos;
    string Programa(string motor) => sitio.Motor(motor == Fotos ? "yt-dlp" : motor);

    /// <summary>Opciones comunes a todas las llamadas. Nunca se usa una sesión en la fase 0.</summary>
    public IReadOnlyList<string> Comunes(string motor) => EsYtDlp(motor)
        ? ["--ignore-config", "--encoding", "utf-8", "--color", "never", "--no-cache-dir", "--no-playlist",
           "--socket-timeout", "20", "--ffmpeg-location", sitio.Motores, "--js-runtimes", "deno:" + sitio.Motor("deno"),
           .. motor == Fotos ? ["--ignore-no-formats-error"] : Array.Empty<string>()]
        : ["--config-ignore", "--no-input", "--no-colors", "-o", "cache.file=:memory:",
           "--http-timeout", "20", "--retries", "2"];

    public IReadOnlyList<string> ParaAnalizar(string motor, Uri enlace) =>
        [.. Comunes(motor), EsYtDlp(motor) ? "-J" : "-j", "--", enlace.AbsoluteUri];

    /// <summary>
    /// Fotos y vídeos de un carrusel se piden por separado: si se piden juntos, yt-dlp falla al llegar
    /// a una foto. Una posición 0 significa que la publicación no es un carrusel.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Pasos(Analisis a, Uri enlace, string carpeta)
    {
        var normal = ParaDescargar(a.Motor, enlace, carpeta);
        if (a.SoloFotos.Count == 0) return [normal];
        IReadOnlyList<string> Con(IEnumerable<string> extra) => [.. normal.SkipLast(2), .. extra, .. normal.TakeLast(2)];
        string[] foto = ["--skip-download", "--write-thumbnail"];
        if (a.SoloFotos[0] == 0) return [Con(foto)];
        var videos = Enumerable.Range(1, a.Elementos).Except(a.SoloFotos).ToArray();
        var fotos = Con([.. foto, "-I", string.Join(',', a.SoloFotos)]);
        return videos.Length == 0 ? [fotos] : [fotos, Con(["-I", string.Join(',', videos)])];
    }

    public IReadOnlyList<string> ParaDescargar(string motor, Uri enlace, string carpeta) => EsYtDlp(motor)
        ? [.. Comunes(motor), "--newline", "--progress", "--progress-delta", "0.2",
           "--progress-template", "download:@P|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s",
           "--progress-template", "postprocess:@C",
           "-f", "bv*+ba/b", "-S", "res:1080,fps,vcodec:h264,acodec:aac",
           "--merge-output-format", "mp4", "--remux-video", "mp4",
           "-P", carpeta, "-o", "%(playlist_index|0)05d.%(ext)s", "--", enlace.AbsoluteUri]
        : [.. Comunes(motor), "-D", carpeta, "-f", "{num:>05}_{filename[:40]}.{extension}", "--", enlace.AbsoluteUri];

    // ---------- Analizar ----------

    public async Task<Analisis> Analizar(string motor, Uri enlace, CancellationToken cancelar = default)
    {
        if (motor == LectorReddit.Motor)
        {
            var publico = await LectorReddit.Analizar(enlace, cancelar);
            if (publico.Video is null) return publico;
            // El vídeo lo examina y lo baja yt-dlp; de Reddit salen el título y el autor.
            var v = await Analizar("yt-dlp", publico.Video, cancelar);
            return v with { Motor = motor, Video = publico.Video, Titulo = publico.Titulo, Autor = publico.Autor };
        }
        var s = await ejecutor.Lanzar(Programa(motor), ParaAnalizar(motor, enlace), limite: LimiteAnalisis, cancelar: cancelar);
        if (s.Agotado) return new(motor, Fallo.TiempoAgotado, Fallos.Limpiar(s.Errores));
        try
        {
            var a = EsYtDlp(motor) ? LeerYtDlp(s, motor) : LeerGalleryDl(s);
            if (a != null) return a;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
        return Fallido(motor, s.Errores);
    }

    static Analisis Fallido(string motor, string errores) =>
        new(motor, Fallos.Clasificar(errores), Fallos.Limpiar(errores.Trim()));

    public static Analisis? LeerYtDlp(Salida s, string motor = "yt-dlp")
    {
        if (s.Codigo != 0 || s.Texto.Trim() is "" or "null") return null;
        using var doc = JsonDocument.Parse(s.Texto);
        var r = doc.RootElement;
        var piezas = r.TryGetProperty("entries", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToArray() : [r];
        if (motor == Fotos) piezas = [.. piezas.Where(x => HayLista(x, "formats") || HayLista(x, "thumbnails"))];
        if (piezas.Length == 0) return null;
        var v = piezas[0];
        return new(motor, Fallo.Ninguno, Fallos.Limpiar(s.Errores.Trim()))
        {
            Titulo = Texto(r, "title") ?? Texto(v, "title"),
            Autor = Texto(v, "uploader") ?? Texto(v, "channel") ?? Texto(v, "uploader_id"),
            Segundos = Numero(v, "duration"),
            Directo = v.TryGetProperty("is_live", out var l) && l.ValueKind == JsonValueKind.True,
            Elementos = piezas.Length,
            SoloFotos = motor != Fotos ? [] : [.. piezas.Select((x, i) => (x, i)).Where(p => !HayLista(p.x, "formats"))
                .Select(p => r.TryGetProperty("entries", out _) ? (int)(Numero(p.x, "playlist_index") ?? p.i + 1) : 0)],
            Calidades = piezas.Select(LeerCalidades).FirstOrDefault(c => c.Count > 0) ?? []
        };
    }

    /// <summary>Una calidad por cada altura que existe, con el tamaño de la mayor y su pista de audio.</summary>
    static List<Calidad> LeerCalidades(JsonElement v)
    {
        if (!v.TryGetProperty("formats", out var fs) || fs.ValueKind != JsonValueKind.Array) return [];
        var todos = fs.EnumerateArray().ToArray();
        static bool Tiene(JsonElement f, string pista) => Texto(f, pista) is { } c && c != "none";
        double audio = todos.Where(f => Tiene(f, "acodec") && !Tiene(f, "vcodec")).Select(Bytes).Max() ?? 0;
        return [.. todos.Where(f => Texto(f, "vcodec") != "none" && Numero(f, "height") is > 0)
            // En un vídeo vertical la calidad es el lado corto: 1080 × 1920 es 1080p.
            .GroupBy(f => (int)Math.Min(Numero(f, "height")!.Value, Numero(f, "width") ?? double.MaxValue))
            .Select(g => new Calidad(g.Key,
                g.Select(f => Bytes(f) is { } b ? (long?)(b + (Tiene(f, "acodec") ? 0 : audio)) : null).Max()))
            .OrderByDescending(c => c.Alto)];
    }

    static bool HayLista(JsonElement o, string campo) =>
        o.TryGetProperty(campo, out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0;

    static double? Bytes(JsonElement f) => Numero(f, "filesize") ?? Numero(f, "filesize_approx");

    /// <summary>
    /// gallery-dl escribe una lista de mensajes: [2, datos] para el conjunto, [3, dirección, datos] por
    /// archivo, [6, dirección, datos] por enlace que lleva a otro y [-1, error] si algo falla.
    /// </summary>
    public static Analisis? LeerGalleryDl(Salida s)
    {
        if (s.Texto.Trim().Length == 0) return null;
        using var doc = JsonDocument.Parse(s.Texto);
        var mensajes = doc.RootElement.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.Array).ToArray();
        var error = mensajes.FirstOrDefault(m => m[0].GetInt32() == -1);
        var archivos = mensajes.Where(m => m[0].GetInt32() is 3 or 6).ToArray();
        if (archivos.Length == 0)
            return Fallido("gallery-dl", s.Errores + (error.ValueKind == JsonValueKind.Array ? $"\n[error] {Texto(error[1], "error")}: {Texto(error[1], "message")}" : ""));
        var d = archivos[0][2];
        return new("gallery-dl", Fallo.Ninguno, Fallos.Limpiar(s.Errores.Trim()))
        {
            Titulo = Texto(d, "title") ?? Texto(d, "description") ?? Texto(d, "content") ?? Texto(d, "desc") ?? Texto(d, "caption"),
            Autor = Nombre(d, "author") ?? Nombre(d, "user") ?? Texto(d, "username") ?? Texto(d, "fullname"),
            Elementos = archivos.Length
        };
    }

    static string? Nombre(JsonElement d, string campo) => Texto(d, campo) ??
        (d.TryGetProperty(campo, out var o) && o.ValueKind == JsonValueKind.Object
            ? Texto(o, "nick") ?? Texto(o, "nickname") ?? Texto(o, "name") ?? Texto(o, "uniqueId") : null);

    static string? Texto(JsonElement o, string campo) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    static double? Numero(JsonElement o, string campo) =>
        o.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    // ---------- Descargar ----------

    public async Task<Descarga> Descargar(Analisis a, Uri enlace, string destino,
        Action<string>? alAvanzar = null, CancellationToken cancelar = default)
    {
        // La carpeta temporal va dentro del destino, para que mover sea instantáneo (lección 3).
        Directory.CreateDirectory(destino);
        CarpetaTemporal.LimpiarRestos(destino);
        using var tmp = new CarpetaTemporal(destino);
        if (a.Imagenes.Count > 0)
        {
            var d = await LectorReddit.DescargarImagenes(a, tmp.Ruta, alAvanzar, cancelar);
            return d.Fallo == Fallo.Ninguno ? d with { Archivos = Guardar(a, d.Archivos, destino) } : d;
        }
        int hechos = 0;
        Salida s = null!;
        var pasos = a.Video is { } video ? [ParaDescargar("yt-dlp", video, tmp.Ruta)] : Pasos(a, enlace, tmp.Ruta);
        foreach (var paso in pasos)
        {
            s = await ejecutor.Lanzar(Programa(a.Video is null ? a.Motor : "yt-dlp"), paso, alLeer: l =>
            {
                if (a.Motor == "gallery-dl") { if (l.Trim().Length > 0) alAvanzar?.Invoke($"{++hechos} de {a.Elementos}"); }
                else if (Porcentaje(l) is { } p) alAvanzar?.Invoke(p);
            }, cancelar: cancelar);
            if (s.Codigo != 0) break;
        }

        var bajados = tmp.Archivos();
        if (s.Codigo != 0 || bajados.Count == 0) return new(a.Motor, Fallido(a.Motor, s.Errores).Fallo, Fallos.Limpiar(s.Errores.Trim()), []);
        return new(a.Motor, Fallo.Ninguno, Fallos.Limpiar(s.Errores.Trim()), Guardar(a, bajados, destino));
    }

    static List<string> Guardar(Analisis a, IReadOnlyList<string> bajados, string destino)
    {
        string nombre = Nombres.Seguro(a.Autor is null ? a.Titulo : $"{Nombres.Seguro(a.Autor, 40)} - {a.Titulo ?? "Sin título"}");
        return [.. bajados.Select((f, i) => Nombres.MoverSinPisar(f, destino, bajados.Count == 1 ? nombre : $"{nombre} {i + 1:00}"))];
    }

    public static string? Porcentaje(string linea)
    {
        if (linea.StartsWith("@C")) return "Convirtiendo";
        var p = linea.Split('|');
        return p.Length == 3 && p[0] == "@P"
            && double.TryParse(p[1], CultureInfo.InvariantCulture, out var hecho)
            && double.TryParse(p[2], CultureInfo.InvariantCulture, out var total) && total > 0
            ? $"{Math.Min(100, (int)(100 * hecho / total))} %" : null;
    }

    // ---------- Comprobar ----------

    /// <summary>Decodifica el archivo entero con FFmpeg. Devuelve qué contiene y si se reproduce sin errores.</summary>
    public async Task<(bool Bien, string Contenido)> Comprobar(string archivo)
    {
        var s = await ejecutor.Lanzar(sitio.Motor("ffprobe"),
            ["-v", "error", "-show_entries", "stream=codec_type,codec_name,width,height", "-of", "json", "-i", archivo]);
        if (s.Codigo != 0) return (false, "ilegible");
        using var doc = JsonDocument.Parse(s.Texto);
        string contenido = string.Join(" + ", doc.RootElement.GetProperty("streams").EnumerateArray().Select(p =>
            Texto(p, "codec_name") + (Numero(p, "width") is { } w ? $" {w}×{Numero(p, "height")}" : "")));
        var d = await ejecutor.Lanzar(sitio.Motor("ffmpeg"),
            ["-nostdin", "-v", "error", "-xerror", "-i", archivo, "-f", "null", "-"], limite: TimeSpan.FromMinutes(10));
        return (d.Codigo == 0 && contenido.Length > 0, contenido);
    }
}
