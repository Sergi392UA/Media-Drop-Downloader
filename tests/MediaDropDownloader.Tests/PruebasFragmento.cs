using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Elegir un fragmento viéndolo: las horas, lo que se pide y la copia pequeña.</summary>
public sealed class PruebasFragmento : IDisposable
{
    readonly BancoDePruebas banco = new();
    public PruebasFragmento() => ModeloFragmento.ConSonido = false;
    public void Dispose() => banco.Dispose();

    /// <summary>El motor simulado deja un archivo que no es un vídeo, así que la vista previa siempre falla.</summary>
    async Task<(ModeloDescargar M, ModeloFragmento T)> Abrir(string caso = "ok")
    {
        var m = new ModeloDescargar(banco.Servicios, () => "");
        await m.BuscarEnlace("https://falso.test/" + caso);
        m.ElegirFragmento.Execute(null);
        var t = m.FragmentoAbierto!;
        await Hasta(() => !t.Preparando);
        return (m, t);
    }
    static async Task Hasta(Func<bool> que) { for (int i = 0; i < 400 && !que(); i++) await Task.Delay(25); Assert.True(que()); }
    static string[] Trozos(IEnumerable<string> llamadas) => [.. llamadas.Select(l => l.Split('\t')).Where(l => l.Contains("--download-sections")).Select(l => l[Array.IndexOf(l, "--download-sections") + 1]).Order()];

    [Fact]
    public async Task Sin_vista_previa_todo_lo_demas_funciona()
    {
        var (m, t) = await Abrir();
        Assert.True(t.Fallida && !t.Lista && m.HayAbierta);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp"), ".mdd-*"));
        Assert.Equal((0, 10, "0:00", "0:10"), (t.Inicio, t.Fin, t.F.Desde, t.F.Hasta));

        t.F.Desde = "0:02,5";
        t.F.Hasta = "7";
        Assert.Equal((2.5, 7), (t.Inicio, t.Fin));
        t.Fin = 8.04;
        Assert.Equal("0:08", t.F.Hasta);
        t.Descargar.Execute(null);
        Assert.False(m.HayAbierta);
        await Hasta(() => m.Tarjetas is [{ Terminada: true }]);
        Assert.Equal(["*2.5-8"], Trozos(banco.Llamadas()));
        Assert.Contains("de 0:02,5 a 0:08", m.Tarjetas[0].Linea + Ficha.Describir(m.Tarjetas[0].E.Busqueda, m.Tarjetas[0].E.Opciones));
    }

    [Fact]
    public async Task Lo_mal_escrito_no_mueve_los_tiradores_ni_deja_descargar()
    {
        var (m, t) = await Abrir();
        t.F.Desde = "0:03";
        foreach (string mal in new[] { "", "x", "0:02", "99:00" })
        {
            t.F.Hasta = mal;
            Assert.Equal((3, 10), (t.Inicio, t.Fin));
            Assert.False(t.SePuede);
            t.Descargar.Execute(null);
            t.Otro.Execute(null);
            Assert.True(m.ColaVacia && !t.HayOtros);
        }
        // Un tirador vuelve a escribir la casilla.
        t.Fin = 9;
        Assert.True(t.SePuede);
        Assert.Equal("0:09", t.F.Hasta);
    }

    [Fact]
    public async Task El_inicio_y_el_final_son_donde_se_esta_viendo()
    {
        var (_, t) = await Abrir();
        t.Posicion = 3; t.InicioAqui.Execute(null);
        t.Posicion = 6; t.FinAqui.Execute(null);
        Assert.Equal((3, 6), (t.Inicio, t.Fin));
        // Más allá del final: empieza ahí y el final se va al del vídeo, en vez de no hacer nada.
        t.Posicion = 8; t.InicioAqui.Execute(null);
        Assert.Equal((8, 10), (t.Inicio, t.Fin));
        t.Posicion = 2; t.FinAqui.Execute(null);
        Assert.Equal((0, 2), (t.Inicio, t.Fin));
        // Los tiradores no se cruzan ni se salen.
        t.Inicio = 50; Assert.Equal((1, 2), (t.Inicio, t.Fin));
        t.Fin = -5; Assert.Equal((1, 2), (t.Inicio, t.Fin));
        t.Fin = 500; Assert.Equal(10, t.Fin);
    }

    [Fact]
    public async Task Varios_fragmentos_son_varias_descargas()
    {
        var (m, t) = await Abrir();
        (t.Fin, t.Inicio) = (3, 1);
        t.Otro.Execute(null);
        Assert.Equal((3, 5, "Descargar 2 fragmentos"), (t.Inicio, t.Fin, t.TextoDescargar));
        t.Otro.Execute(null);
        t.Otros[1].Quitar.Execute(null);
        Assert.Equal((5, 7, "De 0:01 a 0:03"), (t.Inicio, t.Fin, Assert.Single(t.Otros).Texto));
        t.Descargar.Execute(null);
        await Hasta(() => m.Tarjetas.Count == 2 && m.Tarjetas.All(x => x.Terminada));
        Assert.Equal(["*1-3", "*5-7"], Trozos(banco.Llamadas()));
        Assert.Equal(2, m.Tarjetas.SelectMany(x => x.E.Resultado!.Archivos).Distinct().Count(File.Exists));
    }

    [Fact]
    public async Task Entero_y_solo_el_audio()
    {
        var (m, t) = await Abrir();
        t.Inicio = 4;
        Assert.Contains(t.Formatos, f => f.Nombre == "Solo el audio, en FLAC");
        t.Formato = t.Formatos.First(f => f.Nombre == "Solo el audio, en MP3");
        Assert.Equal((TipoDescarga.Audio, "Máxima"), (t.F.Opciones().Tipo, t.Calidad));
        t.Calidad = "192 kbps";
        Assert.Equal(192, t.F.Opciones().Kbps);
        t.Entero.Execute(null);
        await Hasta(() => m.Tarjetas is [{ Terminada: true }]);
        Assert.Empty(Trozos(banco.Llamadas()));
        Assert.True(!m.HayAbierta && !m.Actual!.SoloFragmento);
    }

    [Fact]
    public async Task Volver_conserva_lo_elegido_y_buscar_otra_cosa_lo_cierra()
    {
        var (m, t) = await Abrir();
        t.Inicio = 4;
        t.Volver.Execute(null);
        Assert.False(m.HayAbierta);
        Assert.Equal((true, "0:04"), (m.Actual!.SoloFragmento, m.Actual.Desde));
        m.ElegirFragmento.Execute(null);
        Assert.Same(t, m.FragmentoAbierto);
        await m.BuscarEnlace("https://falso.test/ok/2");
        Assert.True(m.FragmentoAbierto is null && m.Actual!.Trozo is null);
        await m.VistasBorradas;
    }

    [Fact]
    public async Task La_copia_se_pide_pequena_con_la_misma_sesion_y_sin_insistir_si_la_red_frena()
    {
        Assert.Equal((360, 240, 144), (VistaPrevia.AltoPara(600), VistaPrevia.AltoPara(3000), VistaPrevia.AltoPara(9000)));
        var b = await banco.Buscar("ok");
        string cookies = Path.Combine(banco.Datos, "mias.txt");
        File.WriteAllText(cookies, "# Netscape HTTP Cookie File\n.falso.test\tTRUE\t/\tTRUE\t0\tsesion\tx\n");
        var (v, fallo, _) = await VistaPrevia.Preparar(banco.Motores, b, 1048576);
        Assert.True(v is null && fallo == Fallo.SinContenido);
        string[] l = banco.Llamadas()[^1].Split('\t');
        Assert.Equal(("res:360,+size,+br", "1048576"), (l[Array.IndexOf(l, "-S") + 1], l[Array.IndexOf(l, "-r") + 1]));
        Assert.DoesNotContain("--cookies", l);
        // Con la sesión que ha aceptado el usuario, y siempre en una copia que se borra.
        await VistaPrevia.Preparar(banco.Motores, b with { Sesion = new(cookies, null) });
        l = banco.Llamadas()[^1].Split('\t');
        Assert.NotEqual(cookies, l[Array.IndexOf(l, "--cookies") + 1]);
        Assert.False(File.Exists(l[Array.IndexOf(l, "--cookies") + 1]));

        int antes = banco.Llamadas().Length;
        banco.Motores.Freno.Anotar(b.Red.Nombre, Fallo.DemasiadasPeticiones);
        Assert.Equal(Fallo.DemasiadasPeticiones, (await VistaPrevia.Preparar(banco.Motores, b)).Fallo);
        Assert.Equal(antes, banco.Llamadas().Length);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp"), ".mdd-*"));
    }

    [Theory, InlineData(0), InlineData(59.96), InlineData(195.4), InlineData(3723), InlineData(3599.9)]
    public void La_hora_escrita_se_vuelve_a_leer_igual(double s) =>
        Assert.Equal(Math.Round(s, 1), Textos.LeerHora(Textos.HoraExacta(s))!.Value.TotalSeconds, 3);

    [Theory, InlineData("rechazo", Fallo.Ninguno, 2), InlineData("rechazado", Fallo.Desconocido, 2), InlineData("ok", Fallo.Ninguno, 1)]
    public async Task Si_la_red_rechaza_la_direccion_que_ha_dado_se_pide_una_sola_vez_mas(string caso, Fallo fallo, int veces)
    {
        var b = await banco.Buscar(caso);
        int antes = banco.Llamadas().Length;
        using var d = banco.Motores.Preparar(b, new(), banco.Destino);
        var r = await d.Continuar(null, default);
        Assert.Equal((fallo, veces), (r.Fallo, banco.Llamadas().Length - antes));
        Assert.Equal(fallo == Fallo.Ninguno ? 1 : 0, r.Archivos.Count);
    }

    [Theory, InlineData("ERROR: unable to download video data: HTTP Error 403: Forbidden", true), InlineData("ERROR: [x] 1: HTTP Error 403: Forbidden. Sign in to continue", false),
     InlineData("ERROR: HTTP Error 429: Too Many Requests", false), InlineData("ERROR: HTTP Error 404: Not Found", false)]
    public void Solo_se_insiste_cuando_no_piden_sesion_ni_que_se_espere(string error, bool si) => Assert.Equal(si, Fallos.DireccionRechazada(error));

    // ---------- Con el FFmpeg de verdad ----------

    /// <summary>Tres segundos de rojo, tres de verde y cuatro de azul, con un pitido; o solo el pitido.</summary>
    static async Task<(VistaPrevia V, Motores M, string Raiz)> Copia(string medidas, bool imagen = true)
    {
        string raiz = Directory.CreateTempSubdirectory("vista ñ 100% ").FullName;
        var m = new Motores(new Ubicaciones(ConFfmpegAttribute.Bin!, raiz));
        var tmp = new CarpetaTemporal(raiz);
        string[] que = imagen
            ? [.. new[] { "red:d=3", "lime:d=3", "blue:d=4" }.SelectMany(c => new[] { "-f", "lavfi", "-i", $"color={c}:s={medidas}:r=25" }), "-f", "lavfi", "-i", "sine=440:d=10", "-filter_complex", "[0][1][2]concat=n=3[v]", "-map", "[v]", "-map", "3:a", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", Path.Combine(tmp.Ruta, "0.mkv")]
            : ["-f", "lavfi", "-i", "sine=440:d=10", Path.Combine(tmp.Ruta, "0.mp3")];
        var s = await m.Ejecutor.Lanzar(m.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", .. que]);
        Assert.True(s.Codigo == 0, s.Errores);
        return ((await VistaPrevia.Abrir(m, tmp))!, m, raiz);
    }
    /// <summary>Solo puede quedar la carpeta tmp, vacía.</summary>
    static void NadaEn(string raiz)
    {
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(raiz, "*", SearchOption.AllDirectories), f => f != Path.Combine(raiz, "tmp"));
        Directory.Delete(raiz, true);
    }
    static string Color(byte[] b, int x = 320, int y = 180) { int i = (y * VistaPrevia.Ancho + x) * 4; return b[i + 3] < 128 ? "nada" : b[i + 2] > 180 ? "rojo" : b[i + 1] > 180 ? "verde" : b[i] > 180 ? "azul" : "otro"; }

    [ConFfmpeg, InlineData("640x360", true), InlineData("240x426", false)]
    public async Task La_imagen_es_la_del_segundo_pedido(string medidas, bool llena)
    {
        var (v, m, raiz) = await Copia(medidas);
        Assert.True(v is { HayImagen: true, HaySonido: true } && Math.Abs(v.Segundos - 10) < 0.2);
        foreach (var (s, color) in new[] { (0.0, "rojo"), (2.9, "rojo"), (3.1, "verde"), (6.1, "azul"), (10, "azul"), (99, "azul") }) Assert.Equal((s, color), (s, Color((await v.Imagen(s))!)));
        Assert.Equal(llena ? "rojo" : "nada", Color((await v.Imagen(1))!, 5));
        var tira = await v.Tira();
        Assert.Equal("PNG", System.Text.Encoding.ASCII.GetString(tira!, 1, 3));
        v.Dispose();
        await v.Borrada;
        await m.Cerrar();
        NadaEn(raiz);
    }

    [ConFfmpeg, InlineData(true), InlineData(false)]
    public async Task Reproduce_a_su_hora_y_se_para_donde_se_le_dice(bool imagen)
    {
        var (v, m, raiz) = await Copia("640x360", imagen);
        Assert.NotNull(await v.Tira()); // Con solo sonido, el dibujo de las ondas.
        var r = new Reproductor(v, conSonido: false);
        var vistos = new List<(double, string)>();
        r.AlPintar += b => { lock (vistos) vistos.Add((r.Posicion, Color(b))); };
        r.Ir(2.2);
        if (imagen) await Hasta(() => vistos.Count == 1);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        r.Tocar(3.8);
        Assert.True(r.Sonando);
        await Hasta(() => !r.Sonando);
        Assert.Equal(3.8, r.Posicion, 3);
        Assert.InRange(reloj.Elapsed.TotalSeconds, 1.55, 8);
        if (imagen)
        {
            Assert.True(vistos.Count > 10);
            Assert.All(vistos, x => Assert.True(Math.Abs(x.Item1 - 3) < 0.12 || x.Item2 == (x.Item1 < 3 ? "rojo" : "verde"), $"{x}"));
        }
        // En marcha se puede soltar todo de golpe, como al cerrar la aplicación.
        r.Tocar(10);
        await Task.Delay(300);
        r.Dispose();
        await r.Borrada;
        Assert.False(r.Sonando);
        await m.Cerrar();
        NadaEn(raiz);
    }
}
