using System.Diagnostics;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

public sealed class PruebasNucleo : IDisposable
{
    static readonly string Falso = Path.Combine(AppContext.BaseDirectory, "FakeEngine.exe");
    readonly string raiz = Directory.CreateTempSubdirectory("pruebas ñ ").FullName;
    string Tmp => Path.Combine(raiz, "tmp");

    public void Dispose() => Directory.Delete(raiz, true);

    [Fact]
    public async Task Los_argumentos_llegan_intactos()
    {
        string[] raros = ["https://e.com/?a=1&b=2", "con \"comillas\" y espacios", "%PATH% & calc", "ñ 🍞 日本", "acaba en \\", "--", "-U"];
        var s = await new Ejecutor(Tmp).Lanzar(Falso, ["eco", .. raros]);
        Assert.Equal(raros, s.Texto.TrimEnd('\n').Split('\n'));
    }

    [Fact]
    public async Task Los_temporales_van_a_datos_y_se_borran()
    {
        var s = await new Ejecutor(Tmp).Lanzar(Falso, ["entorno"]);
        Assert.All(s.Texto.TrimEnd('\n').Split('\n'), l => Assert.StartsWith(Tmp, l));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Tmp));
    }

    [Fact]
    public async Task Cancelar_cierra_tambien_a_los_hijos_y_borra_las_cookies()
    {
        using var c = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        string? linea = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Ejecutor(Tmp).Lanzar(Falso, ["colgado"],
            alLeer: l => { linea = l; c.Cancel(); }, cancelar: c.Token));
        var p = linea!.Split(' ', 3);
        Assert.All(p[..2], id => Assert.False(Vive(int.Parse(id))));
        Assert.False(Directory.Exists(p[2]));
    }

    [Fact]
    public async Task El_limite_de_tiempo_corta_un_motor_colgado()
    {
        var s = await new Ejecutor(Tmp).Lanzar(Falso, ["dormir"], limite: TimeSpan.FromSeconds(1));
        Assert.True(s.Agotado);
    }

    static bool Vive(int id)
    {
        try { using var p = Process.GetProcessById(id); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    [Fact]
    public void La_limpieza_respeta_lo_que_se_esta_usando()
    {
        using var viva = new CarpetaTemporal(raiz);
        string resto = Path.Combine(raiz, ".bajatodo-resto");
        Directory.CreateDirectory(resto);
        File.WriteAllText(Path.Combine(resto, ".en-uso"), "");
        File.WriteAllText(Path.Combine(resto, "cookies.sqlite"), "copia");
        CarpetaTemporal.LimpiarRestos(raiz);
        Assert.False(Directory.Exists(resto));
        Assert.True(Directory.Exists(viva.Ruta));
    }

    [Fact]
    public void Mover_no_sobrescribe_nunca()
    {
        string Nuevo(string t) { string f = Path.Combine(raiz, "origen.mp4"); File.WriteAllText(f, t); return f; }
        string Mover(string t) => Nombres.MoverSinPisar([(Nuevo(t), ".mp4")], raiz, "vídeo").Single();
        string a = Mover("1"), b = Mover("2"), c = Mover("3");
        Assert.Equal(["vídeo.mp4", "vídeo (2).mp4", "vídeo (3).mp4"], new[] { a, b, c }.Select(Path.GetFileName));
        Assert.Equal("1", File.ReadAllText(a));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("a/b\\c:d*?\"<>|", "a_b_c_d______")]
    [InlineData("  hola \n mundo.. ", "hola mundo")]
    [InlineData("", "Sin título")]
    [InlineData(null, "Sin título")]
    [InlineData("Pan 🍞👩‍🍳", "Pan 🍞👩‍🍳")]
    public void Nombres_seguros(string? texto, string esperado) => Assert.Equal(esperado, Nombres.Seguro(texto));

    [Fact]
    public void Un_titulo_larguisimo_no_parte_un_emoji()
    {
        string n = Nombres.Seguro(string.Concat(Enumerable.Repeat("👩‍🍳", 200)));
        Assert.True(n.Length <= 120);
        Assert.EndsWith("🍳", n);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=x", "YouTube")]
    [InlineData("youtu.be/x", "YouTube")]
    [InlineData("https://vm.tiktok.com/x", "TikTok")]
    [InlineData("https://notx.com/a", "notx.com")]
    [InlineData("https://www.ejemplo.es/a", "ejemplo.es")]
    public void Identifica_la_red(string enlace, string red) =>
        Assert.Equal(red, Redes.Identificar(Redes.LeerEnlace(enlace)!).Nombre);

    [Theory]
    [InlineData("")]
    [InlineData("hola")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("--exec calc")]
    public void Rechaza_lo_que_no_es_un_enlace(string texto) => Assert.Null(Redes.LeerEnlace(texto));

    [Fact]
    public void El_detalle_tecnico_no_lleva_cookies_ni_firmas()
    {
        string t = Fallos.Limpiar("Cookie: sessionid=SECRETO; a=b\nset-cookie: x=SECRETO\n" +
            "HTTP 403 https://cdn.e.com/v.mp4?sig=SECRETO&t=1 fin");
        Assert.DoesNotContain("SECRETO", t);
        Assert.Contains("https://cdn.e.com/v.mp4", t);
        Assert.EndsWith("fin", t);
    }

    [Fact]
    public void Lee_el_progreso()
    {
        Assert.Equal(0.5, LectorAvance.Leer("@P|50|100|2048|3|avc1|mp4a|mp4")!.Fraccion);
        Assert.Equal(0.45, LectorAvance.Leer("@P|50|100|NA|NA|avc1|none|mp4")!.Fraccion);
        Assert.Equal(0.95, LectorAvance.Leer("@P|50|100|NA|NA|none|mp4a|m4a")!.Fraccion!.Value, 6);
        Assert.Null(LectorAvance.Leer("@P|50|NA|NA|NA|avc1|mp4a|mp4")!.Fraccion);
        Assert.Null(LectorAvance.Leer("@P|50|100|NA|NA|NA|NA|vtt"));
        Assert.Equal(0.375, LectorAvance.Leer("@P|50|100|NA|NA|avc1|mp4a|mp4|2|4")!.Fraccion);
        Assert.Null(LectorAvance.Leer("[download] 50%"));
        Assert.Equal(Etapa.Convirtiendo, LectorAvance.Leer("@C")!.Etapa);
    }

    [Fact]
    public void El_tamano_es_el_de_la_version_que_se_bajaria()
    {
        string json = """
            {"title":"t","duration":10,"formats":[
              {"vcodec":"none","acodec":"opus","filesize":900,"abr":900},{"vcodec":"none","acodec":"mp4a.40.2","filesize":10,"abr":128},
              {"vcodec":"avc1","acodec":"none","height":1080,"width":1920,"fps":60,"filesize":100,"protocol":"https"},
              {"vcodec":"avc1","acodec":"none","height":1080,"width":1920,"fps":60,"filesize_approx":700,"protocol":"m3u8_native"},
              {"vcodec":"av01","acodec":"none","height":1080,"width":1920,"fps":60,"filesize":50,"protocol":"https"},
              {"vcodec":"avc1","acodec":"mp4a","height":640,"width":360,"fps":30,"tbr":8}]}
            """;
        var c = LectorAnalisis.Leer("yt-dlp", new Salida(0, json, "")).Calidades;
        Assert.Equal([(1080, 110L), (360, 10000L)], c.Select(x => (x.Alto, x.Bytes!.Value)));
    }

    // Mensajes reales recogidos en la fase 0.
    [Theory]
    [InlineData("ERROR: [Reddit] 6rrwyj: Account authentication is required. Use --cookies", Fallo.RequiereSesion)]
    [InlineData("[error] {\"error\": \"HttpError\", \"message\": \"'401 Unauthorized' for 'https://www.instagram.com/'\"}", Fallo.RequiereSesion)]
    [InlineData("[error] \"You've been blocked by network security.\"", Fallo.RequiereSesion)]
    [InlineData("ERROR: [twitter] 894: No video could be found in this tweet", Fallo.SinContenido)]
    [InlineData("WARNING: x\nERROR: Unsupported URL: https://e.com", Fallo.NoCompatible)]
    [InlineData("[twitter][info] Requesting guest token", Fallo.SinContenido)]
    [InlineData("", Fallo.SinContenido)]
    [InlineData("ERROR: HTTP Error 429: Too Many Requests", Fallo.DemasiadasPeticiones)]
    [InlineData("ERROR: algo raro", Fallo.Desconocido)]
    public void Clasifica_los_fallos(string errores, Fallo esperado) => Assert.Equal(esperado, Fallos.Clasificar(errores));

    [Fact]
    public void Entiende_el_error_de_gallery_dl_tal_como_llega()
    {
        string json = """
            [
              [-1, {
                "error": "AbortExtraction",
                "message": "\"You've been blocked by network security.\""
              }]
            ]
            """;
        var a = LectorAnalisis.Leer("gallery-dl", new Salida(1, json, ""));
        Assert.Equal(Fallo.RequiereSesion, a.Fallo);
        Assert.Contains("blocked by network security", a.Detalle);
    }

    [Fact]
    public void Un_carrusel_mixto_pide_fotos_y_videos_por_separado()
    {
        string json = """
            {"title":"Mixto","entries":[
              {"playlist_index":1,"formats":[],"thumbnails":[{"url":"a"}]},
              {"playlist_index":2,"formats":[{"vcodec":"h264","acodec":"aac","height":1920,"width":1080}],"thumbnails":[{"url":"b"}]},
              {"playlist_index":3,"thumbnails":[{"url":"c"}]}]}
            """;
        var a = LectorAnalisis.Leer("yt-dlp-fotos", new Salida(0, json, ""));
        Assert.Equal([1, 3], a.SoloFotos);
        Assert.Equal(1080, Assert.Single(a.Calidades).Alto);
        var pasos = new Argumentos(new Ubicaciones(@"C:\m", @"C:\d")).Descargar(a, new Uri("https://e.com/p"), new Opciones(), @"C:\t");
        Assert.Equal(["--skip-download", "--write-thumbnail", "-I", "1,3", "--", "https://e.com/p"], pasos[0].TakeLast(6));
        Assert.Equal(["-I", "2", "--", "https://e.com/p"], pasos[1].TakeLast(4));
        Assert.Contains("--remux-video", pasos[1]);
        Assert.DoesNotContain("--skip-download", pasos[1]);
    }

    [Theory]
    [InlineData("https://www.reddit.com/r/aww/comments/90bu6w/titulo/", "90bu6w")]
    [InlineData("https://www.reddit.com/gallery/hrrh23", "hrrh23")]
    [InlineData("https://redd.it/90bu6w", "90bu6w")]
    [InlineData("https://www.reddit.com/r/aww/", null)]
    [InlineData("https://www.reddit.com/user/alguien", null)]
    public void Reddit_reconoce_la_publicacion(string enlace, string? id) => Assert.Equal(id, LectorReddit.LeerId(new Uri(enlace)));

    [Fact]
    public void Reddit_saca_las_fotos_originales_en_orden_y_sin_repetir()
    {
        var p = LectorReddit.LeerPagina("""
            <x permalink="https://www.reddit.com/r/a/comments/1/t/">
            <img src="https://preview.redd.it/un-titulo-v0-bbb222.jpg?width=320&amp;s=1"><img src="https://preview.redd.it/un-titulo-v0-bbb222.jpg?width=640&amp;s=2">
            <img src="https://i.redd.it/aaa111.png"><img src="https://styles.redditmedia.com/icono.png"><img src="https://external-preview.redd.it/otra-v0-ccc.jpg">
            """);
        Assert.Null(p.Video);
        Assert.Equal(["https://i.redd.it/bbb222.jpg", "https://i.redd.it/aaa111.png"], p.Imagenes.Select(u => u.AbsoluteUri));
    }

    [Fact]
    public void Reddit_prefiere_el_video_a_su_portada()
    {
        var p = LectorReddit.LeerPagina("""<shreddit-player a="1" src="https://v.redd.it/abc/HLSPlaylist.m3u8?f=hd&amp;a=1"><img src="https://preview.redd.it/x-v0-abc.png">""");
        Assert.Equal("https://v.redd.it/abc/HLSPlaylist.m3u8?f=hd&a=1", p.Video!.AbsoluteUri);
        Assert.Empty(p.Imagenes);
    }
}
