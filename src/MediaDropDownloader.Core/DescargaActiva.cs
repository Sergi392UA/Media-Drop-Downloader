using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>
/// Una descarga con su carpeta temporal propia. Para PAUSAR se cancela el testigo que recibe
/// <see cref="Continuar"/> y más tarde se vuelve a llamar: sigue desde lo ya bajado. Para CANCELAR del todo
/// se cancela y se libera el objeto, que borra lo que hubiera a medias.
/// </summary>
public sealed partial class DescargaActiva(Motores motores, Busqueda b, Opciones o, string destino) : IDisposable
{
    const int DiscoLleno = unchecked((int)0x80070070), DiscoLleno2 = unchecked((int)0x80070027);
    readonly Analisis a = b.Mejor;
    readonly CancellationTokenSource parada = new();
    CarpetaTemporal? tmp;

    /// <summary>Termina de grabar un directo y guarda lo que lleva.</summary>
    public void Parar() { try { parada.Cancel(); } catch (ObjectDisposedException) { } }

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
                : a.Directo ? await Grabar(tmp.Ruta, alAvanzar, cancelar)
                : await ConMotor(tmp.Ruta, alAvanzar, cancelar);
            motores.Freno.Anotar(b.Red.Nombre, fallo);
            if (fallo != Fallo.Ninguno) return new(fallo, detalle, []);
            if (tmp.Archivos().Count == 0) return new(Fallo.SinContenido, detalle, []);

            if (o.Foto != FormatoFoto.Original)
            {
                alAvanzar?.Invoke(new(Etapa.Convirtiendo, null));
                foreach (var f in tmp.Archivos()) await ConvertirFoto(f, cancelar);
            }
            if (!a.Directo && o is { Tipo: TipoDescarga.Video, Video: FormatoVideo.Mov })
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
        foreach (var paso in motores.Argumentos.Descargar(a, a.Fuente ?? b.Enlace, o, carpeta))
        {
            var s = await motores.Lanzar(a.Motor, paso, b.Red, b.Sesion, alLeer: l =>
            {
                if (!galeria) { if (LectorAvance.Leer(l) is { } v) alAvanzar?.Invoke(v); }
                else if (l.Trim().Length > 0) alAvanzar?.Invoke(new(Etapa.Descargando, Math.Min(1, ++hechos / (double)a.Elementos)) { Hechos = hechos });
            }, cancelar: cancelar);
            errores += s.Errores;
            if (s.Codigo != 0) return (Fallos.Clasificar(s.Errores), Fallos.Limpiar(errores.Trim()));
        }
        return (Fallo.Ninguno, Fallos.Limpiar(errores.Trim()));
    }

    /// <summary>
    /// Graba hasta que acabe la emisión o se llame a <see cref="Parar"/>. Parar mata el motor, que deja el vídeo sin
    /// cerrar: por eso se rehace siempre con FFmpeg, copiando las pistas sin volver a comprimirlas.
    /// </summary>
    async Task<(Fallo, string)> Grabar(string carpeta, Action<Avance>? alAvanzar, CancellationToken cancelar)
    {
        // Al reintentar se empieza otra vez: lo emitido entre medias ya no está.
        foreach (var f in Directory.EnumerateFiles(carpeta, "0.*")) File.Delete(f);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        string errores = "";
        int codigo = 0;
        using (var fin = CancellationTokenSource.CreateLinkedTokenSource(cancelar, parada.Token))
        using (var cada = new Timer(_ => alAvanzar?.Invoke(new(Etapa.Grabando, null) { Lleva = reloj.Elapsed, Bytes = Pistas(carpeta).Sum(Ocupa) }), null, 0, 1000))
        {
            try
            {
                var s = await motores.Lanzar(a.Motor, motores.Argumentos.Grabar(a.Fuente ?? b.Enlace, o, carpeta), b.Red, b.Sesion, alLeer: _ => { }, cancelar: fin.Token);
                (errores, codigo) = (s.Errores, s.Codigo);
            }
            catch (OperationCanceledException) when (parada.IsCancellationRequested && !cancelar.IsCancellationRequested) { }
        }
        alAvanzar?.Invoke(new(Etapa.Guardando, null));
        var pistas = Pistas(carpeta).Where(f => Ocupa(f) > 0).ToArray();
        // Si se ha cortado a mitad, lo grabado se guarda igual.
        if (pistas.Length == 0) return (codigo != 0 ? Fallos.Clasificar(errores) : Fallo.SinContenido, Fallos.Limpiar(errores.Trim()));
        if (!o.DesdeElPrincipio) foreach (var f in pistas) QuitarUltimoFotograma(f);
        string nuevo = Path.Combine(carpeta, "0.temp.mp4");
        var r = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-y",
            .. pistas.SelectMany(f => new[] { "-fflags", "+discardcorrupt", "-i", f }),
            .. pistas.SelectMany((_, i) => new[] { "-map", $"{i}:v?", "-map", $"{i}:a?" }),
            "-c", "copy", .. pistas.Length > 1 ? ["-shortest"] : Array.Empty<string>(), "-movflags", "+faststart", nuevo], cancelar: cancelar);
        if (r.Codigo == 0 && File.Exists(nuevo))
        {
            foreach (var f in Directory.EnumerateFiles(carpeta, "0.*").Where(f => f != nuevo)) File.Delete(f);
            File.Move(nuevo, Path.Combine(carpeta, "0.mp4"));
        }
        // Una grabación no se puede repetir: si no se ha podido rehacer, se entrega tal como quedó.
        else foreach (var f in pistas) File.Move(f, Path.Combine(carpeta, Path.GetFileName(f).Replace(".part", "") is "0.mp4" ? "0.ts" : Path.GetFileName(f).Replace(".part", "")), true);
        return (Fallo.Ninguno, Fallos.Limpiar((errores + "\n" + r.Errores).Trim()));
    }

    /// <summary>
    /// Al matar el motor, el último fotograma queda a medias y FFmpeg no lo nota, porque en MPEG-TS no se dice cuánto mide.
    /// Se corta el archivo justo donde empieza. Va en paquetes de 188 bytes: el que abre un fotograma lleva una marca.
    /// </summary>
    internal static void QuitarUltimoFotograma(string archivo)
    {
        const int Paquete = 188;
        using var f = new FileStream(archivo, FileMode.Open, FileAccess.ReadWrite);
        if (f.ReadByte() != 0x47) return; // No es MPEG-TS.
        // Un fotograma de 4K no llega a estos 16 MB.
        long inicio = Math.Max(0, f.Length - Paquete * 90_000L) / Paquete * Paquete;
        var b = new byte[(f.Length - inicio) / Paquete * Paquete];
        f.Position = inicio;
        f.ReadExactly(b);
        for (int i = b.Length - Paquete; i >= 0; i -= Paquete)
        {
            if (b[i] != 0x47 || (b[i + 1] & 0x40) == 0 || (b[i + 3] & 0x10) == 0) continue;
            int datos = i + 4 + ((b[i + 3] & 0x20) != 0 ? 1 + b[i + 4] : 0);
            // 00 00 01 Ex: empieza un trozo de vídeo.
            if (datos + 4 > i + Paquete || b[datos] != 0 || b[datos + 1] != 0 || b[datos + 2] != 1 || (b[datos + 3] & 0xF0) != 0xE0) continue;
            if (inicio + i > 0) f.SetLength(inicio + i);
            return;
        }
    }

    /// <summary>Los archivos con imagen o sonido que ha dejado el motor. Si aún están las pistas sueltas, son lo completo.</summary>
    static string[] Pistas(string carpeta)
    {
        var todas = Directory.EnumerateFiles(carpeta).Where(f => Pista().IsMatch(Path.GetFileName(f))).ToArray();
        var sueltas = todas.Where(f => Path.GetFileName(f).StartsWith("0.f")).ToArray();
        return sueltas.Length > 0 ? sueltas : todas;
    }

    /// <summary>Lo que ocupa de verdad: mientras está abierto, la carpeta enseña un tamaño atrasado.</summary>
    static long Ocupa(string archivo)
    {
        try { using var f = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return f.Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    [GeneratedRegex(@"^0(\.f[\w-]+)?\.(mp4|ts|m4a|webm|mkv|aac)(\.part)?$")] private static partial Regex Pista();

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
        // Lo elegido de un álbum se guarda en su orden, no por el nombre que tenía en la red.
        if (a.Solo != null) bajados = [.. bajados.OrderBy(f => EnAlbum().Match(f) is { Success: true } m ? int.Parse(m.Groups[1].Value) : int.MaxValue)];
        // Un vídeo, su miniatura y sus subtítulos comparten número: 0.mp4, 0.jpg, 0.es.srt.
        var grupos = bajados.GroupBy(f => Numerado().Match(Path.GetFileName(f)) is { Success: true } m ? m.Groups[1].Value : f)
            .Select(g => g.Select(f => (f, Numerado().Match(Path.GetFileName(f)) is { Success: true } m ? m.Groups[2].Value : Path.GetExtension(f))).ToArray()).ToArray();
        // Windows y muchos programas fallan con rutas de más de 259 caracteres.
        int maximo = Math.Clamp(235 - Path.GetFullPath(destino).Length, 20, 120);
        string calidad = o.Tipo switch
        {
            TipoDescarga.Video when a.TieneVideo && a.Elementos <= 1 => (a.Calidades.FirstOrDefault(c => c.Alto <= (o.Alto ?? int.MaxValue))?.Alto ?? o.Alto) is { } h ? $"{h}p" : "",
            TipoDescarga.Audio => o is { Audio: FormatoAudio.Mp3, Kbps: { } k } ? $"{k} kbps" : "",
            _ => ""
        };
        var s = o.Sitio;
        string nombre = Plantilla.Nombre(s is { Numerar: true } ? Plantilla.Numerada(o.Nombre) : o.Nombre,
            new(a.Autor, a.Titulo, a.Publicado, b.Red.Nombre, calidad, a.Clave?.Split(':', '/')[^1] ?? "", DateTime.Now)
            {
                Album = a.Album ?? s?.Album ?? "", Lista = s?.Lista ?? "", Posicion = s?.Numero ?? "", Pista = s is { Album.Length: > 0 } ? s.Numero : a.Pista is { } p ? $"{p:00}" : ""
            }, maximo);
        return [.. grupos.SelectMany((g, i) => Nombres.MoverSinPisar(g, destino, grupos.Length == 1 ? nombre : $"{nombre} {i + 1:00}"))];
    }

    [GeneratedRegex(@"_(\d{5,})\.\w+$")] private static partial Regex EnAlbum();
    [GeneratedRegex(@"^(\d+)(\..+)$")] private static partial Regex Numerado();

    public void Dispose() { tmp?.Dispose(); parada.Dispose(); }
}
