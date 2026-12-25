using System.Text.RegularExpressions;

namespace Bajatodo.Nucleo;

/// <summary>
/// Una descarga con su carpeta temporal propia. Para PAUSAR se cancela el testigo que recibe
/// <see cref="Continuar"/> y más tarde se vuelve a llamar: sigue desde lo ya bajado. Para CANCELAR del todo
/// se cancela y se libera el objeto, que borra lo que hubiera a medias.
/// </summary>
public sealed partial class DescargaActiva(Motores motores, Busqueda b, Opciones o, string destino) : IDisposable
{
    const int DiscoLleno = unchecked((int)0x80070070), DiscoLleno2 = unchecked((int)0x80070027);
    readonly Analisis a = b.Mejor;
    CarpetaTemporal? tmp;

    public async Task<Descarga> Continuar(Action<Avance>? alAvanzar = null, CancellationToken cancelar = default)
    {
        if (a.Fallo != Fallo.Ninguno) return new(a.Fallo, a.Detalle, []);
        if (a.EsLista) return new(Fallo.EsLista, "", []);
        if (motores.Freno.Queda(b.Red.Nombre) != null) return new(Fallo.DemasiadasPeticiones, "", []);
        try
        {
            if (tmp is null)
            {
                // La carpeta temporal va dentro del destino, para que mover sea instantáneo (lección 3).
                Directory.CreateDirectory(destino);
                CarpetaTemporal.LimpiarRestos(destino);
                tmp = new CarpetaTemporal(destino);
            }
            var (fallo, detalle) = a.Imagenes.Count > 0
                ? await LectorReddit.DescargarImagenes(a, tmp.Ruta, alAvanzar, cancelar)
                : await ConMotor(tmp.Ruta, alAvanzar, cancelar);
            motores.Freno.Anotar(b.Red.Nombre, fallo);
            if (fallo != Fallo.Ninguno) return new(fallo, detalle, []);
            if (tmp.Archivos().Count == 0) return new(Fallo.SinContenido, detalle, []);

            if (o.Foto != FormatoFoto.Original)
            {
                alAvanzar?.Invoke(new(Etapa.Convirtiendo, null));
                foreach (var f in tmp.Archivos()) await ConvertirFoto(f, cancelar);
            }
            if (o is { Tipo: TipoDescarga.Video, Video: FormatoVideo.Mov })
                foreach (var f in tmp.Archivos().Where(f => f.EndsWith(".mkv")))
                {
                    alAvanzar?.Invoke(new(Etapa.Convirtiendo, null));
                    if (await CrearMov(f, cancelar) is { } error) return new(Fallo.FormatoNoDisponible, error, []);
                }
            alAvanzar?.Invoke(new(Etapa.Guardando, 1));
            var finales = Guardar(tmp.Archivos());
            tmp.Dispose();
            tmp = null;
            return new(Fallo.Ninguno, detalle, finales);
        }
        // La carpeta temporal se conserva: lo ya bajado sirve al reintentar.
        catch (IOException e) { return new(e.HResult is DiscoLleno or DiscoLleno2 ? Fallo.SinEspacio : Fallo.SinPermiso, Fallos.Limpiar(e.Message), []); }
        catch (UnauthorizedAccessException e) { return new(Fallo.SinPermiso, Fallos.Limpiar(e.Message), []); }
    }

    async Task<(Fallo, string)> ConMotor(string carpeta, Action<Avance>? alAvanzar, CancellationToken cancelar)
    {
        var errores = "";
        int hechos = 0;
        bool galeria = a.Motor == Argumentos.GalleryDl;
        foreach (var paso in motores.Argumentos.Descargar(a, b.Enlace, o, carpeta))
        {
            var s = await motores.Ejecutor.Lanzar(motores.Programa(a.Motor), paso, alLeer: l =>
            {
                if (!galeria) { if (LectorAvance.Leer(l) is { } v) alAvanzar?.Invoke(v); }
                else if (l.Trim().Length > 0) alAvanzar?.Invoke(new(Etapa.Descargando, Math.Min(1, ++hechos / (double)a.Elementos)) { Hechos = hechos });
            }, cancelar: cancelar);
            errores += s.Errores;
            if (s.Codigo != 0) return (Fallos.Clasificar(s.Errores), Fallos.Limpiar(errores.Trim()));
        }
        return (Fallo.Ninguno, Fallos.Limpiar(errores.Trim()));
    }

    /// <summary>Convierte una foto a JPG o PNG. Los GIF se dejan como están, porque perderían la animación.</summary>
    async Task ConvertirFoto(string archivo, CancellationToken cancelar)
    {
        string de = Path.GetExtension(archivo).ToLowerInvariant(), a = "." + o.Foto.ToString().ToLowerInvariant();
        if (de is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".heic" or ".avif") || de == a || (de == ".jpeg" && a == ".jpg")) return;
        string nuevo = Path.ChangeExtension(archivo, a), temporal = Path.ChangeExtension(archivo, ".temp" + a);
        // El JPG no admite transparencia: se pone un fondo blanco debajo.
        string[] ajuste = a == ".png" ? [] : ["-filter_complex",
            "[0:v]format=rgba,split[f][i];[f]drawbox=c=white:t=fill:replace=1[b];[b][i]overlay=format=auto,format=yuvj444p", "-q:v", "2"];
        var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"),
            ["-nostdin", "-v", "error", "-y", "-i", archivo, .. ajuste, "-frames:v", "1", "-update", "1", temporal], cancelar: cancelar);
        if (s.Codigo != 0 || !File.Exists(temporal)) return; // Se queda la original.
        File.Move(temporal, nuevo);
        File.Delete(archivo);
    }

    /// <summary>
    /// Pasa un MKV a MOV. Copia la imagen y el sonido tal cual si el MOV los admite; si no (VP9, AV1, Opus),
    /// los convierte, que en 4K es lento. Devuelve el detalle técnico si falla.
    /// </summary>
    async Task<string?> CrearMov(string archivo, CancellationToken cancelar)
    {
        var p = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffprobe"),
            ["-v", "error", "-show_entries", "stream=codec_name", "-of", "csv=p=0", "-i", archivo], cancelar: cancelar);
        var codecs = p.Texto.Split('\n', StringSplitOptions.TrimEntries);
        string[] imagen = codecs.Contains("h264") ? ["-c:v", "copy"] : codecs.Contains("hevc") ? ["-c:v", "copy", "-tag:v", "hvc1"]
            : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p"];
        string[] sonido = codecs.Contains("aac") || codecs.Contains("mp3") ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"];
        string temporal = Path.ChangeExtension(archivo, ".temp.mov");
        var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-y", "-i", archivo,
            "-map", "0:v:0", "-map", "0:a?", "-map", "0:s?", .. imagen, .. sonido, "-c:s", "mov_text", temporal], cancelar: cancelar);
        if (s.Codigo != 0) return Fallos.Limpiar(s.Errores.Trim());
        File.Move(temporal, Path.ChangeExtension(archivo, ".mov"));
        File.Delete(archivo);
        return null;
    }

    List<string> Guardar(IReadOnlyList<string> bajados)
    {
        // Si los subtítulos ya van dentro del vídeo, el archivo suelto que deja yt-dlp sobra.
        if (o is { Tipo: TipoDescarga.Video, Subtitulo: not null, SubtituloDentro: true })
            bajados = [.. bajados.Where(f => Path.GetExtension(f) is not (".vtt" or ".srt"))];
        // Un vídeo, su miniatura y sus subtítulos comparten número: 0.mp4, 0.jpg, 0.es.srt.
        var grupos = bajados.GroupBy(f => Numerado().Match(Path.GetFileName(f)) is { Success: true } m ? m.Groups[1].Value : f)
            .Select(g => g.Select(f => (f, Numerado().Match(Path.GetFileName(f)) is { Success: true } m ? m.Groups[2].Value : Path.GetExtension(f))).ToArray()).ToArray();
        // Windows y muchos programas fallan con rutas de más de 259 caracteres.
        int maximo = Math.Clamp(235 - Path.GetFullPath(destino).Length, 20, 120);
        // En X el título ya suele empezar por el autor.
        string? texto = o.Nombre == NombreArchivo.Titulo || a.Autor is null || a.Titulo?.StartsWith(a.Autor + " - ") == true
            ? a.Titulo ?? a.Autor : $"{Nombres.Seguro(a.Autor, 40)} - {a.Titulo ?? "Sin título"}";
        if (o.Nombre == NombreArchivo.FechaAutorTitulo) texto = $"{a.Publicado ?? DateOnly.FromDateTime(DateTime.Now):yyyy-MM-dd} - {texto ?? "Sin título"}";
        string nombre = Nombres.Seguro(texto, maximo);
        return [.. grupos.SelectMany((g, i) => Nombres.MoverSinPisar(g, destino, grupos.Length == 1 ? nombre : $"{nombre} {i + 1:00}"))];
    }

    [GeneratedRegex(@"^(\d+)(\..+)$")] private static partial Regex Numerado();

    public void Dispose() => tmp?.Dispose();
}
