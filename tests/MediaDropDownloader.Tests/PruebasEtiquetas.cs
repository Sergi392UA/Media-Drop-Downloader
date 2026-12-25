using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Necesita el FFmpeg de verdad, que no está en el repositorio. Sin él, la prueba se salta y lo dice.</summary>
public sealed class ConFfmpegAttribute : TheoryAttribute
{
    public static string? Bin { get; } = Buscar();
    public ConFfmpegAttribute() { if (Bin is null) Skip = "Falta FFmpeg en engines/bin."; }
    static string? Buscar()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "engines", "bin") is var b && File.Exists(Path.Combine(b, "ffmpeg.exe")) && File.Exists(Path.Combine(b, "ffprobe.exe"))) return b;
        return null;
    }
}

/// <summary>Leer y cambiar etiquetas. Los archivos de ejemplo se crean aquí: un pitido de un segundo y un color liso.</summary>
public sealed class PruebasEtiquetas : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("etiquetas ñ 100% ").FullName;
    readonly Motores motores;
    public PruebasEtiquetas() => motores = new(new Ubicaciones(ConFfmpegAttribute.Bin ?? raiz, Path.Combine(raiz, "data")));
    public void Dispose() => Directory.Delete(raiz, true);

    async Task<string> Ffmpeg(params string[] a)
    {
        var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", "-y", .. a]);
        Assert.True(s.Codigo == 0, s.Errores);
        return s.Texto.Trim();
    }

    async Task<string> Cancion(string tipo)
    {
        string f = Path.Combine(raiz, "01 - Canción 日本 100%d." + tipo);
        await Ffmpeg(["-f", "lavfi", "-i", "sine=440:duration=1", .. tipo == "opus" ? new[] { "-c:a", "libopus", "-metadata:s:a:0" } : ["-metadata"], "title=Antes",
            .. tipo == "opus" ? new[] { "-metadata:s:a:0" } : ["-metadata"], "artist=Quien sea", .. tipo == "opus" ? new[] { "-metadata:s:a:0" } : ["-metadata"], "comment=No me toques; a=b #1", f]);
        return f;
    }
    async Task<string> Imagen(string color, string nombre)
    {
        string f = Path.Combine(raiz, nombre);
        await Ffmpeg("-f", "lavfi", "-i", $"color={color}:s=1600x1000", "-frames:v", "1", "-update", "1", f);
        return f;
    }
    Task<string> Sonido(string f) => Ffmpeg("-i", f, "-map", "0:a", "-f", "md5", "-");
    Task<string> Leer(string f, string clave) => motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffprobe"), ["-v", "error", "-select_streams", "a", "-show_entries", $"stream_tags={clave}:format_tags={clave}", "-of", "default=nk=1:nw=1", f]).ContinueWith(t => t.Result.Texto.Trim());

    [ConFfmpeg, InlineData("mp3"), InlineData("m4a"), InlineData("flac"), InlineData("opus"), InlineData("wav")]
    public async Task Cambia_solo_lo_que_se_pide_y_el_audio_queda_igual(string tipo)
    {
        string f = await Cancion(tipo), sonido = await Sonido(f);
        var nacio = File.GetCreationTimeUtc(f);
        byte[] jpg = (await motores.PrepararCaratula(await Imagen("red", "foto 50%.png")))!;

        Assert.Equal(FalloEtiquetas.Ninguno, await motores.CambiarEtiquetas(f, new() { Titulo = "Después = ñ; #2 \\ 日本", Album = "Disco", Fecha = "2008", Pista = "3", ArtistaAlbum = "Varios artistas", Genero = "Rock", Caratula = jpg }));

        var e = (await motores.LeerEtiquetas(f))!;
        Assert.Equal(("Después = ñ; #2 \\ 日本", "Quien sea", "Disco", "2008", "3"), (e.Titulo, e.Artista, e.Album, e.Anio, e.Numero));
        Assert.Equal("No me toques; a=b #1", await Leer(f, "comment"));
        Assert.Equal("Rock", await Leer(f, "genre"));
        Assert.Equal(sonido, await Sonido(f));
        Assert.Equal(nacio, File.GetCreationTimeUtc(f));
        // En WAV no caben ni la carátula ni el artista del álbum.
        bool wav = tipo == "wav";
        Assert.Equal(wav ? "" : "Varios artistas", await Leer(f, "album_artist"));
        Assert.Equal(wav ? null : jpg, e.Caratula);

        // Lo que no se nombra se conserva, también la carátula. Una cadena vacía quita la etiqueta.
        Assert.Equal(FalloEtiquetas.Ninguno, await motores.CambiarEtiquetas(f, new() { Album = "", Fecha = "" }));
        e = (await motores.LeerEtiquetas(f))!;
        Assert.Equal(("Después = ñ; #2 \\ 日本", "", "", "3"), (e.Titulo, e.Album, e.Fecha, e.Pista));
        Assert.Equal(wav ? null : jpg, e.Caratula);

        // Y otra carátula sustituye a la que había: no se van juntando.
        if (!wav)
        {
            byte[] otra = (await motores.PrepararCaratula(await Imagen("blue", "otra.webp")))!;
            Assert.Equal(FalloEtiquetas.Ninguno, await motores.CambiarEtiquetas(f, new() { Caratula = otra }));
            Assert.Equal(otra, (await motores.LeerEtiquetas(f))!.Caratula);
            Assert.NotEqual(jpg, otra);
            Assert.Equal("video", (await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffprobe"), ["-v", "error", "-select_streams", "v", "-show_entries", "stream=codec_type", "-of", "csv=p=0", f])).Texto.Trim());
        }
        Assert.Equal(sonido, await Sonido(f));
        Assert.Empty(Directory.GetDirectories(raiz, ".mdd-*"));
    }

    [ConFfmpeg, InlineData(FileShare.Read), InlineData(FileShare.ReadWrite | FileShare.Delete)]
    public async Task Si_esta_abierto_en_otro_programa_lo_dice_y_no_lo_toca(FileShare como)
    {
        string f = await Cancion("mp3");
        byte[] antes = File.ReadAllBytes(f);
        using (File.Open(f, FileMode.Open, FileAccess.Read, como))
            Assert.Equal(FalloEtiquetas.Abierto, await motores.CambiarEtiquetas(f, new() { Titulo = "Otro" }));
        Assert.Equal(antes, File.ReadAllBytes(f));
        Assert.Equal(FalloEtiquetas.Ninguno, await motores.CambiarEtiquetas(f, new() { Titulo = "Otro" }));
    }

    [ConFfmpeg, InlineData(0)]
    public async Task Lo_que_no_se_puede_cambiar_se_queda_como_estaba(int _)
    {
        var c = new CambioEtiquetas { Titulo = "Otro" };
        Assert.Equal(FalloEtiquetas.NoEsta, await motores.CambiarEtiquetas(Path.Combine(raiz, "no.mp3"), c));
        string roto = Path.Combine(raiz, "roto.mp3"), aac = Path.Combine(raiz, "a.aac"), solo = await Cancion("flac");
        File.WriteAllText(roto, "esto no es música"); File.WriteAllText(aac, "x");
        Assert.Equal(FalloEtiquetas.Estropeado, await motores.CambiarEtiquetas(roto, c));
        Assert.Equal("esto no es música", File.ReadAllText(roto));
        Assert.Null(await motores.LeerEtiquetas(roto));
        Assert.Equal(FalloEtiquetas.NoAdmite, await motores.CambiarEtiquetas(aac, c));
        File.SetAttributes(solo, FileAttributes.ReadOnly);
        Assert.Equal(FalloEtiquetas.SinPermiso, await motores.CambiarEtiquetas(solo, c));
        File.SetAttributes(solo, FileAttributes.Normal);
        using var parar = new CancellationTokenSource();
        parar.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => motores.CambiarEtiquetas(solo, c, parar.Token));
        Assert.Equal("Antes", (await motores.LeerEtiquetas(solo))!.Titulo);
        Assert.Empty(Directory.GetDirectories(raiz, ".mdd-*"));
    }

    [ConFfmpeg, InlineData(0)]
    public async Task La_caratula_se_reduce_y_pierde_los_datos_de_la_foto(int _)
    {
        // Como la de un móvil: apuntado de lado y con sus datos.
        string foto = await Imagen("red", "foto.jpg");
        byte[] exif = [.. "Exif\0\0II*\0"u8, 8, 0, 0, 0, 2, 0, 0x0E, 1, 2, 0, 8, 0, 0, 0, 38, 0, 0, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0, .. "secreto\0"u8], sola = File.ReadAllBytes(foto);
        File.WriteAllBytes(foto, [0xFF, 0xD8, 0xFF, 0xE1, 0, (byte)(exif.Length + 2), .. exif, .. sola[2..]]);
        Assert.Contains("secreto", File.ReadAllText(foto, System.Text.Encoding.Latin1));
        byte[] jpg = (await motores.PrepararCaratula(foto))!;
        Assert.DoesNotContain("secreto", System.Text.Encoding.Latin1.GetString(jpg));
        string f = Path.Combine(raiz, "r.jpg");
        File.WriteAllBytes(f, jpg);
        Assert.Equal("750,1200", (await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffprobe"), ["-v", "error", "-show_entries", "stream=width,height", "-of", "csv=p=0", f])).Texto.Trim());
        string falsa = Path.Combine(raiz, "falsa.jpg");
        File.WriteAllText(falsa, "#EXTM3U\n#EXTINF:1,\nhttp://127.0.0.1:9/x.ts\n");
        Assert.Null(await motores.PrepararCaratula(falsa));
    }

    // ---------- El panel ----------
    /// <summary>Una colección con una canción de cada tipo que se diga, y su lista de reproducción.</summary>
    async Task<(Servicios S, ModeloHistorial H, long Id)> Coleccion(params string[] tipos)
    {
        var s = new Servicios(new Ubicaciones(ConFfmpegAttribute.Bin!, Path.Combine(raiz, "data")), raiz, carpetaNavegadores: Path.Combine(raiz, "nav"));
        var c = s.Historial.Abrir(new(TipoColeccion.Lista, "Noches", new("https://falso.test/noches"), "Spotify"));
        s.Historial.PonerCarpeta(c.Id, raiz);
        s.Historial.PonerConLista(c.Id, true);
        for (int i = 0; i < tipos.Length; i++)
        {
            string f = Path.Combine(raiz, $"{i + 1}.{tipos[i].TrimStart('-')}");
            if (tipos[i][0] != '-') File.Copy(await Cancion(tipos[i]), f); // Con un guion, su archivo ya no está.
            s.Historial.Meter(c.Id, s.Historial.Anadir(new() { Fecha = DateTime.Now, Red = "YouTube", Titulo = "Antes", Autor = "Quien sea", Enlace = "https://falso.test/" + i, Clave = "k" + i, Formato = tipos[i], Archivos = [f], Origen = c.Id }).Id, i + 1);
        }
        var h = new ModeloHistorial(s, _ => { });
        h.AbrirColeccion(c.Id);
        await Leida(h);
        return (s, h, c.Id);
    }
    static async Task Esperar(Func<bool> hasta) { for (int i = 0; !hasta(); i++) { Assert.True(i < 400, "No llega."); await Task.Delay(25); } }
    static Task Leida(ModeloHistorial h) => Esperar(() => !Campo(h, "Título").Fijo || h.Etiquetas.Hoja!.Mal);
    static CampoEtiqueta Campo(ModeloHistorial h, string nombre) => h.Etiquetas.Hoja!.Largos.Concat(h.Etiquetas.Hoja.Cortos).First(c => c.Nombre == nombre);
    static async Task Guardar(ModeloHistorial h) { h.Etiquetas.Guardar.Execute(null); await h.Etiquetas.Trabajo; }

    [ConFfmpeg, InlineData(0)]
    public async Task El_panel_cambia_una_cancion_y_todo_lo_que_la_nombra(int _)
    {
        var (s, h, id) = await Coleccion("mp3", "flac");
        using var __ = s;
        // La primera sale elegida, con lo que hay en el archivo.
        Assert.True(h.EnEtiquetas && !h.EnDetalle);
        Assert.Equal("1", h.Elegida!.Numero);
        Assert.Equal("Se escriben dentro del archivo. El audio no cambia.", h.Etiquetas.Hoja!.Nota);
        await Guardar(h);
        Assert.Equal("No has cambiado nada.", h.Etiquetas.Hoja.Nota);

        Campo(h, "Título").Valor = " ";
        await Guardar(h);
        Assert.Equal(("El título no puede quedar vacío.", true), (h.Etiquetas.Hoja.Nota, h.Etiquetas.Hoja.Mal));
        Campo(h, "Título").Valor = "Kilómetro cero"; Campo(h, "Álbum").Valor = "Mapas"; Campo(h, "Año").Valor = "24";
        Assert.False(h.Etiquetas.Hoja.Mal);
        await Guardar(h);
        Assert.Equal("El año son cuatro cifras.", h.Etiquetas.Hoja.Nota);
        Campo(h, "Año").Valor = "2024"; Campo(h, "Pista").Valor = "٣"; // Un tres, escrito con un teclado árabe.
        h.Etiquetas.ElegirImagen = () => Path.Combine(raiz, "no-hay.jpg");
        h.Etiquetas.CambiarCaratula.Execute(null);
        await Esperar(() => h.Etiquetas.Hoja.Mal);
        string foto = await Imagen("red", "foto.jpg");
        h.Etiquetas.ElegirImagen = () => foto;
        h.Etiquetas.CambiarCaratula.Execute(null);
        await Esperar(() => h.Etiquetas.Hoja.NuevaCaratula != null && !h.Etiquetas.Hoja.Mal);

        // Se mira otra canción y se vuelve: lo escrito sigue ahí.
        Assert.Equal("Hay cambios sin guardar.", h.Etiquetas.Hoja.Nota);
        h.Elegida = h.Entradas[1];
        await Leida(h);
        Assert.Equal("Antes", Campo(h, "Título").Valor);
        h.Elegida = h.Entradas[0];
        await Leida(h);
        Assert.Equal("Kilómetro cero", Campo(h, "Título").Valor);

        await Guardar(h);
        Assert.Equal(("Guardadas. La colección ya las usa.", false), (h.Etiquetas.Hoja.Nota, h.Etiquetas.Hoja.Mal));
        var e = (await motores.LeerEtiquetas(Path.Combine(raiz, "1.mp3")))!;
        Assert.Equal(("Kilómetro cero", "Quien sea", "Mapas", "2024", "3"), (e.Titulo, e.Artista, e.Album, e.Fecha, e.Pista));
        Assert.NotNull(e.Caratula);
        Assert.Equal(("Kilómetro cero", "Mapas"), (h.Entradas[0].Titulo, h.Entradas[0].Album));
        Assert.Equal(new FileInfo(Path.Combine(raiz, "1.mp3")).Length, h.Entradas[0].E.Bytes);
        Assert.Single(s.Historial.Buscar("kilometro mapas"));
        Assert.True(File.Exists(s.Historial.Miniatura(h.Entradas[0].E.Id)));
        Assert.Contains("Quien sea - Kilómetro cero\n1.mp3", File.ReadAllText(Directory.GetFiles(raiz, "*.m3u8").Single()));
        Assert.Equal("Antes", (await motores.LeerEtiquetas(Path.Combine(raiz, "2.flac")))!.Titulo);
    }

    [ConFfmpeg, InlineData(0)]
    public async Task El_panel_cambia_toda_la_coleccion_y_dice_lo_que_no_ha_podido(int _)
    {
        var (s, h, id) = await Coleccion("mp3", "wav", "-mp3");
        using var __ = s;
        h.Etiquetas.Modo = h.Etiquetas.Modos[1];
        Assert.Equal("Se aplica a las 3 canciones. Lo que dejes vacío no se toca. En los archivos WAV no caben la carátula ni el artista del álbum.", h.Etiquetas.Hoja!.Nota);
        await Guardar(h);
        Assert.Equal("No has cambiado nada.", h.Etiquetas.Hoja.Nota);

        string foto = await Imagen("blue", "foto.png");
        h.Etiquetas.ElegirImagen = () => foto;
        h.Etiquetas.CambiarCaratula.Execute(null);
        await Esperar(() => h.Etiquetas.Hoja.NuevaCaratula != null && !h.Etiquetas.Hoja.Mal);
        Campo(h, "Nombre de la colección").Valor = "Noches de carretera"; Campo(h, "Artista del álbum").Valor = "Varios artistas"; Campo(h, "Género").Valor = "Rock";
        await Guardar(h);
        Assert.Equal("Guardadas en 2 canciones.\nNo se ha podido cambiar 1 canción:\nAntes: El archivo ya no está en su sitio.", h.Etiquetas.Hoja.Nota);
        Assert.True(h.Etiquetas.Modo.Valor); // Al volver a leer la lista no se cambia de pestaña.
        Assert.Equal("Noches de carretera", h.NombreAbierta);
        string mp3 = Path.Combine(raiz, "1.mp3"), wav = Path.Combine(raiz, "2.wav");
        Assert.Equal(("Rock", "Varios artistas", "Rock", ""), (await Leer(mp3, "genre"), await Leer(mp3, "album_artist"), await Leer(wav, "genre"), await Leer(wav, "album_artist")));
        Assert.Equal("Antes", (await motores.LeerEtiquetas(mp3))!.Titulo);
        Assert.NotNull((await motores.LeerEtiquetas(mp3))!.Caratula);
        Assert.Equal([s.Historial.Caratula(id)], s.Historial.Portada(s.Historial.Coleccion(id)!));
        Assert.False(File.Exists(s.Historial.Miniatura(h.Entradas[1].E.Id)));
    }

    [ConFfmpeg, InlineData(0)]
    public async Task Guardar_toda_la_coleccion_se_puede_parar(int _)
    {
        var (s, h, id) = await Coleccion("mp3", "mp3", "mp3", "mp3");
        using var __ = s;
        h.Etiquetas.Modo = h.Etiquetas.Modos[1];
        Campo(h, "Género").Valor = "Rock";
        h.Etiquetas.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModeloEtiquetas.Avance) && h.Etiquetas.Avance == "Guardando 2 de 4") h.Etiquetas.Guardar.Execute(null); };
        h.Etiquetas.Guardar.Execute(null);
        Assert.Equal("Parar", h.Etiquetas.TextoGuardar);
        await Esperar(() => !h.Etiquetas.Guardando);
        Assert.Equal(("Guardar etiquetas", ""), (h.Etiquetas.TextoGuardar, h.Etiquetas.Avance));
        Assert.Equal("Guardadas en 1 canción. Has parado antes de acabar.", h.Etiquetas.Hoja!.Nota);
        Assert.Equal(["Rock", "", "", ""], await Task.WhenAll(h.Entradas.Select(t => Leer(t.E.Archivos[0], "genre"))));
        Assert.Empty(Directory.GetDirectories(raiz, ".mdd-*"));
    }
}
