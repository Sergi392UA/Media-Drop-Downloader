using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>Lo que lleva escrito dentro un archivo de música. Lo que no tiene, vacío.</summary>
public sealed record Etiquetas
{
    public string Titulo { get; init; } = "";
    public string Artista { get; init; } = "";
    public string Album { get; init; } = "";
    /// <summary>Tal como está: a veces es la fecha entera.</summary>
    public string Fecha { get; init; } = "";
    /// <summary>«3» o «3/12».</summary>
    public string Pista { get; init; } = "";
    public byte[]? Caratula { get; init; }

    public string Anio => Fecha.Length >= 4 && Fecha[..4].All(char.IsAsciiDigit) ? Fecha[..4] : "";
    public string Numero => Pista.Split('/')[0].TrimStart('0');
}

/// <summary>Qué cambiar. Lo que es null no se toca; una cadena vacía quita la etiqueta.</summary>
public sealed record CambioEtiquetas
{
    public string? Titulo { get; init; }
    public string? Artista { get; init; }
    public string? Album { get; init; }
    public string? Fecha { get; init; }
    public string? Pista { get; init; }
    public string? ArtistaAlbum { get; init; }
    public string? Genero { get; init; }
    /// <summary>Preparada antes con <see cref="EditorEtiquetas.PrepararCaratula"/>.</summary>
    public byte[]? Caratula { get; init; }
}

public enum FalloEtiquetas { Ninguno, NoEsta, Abierto, SinPermiso, SinEspacio, NoAdmite, Estropeado }

/// <summary>
/// Lee y cambia las etiquetas de la música ya descargada. El audio se copia tal cual, sin volver a codificarlo: se escribe en otro
/// archivo, se comprueba que suena exactamente lo mismo y solo entonces se cambia por el original.
/// </summary>
public static class EditorEtiquetas
{
    const long MaximoImagen = 100 * 1024 * 1024;
    static readonly TimeSpan Limite = TimeSpan.FromMinutes(5);
    static string Tipo(string archivo) => Path.GetExtension(archivo).ToLowerInvariant();
    public static bool Admite(string archivo) => Tipo(archivo) is ".mp3" or ".m4a" or ".flac" or ".opus" or ".ogg" or ".wav";
    /// <summary>El formato WAV no tiene sitio para la carátula ni para el artista del álbum.</summary>
    public static bool AdmiteCaratula(string archivo) => Admite(archivo) && Tipo(archivo) != ".wav";
    /// <summary>En estos, las etiquetas van en la pista de audio y no en el archivo, y FFmpeg no sabe escribir la carátula.</summary>
    static bool EsOgg(string archivo) => Tipo(archivo) is ".opus" or ".ogg";

    /// <summary>Null si no se puede leer.</summary>
    public static async Task<Etiquetas?> LeerEtiquetas(this Motores motores, string archivo, CancellationToken cancelar = default)
    {
        if (!Admite(archivo) || !File.Exists(archivo) || await Todas(motores, archivo, cancelar) is not { } hay) return null;
        string De(string clave) => hay.Etiquetas.GetValueOrDefault(clave, "").ReplaceLineEndings(" ").Trim();
        return new()
        {
            Titulo = De("title"), Artista = De("artist"), Album = De("album"), Fecha = De("date"), Pista = De("track"),
            Caratula = hay.Imagen ? await Imagen(motores, archivo, cancelar) : null
        };
    }

    static async Task<(Dictionary<string, string> Etiquetas, bool Imagen)?> Todas(Motores motores, string archivo, CancellationToken cancelar)
    {
        var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffprobe"),
            ["-v", "error", "-show_entries", "stream=codec_type:stream_tags:format_tags", "-of", "json", "-i", archivo], limite: Limite, cancelar: cancelar);
        if (s.Codigo != 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(s.Texto);
            var pistas = doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            var audio = pistas.Where(p => LectorAnalisis.Texto(p, "codec_type") == "audio").ToArray();
            if (audio.Length == 0) return null;
            var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if ((EsOgg(archivo) ? audio[0] : doc.RootElement.GetProperty("format")).TryGetProperty("tags", out var t))
                foreach (var p in t.EnumerateObject()) r[p.Name] = p.Value.ToString();
            return (r, pistas.Any(p => LectorAnalisis.Texto(p, "codec_type") == "video"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    static async Task<byte[]?> Imagen(Motores motores, string archivo, CancellationToken cancelar)
    {
        using var tmp = new CarpetaTemporal(motores.Sitio.Temporal);
        string salida = Path.Combine(tmp.Ruta, "c");
        await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"),
            ["-nostdin", "-v", "error", "-y", "-i", archivo, "-map", "0:v:0", "-frames:v", "1", "-c", "copy", "-f", "image2", "-update", "1", salida], limite: Limite, cancelar: cancelar);
        return File.Exists(salida) ? await File.ReadAllBytesAsync(salida, cancelar) : null;
    }

    /// <summary>
    /// Convierte la imagen elegida en un JPG de 1200 puntos como mucho. Se hace siempre: así no acaban dentro de la canción los
    /// datos que añade el móvil a una foto, como el sitio donde se hizo. Null si no es una imagen.
    /// </summary>
    public static async Task<byte[]?> PrepararCaratula(this Motores motores, string imagen)
    {
        try
        {
            using var tmp = new CarpetaTemporal(motores.Sitio.Temporal);
            string entrada = Path.Combine(tmp.Ruta, "m"), salida = Path.Combine(tmp.Ruta, "c.jpg");
            if (new FileInfo(imagen).Length > MaximoImagen) return null;
            File.Copy(imagen, entrada); // Con un «%» en el nombre, FFmpeg buscaría una serie de imágenes.
            // «file» sola: un archivo que diga ser una imagen no puede hacer que FFmpeg pida nada por internet.
            var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-y", "-protocol_whitelist", "file", "-i", entrada,
                "-frames:v", "1", "-map_metadata", "-1", "-vf", "scale='min(1200,iw)':'min(1200,ih)':force_original_aspect_ratio=decrease,format=yuvj420p", "-q:v", "3", "-update", "1", salida], limite: TimeSpan.FromSeconds(30));
            return s.Codigo == 0 && File.Exists(salida) && await File.ReadAllBytesAsync(salida) is [0xFF, 0xD8, ..] jpg ? jpg : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Si algo falla, el archivo se queda como estaba.</summary>
    public static async Task<FalloEtiquetas> CambiarEtiquetas(this Motores motores, string archivo, CambioEtiquetas c, CancellationToken cancelar = default)
    {
        if (!File.Exists(archivo)) return FalloEtiquetas.NoEsta;
        if (!Admite(archivo)) return FalloEtiquetas.NoAdmite;
        if (!AdmiteCaratula(archivo)) c = c with { Caratula = null, ArtistaAlbum = null };
        try
        {
            // Mejor saberlo antes de trabajar. Si lo abren mientras tanto, Windows no deja cambiarlo y da el mismo error.
            using (File.Open(archivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            // En su misma carpeta: dentro de un disco, cambiar uno por otro es un solo paso y no puede quedarse a medias.
            string carpeta = Path.GetDirectoryName(archivo)!;
            CarpetaTemporal.LimpiarRestos(carpeta);
            using var tmp = new CarpetaTemporal(carpeta);
            string nuevo = Path.Combine(tmp.Ruta, "nuevo" + Tipo(archivo));
            if (await Argumentos(motores, archivo, c, tmp.Ruta, cancelar) is not { } a) return FalloEtiquetas.Estropeado;
            var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-y", .. a, nuevo], limite: Limite, cancelar: cancelar);
            if (s.Codigo != 0 || !File.Exists(nuevo)) return Fallos.Clasificar(s.Errores) == Fallo.SinEspacio ? FalloEtiquetas.SinEspacio : FalloEtiquetas.Estropeado;
            if (await Sonido(motores, archivo, cancelar) is not { } antes || await Sonido(motores, nuevo, cancelar) != antes) return FalloEtiquetas.Estropeado;
            File.SetCreationTimeUtc(nuevo, File.GetCreationTimeUtc(archivo));
            File.Move(nuevo, archivo, true);
            return FalloEtiquetas.Ninguno;
        }
        catch (FileNotFoundException) { return FalloEtiquetas.NoEsta; }
        catch (IOException e) { return (e.HResult & 0xFFFF) switch { 32 or 33 => FalloEtiquetas.Abierto, 39 or 112 => FalloEtiquetas.SinEspacio, _ => FalloEtiquetas.SinPermiso }; }
        catch (UnauthorizedAccessException) { return FalloEtiquetas.SinPermiso; }
    }

    static async Task<string[]?> Argumentos(Motores motores, string archivo, CambioEtiquetas c, string carpeta, CancellationToken cancelar)
    {
        var cambios = new (string Clave, string? Valor)[] { ("title", c.Titulo), ("artist", c.Artista), ("album", c.Album), ("date", c.Fecha), ("track", c.Pista), ("album_artist", c.ArtistaAlbum), ("genre", c.Genero) }
            .Where(x => x.Valor != null).Select(x => (x.Clave, Valor: x.Valor!.ReplaceLineEndings(" ").Trim())).ToArray();
        if (EsOgg(archivo))
        {
            // Todas de nuevo y desde un archivo: la carátula va como una etiqueta más y no cabe en una orden.
            if (await Todas(motores, archivo, cancelar) is not { } hay) return null;
            foreach (var (clave, valor) in cambios) hay.Etiquetas[clave] = valor;
            hay.Etiquetas.Remove("METADATA_BLOCK_PICTURE");
            if ((c.Caratula ?? (hay.Imagen ? await Imagen(motores, archivo, cancelar) : null)) is { } i) hay.Etiquetas["METADATA_BLOCK_PICTURE"] = Convert.ToBase64String(BloqueDeImagen(i));
            string texto = Path.Combine(carpeta, "etiquetas.txt");
            await File.WriteAllTextAsync(texto, ";FFMETADATA1\n" + string.Concat(hay.Etiquetas.Where(x => x.Value.Length > 0).Select(x => $"{Escapar(x.Key)}={Escapar(x.Value)}\n")), new UTF8Encoding(false), cancelar);
            return ["-i", archivo, "-i", texto, "-map", "0:a", "-c", "copy", "-map_metadata", "-1", "-map_metadata:s:a:0", "1:g"];
        }
        var r = new List<string> { "-i", archivo };
        if (c.Caratula != null)
        {
            string imagen = Path.Combine(carpeta, "caratula.jpg");
            await File.WriteAllBytesAsync(imagen, c.Caratula, cancelar);
            r.AddRange(["-i", imagen]);
        }
        r.AddRange(["-map", "0:a"]);
        if (c.Caratula != null) r.AddRange(["-map", "1:v", "-disposition:v:0", "attached_pic", "-metadata:s:v:0", "title=Album cover", "-metadata:s:v:0", "comment=Cover (front)"]);
        else if (AdmiteCaratula(archivo)) r.AddRange(["-map", "0:v?"]);
        r.AddRange(["-c", "copy", "-map_metadata", "0"]);
        // La versión 3 es la que entiende el Explorador de Windows.
        if (Tipo(archivo) == ".mp3") r.AddRange(["-id3v2_version", "3"]);
        foreach (var (clave, valor) in cambios) r.AddRange(["-metadata", $"{clave}={valor}"]);
        return [.. r];
    }

    static string Escapar(string t) => string.Concat(t.ReplaceLineEndings("\n").Select(x => x is '=' or ';' or '#' or '\\' or '\n' ? "\\" + x : x.ToString()));

    /// <summary>Huella de los datos del audio, sin descomprimirlos: si no cambia, suena exactamente igual.</summary>
    static async Task<string?> Sonido(Motores motores, string archivo, CancellationToken cancelar)
    {
        var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-i", archivo, "-map", "0:a", "-c", "copy", "-f", "hash", "-hash", "sha256", "-"], limite: Limite, cancelar: cancelar);
        return s.Codigo == 0 && s.Texto.Trim() is { Length: > 0 } h ? h : null;
    }

    /// <summary>Como guarda FLAC una carátula, que es también como la llevan OPUS y OGG.</summary>
    static byte[] BloqueDeImagen(byte[] imagen)
    {
        byte[] tipo = Encoding.ASCII.GetBytes(imagen is [0x89, 0x50, ..] ? "image/png" : "image/jpeg");
        var m = new MemoryStream();
        void Entero(int n) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, n); m.Write(b); }
        Entero(3); // Portada.
        Entero(tipo.Length); m.Write(tipo);
        Entero(0); // Sin descripción, y sin medidas ni colores: se leen de la imagen.
        for (int i = 0; i < 4; i++) Entero(0);
        Entero(imagen.Length); m.Write(imagen);
        return m.ToArray();
    }
}
