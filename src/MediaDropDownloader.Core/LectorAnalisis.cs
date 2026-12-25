using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>Convierte la respuesta de cada motor en un <see cref="Analisis"/>.</summary>
public static class LectorAnalisis
{
    static readonly HashSet<string> Imagenes = new(["jpg", "jpeg", "png", "webp", "gif", "heic", "avif"], StringComparer.OrdinalIgnoreCase);

    public static Analisis Leer(string motor, Salida s, int desde = 1)
    {
        if (s.Agotado) return new(motor, Fallo.TiempoAgotado, Fallos.Limpiar(s.Errores.Trim()));
        try { return (Argumentos.EsYtDlp(motor) ? YtDlp(motor, s, desde) : GalleryDl(motor, s, desde)) ?? Fallido(motor, s.Errores); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IndexOutOfRangeException) { return Fallido(motor, s.Errores); }
    }

    static Analisis Fallido(string motor, string errores) => new(motor, Fallos.Clasificar(errores), Fallos.Limpiar(errores.Trim()));

    static Analisis? YtDlp(string motor, Salida s, int desde)
    {
        if (s.Codigo != 0 || s.Texto.Trim() is "" or "null") return null;
        using var doc = JsonDocument.Parse(s.Texto);
        var r = doc.RootElement;
        bool conjunto = r.TryGetProperty("entries", out var e) && e.ValueKind == JsonValueKind.Array;
        var piezas = conjunto ? e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).ToArray() : [r];
        // Un carrusel trae sus elementos completos; una lista o un canal, solo los enlaces.
        bool lista = piezas.Any(x => Texto(x, "_type") is "url" or "url_transparent" or "playlist");
        if (motor == Argumentos.Fotos && !lista) piezas = [.. piezas.Where(x => HayLista(x, "formats") || HayLista(x, "thumbnails"))];
        if (piezas.Length == 0) return null;
        var v = piezas[0];
        var formatos = piezas.Select(Formatos).ToArray();
        var a = new Analisis(motor, Fallo.Ninguno, Fallos.Limpiar(s.Errores.Trim()))
        {
            Titulo = Texto(r, "title") ?? Texto(v, "title"),
            Autor = SinTopic(Texto(v, "uploader") ?? Texto(v, "channel") ?? Texto(v, "uploader_id") ?? Texto(r, "uploader")),
            Clave = Texto(r, "extractor_key") is { } x and not "Generic" && Texto(r, "id") is { } id ? x + ":" + id : null,
            Album = conjunto ? null : Texto(v, "album"), Pista = conjunto ? null : (int?)Numero(v, "track_number"),
            Publicado = DateOnly.TryParseExact(Texto(v, "upload_date"), "yyyyMMdd", out var dia) ? dia : null,
            Segundos = conjunto && piezas.Length > 1 ? null : Numero(v, "duration"),
            Directo = v.TryGetProperty("is_live", out var l) && l.ValueKind == JsonValueKind.True,
            Elementos = piezas.Length,
            TieneVideo = formatos.Any(fs => fs.Any(f => Texto(f, "vcodec") != "none")),
            TieneAudio = formatos.Any(fs => fs.Any(f => Texto(f, "acodec") != "none")),
            TieneImagenes = piezas.Any(x => HayLista(x, "thumbnails")),
            SoloFotos = motor != Argumentos.Fotos ? [] : [.. piezas.Select((x, i) => (x, i)).Where(p => !HayLista(p.x, "formats"))
                .Select(p => conjunto ? (int)(Numero(p.x, "playlist_index") ?? p.i + 1) : 0)],
            BytesAudio = (long?)MejorAudio(v),
            HayWebm = Formatos(v).Any(f => Tiene(f, "vcodec") && Texto(f, "ext") == "webm"),
            Miniatura = Direccion(ParaEnsenar(v)) ?? Direccion(Texto(v, "thumbnail")) ?? Direccion(ParaEnsenar(r)) ?? Direccion(Miniaturas(v).Select(m => Texto(m, "url")).LastOrDefault()),
            TamanoImagen = Miniaturas(v).Select(Medidas).Where(m => m != null).OrderByDescending(m => m!.Value.Item1).FirstOrDefault(),
            Calidades = piezas.Select(LeerCalidades).FirstOrDefault(c => c.Count > 0) ?? [],
            Subtitulos = [.. LeerSubtitulos(v, "subtitles", false), .. LeerSubtitulos(v, "automatic_captions", true)]
        };
        return lista ? LectorListas.YtDlp(a, r, desde) : a;
    }

    /// <summary>YouTube crea para cada músico un canal «Nombre - Topic».</summary>
    internal static string? SinTopic(string? canal) => canal?.EndsWith(" - Topic") == true ? canal[..^8] : canal;

    static JsonElement[] Formatos(JsonElement v) => HayLista(v, "formats") ? [.. v.GetProperty("formats").EnumerateArray()] : [];

    static bool Tiene(JsonElement f, string pista) => Texto(f, pista) is { } c && c != "none";

    static double? Peso(JsonElement v, JsonElement f) =>
        Numero(f, "filesize") ?? Numero(f, "filesize_approx") ?? Numero(f, "tbr") * Numero(v, "duration") * 125;

    static double? MejorAudio(JsonElement v) => Formatos(v).Where(f => Tiene(f, "acodec") && Texto(f, "vcodec") == "none")
        .OrderByDescending(f => Texto(f, "acodec")!.StartsWith("mp4a")).ThenByDescending(f => Numero(f, "abr") ?? 0)
        .Select(f => Peso(v, f)).FirstOrDefault();

    static JsonElement[] Miniaturas(JsonElement v) => HayLista(v, "thumbnails") ? [.. v.GetProperty("thumbnails").EnumerateArray()] : [];

    static (int, int)? Medidas(JsonElement o) =>
        Numero(o, "width") is > 0 and { } w && Numero(o, "height") is > 0 and { } h ? ((int)w, (int)h) : null;

    /// <summary>La más pequeña que se vea bien en la ficha: no hace falta bajar la de tamaño completo.</summary>
    static string? ParaEnsenar(JsonElement v) => Miniaturas(v).Where(m => Numero(m, "width") >= 480)
        .OrderBy(m => Texto(m, "url")?.Contains(".webp") == true).ThenBy(m => Numero(m, "width")).Select(m => Texto(m, "url")).FirstOrDefault();

    /// <summary>Para la cuadrícula basta con una imagen de unos 300 píxeles.</summary>
    internal static Uri? ParaLista(JsonElement v) => Direccion(Miniaturas(v).Where(m => Numero(m, "width") >= 240).OrderBy(m => Numero(m, "width")).Select(m => Texto(m, "url")).FirstOrDefault()
        ?? Texto(v, "thumbnail") ?? Miniaturas(v).Select(m => Texto(m, "url")).LastOrDefault());

    internal static Uri? Direccion(string? t) =>
        Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u : null;

    /// <summary>El mismo orden que sigue yt-dlp con «vcodec:h264»: H.264 y, si no hay, el menos exigente.</summary>
    static int OrdenCodec(JsonElement f)
    {
        string c = Texto(f, "vcodec") ?? "";
        int i = Array.FindIndex(["avc", "h264", "hev", "hvc", "vp9", "vp09", "av01"], c.StartsWith);
        return i < 0 ? 99 : i;
    }

    /// <summary>Una por cada altura que existe, con el tamaño de la versión que se elegiría en MP4.</summary>
    static List<Calidad> LeerCalidades(JsonElement v)
    {
        var todos = Formatos(v);
        double? Bytes(JsonElement f) => Peso(v, f);
        double audio = MejorAudio(v) ?? 0;
        return [.. todos.Where(f => Texto(f, "vcodec") != "none" && Numero(f, "height") is > 0)
            // En un vídeo vertical la calidad es el lado corto: 1080 × 1920 es 1080p.
            .GroupBy(f => (int)Math.Min(Numero(f, "height")!.Value, Numero(f, "width") ?? double.MaxValue))
            .Select(g => (Alto: g.Key, F: g.OrderByDescending(f => Numero(f, "fps") ?? 0)
                .ThenBy(OrdenCodec).ThenBy(f => Texto(f, "protocol")?.StartsWith("m3u8") == true)
                .ThenByDescending(f => Bytes(f) ?? 0).First()))
            .Select(x => new Calidad(x.Alto, (int?)Numero(x.F, "fps"), Texto(x.F, "vcodec"),
                (long?)(Bytes(x.F) + (Texto(x.F, "acodec") == "none" ? audio : 0))))
            .OrderByDescending(c => c.Alto)];
    }

    static IEnumerable<Subtitulo> LeerSubtitulos(JsonElement v, string campo, bool automatico) =>
        !v.TryGetProperty(campo, out var o) || o.ValueKind != JsonValueKind.Object ? [] :
        [.. o.EnumerateObject().Where(p => p.Name != "live_chat" && p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0)
            .Select(p => new Subtitulo(p.Name, Texto(p.Value[0], "name") ?? p.Name, automatico))];

    /// <summary>
    /// gallery-dl escribe una lista de mensajes: [2, datos] para el conjunto, [3, dirección, datos] por
    /// archivo, [6, dirección, datos] por enlace que lleva a otro y [-1, error] si algo falla.
    /// </summary>
    static Analisis? GalleryDl(string motor, Salida s, int desde)
    {
        if (s.Texto.Trim().Length == 0) return null;
        using var doc = JsonDocument.Parse(s.Texto);
        var mensajes = doc.RootElement.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.Array).ToArray();
        var archivos = mensajes.Where(m => m[0].GetInt32() == 3).ToArray();
        var enlaces = mensajes.Where(m => m[0].GetInt32() == 6).ToArray();
        if (archivos.Length + enlaces.Length == 0)
        {
            var error = mensajes.FirstOrDefault(m => m[0].GetInt32() == -1);
            return Fallido(motor, s.Errores + (error.ValueKind == JsonValueKind.Array
                ? $"\n[error] {Texto(error[1], "error")}: {Texto(error[1], "message")}" : ""));
        }
        var d = (archivos.Length > 0 ? archivos : enlaces)[0][2];
        bool EsSonido(JsonElement m) => Texto(m[2], "extension") is "mp3" or "m4a";
        var a = new Analisis(motor, Fallo.Ninguno, Fallos.Limpiar(s.Errores.Trim()))
        {
            Titulo = LectorListas.Titular(d),
            Autor = Nombre(d, "author") ?? Nombre(d, "user") ?? Texto(d, "username") ?? Texto(d, "fullname"),
            Elementos = archivos.Length,
            TieneImagenes = archivos.Any(EsImagen),
            Miniatura = archivos.Where(EsImagen).Select(m => Direccion(m[1].GetString())).FirstOrDefault(),
            TamanoImagen = archivos.Where(EsImagen).Select(m => Medidas(m[2])).FirstOrDefault(),
            TieneVideo = archivos.Any(m => !EsImagen(m) && !EsSonido(m))
        };
        return LectorListas.GalleryDl(a, mensajes, desde) ?? a;
    }

    internal static bool EsImagen(JsonElement archivo) => Imagenes.Contains(Texto(archivo[2], "extension") ?? "");

    internal static string? Nombre(JsonElement d, string campo) => Texto(d, campo) ??
        (d.TryGetProperty(campo, out var o) && o.ValueKind == JsonValueKind.Object
            ? Texto(o, "nick") ?? Texto(o, "nickname") ?? Texto(o, "displayName") ?? Texto(o, "name") ?? Texto(o, "uniqueId") ?? Texto(o, "handle") : null);

    static bool HayLista(JsonElement o, string campo) =>
        o.TryGetProperty(campo, out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0;

    public static string? Texto(JsonElement o, string campo) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    public static double? Numero(JsonElement o, string campo) =>
        o.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
