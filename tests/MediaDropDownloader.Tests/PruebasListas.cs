using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Listas, perfiles, historias y directos.</summary>
public sealed class PruebasListas : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();

    static async Task Hasta(Func<bool> listo, string que = "")
    {
        for (int i = 0; i < 200 && !listo(); i++) await Task.Delay(50);
        Assert.True(listo(), que);
    }

    async Task<ModeloDescargar> Pantalla(string caso)
    {
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/" + caso);
        await m.Lanzar();
        return m;
    }

    static Analisis Galeria(string json, int desde = 1) => LectorAnalisis.Leer("gallery-dl", new Salida(0, json, ""), desde);

    // ---------- Leer ----------

    [Fact]
    public async Task Una_lista_se_abre_sola_y_se_carga_por_paginas()
    {
        var m = await Pantalla("lista");
        var l = m.ListaAbierta!;
        Assert.Equal((30, true, "Mi lista"), (l.Piezas.Count, l.HayMas, l.Titulo));
        Assert.Contains("30 publicaciones de 45", l.Subtitulo);
        await l.Cargar();
        Assert.Equal((45, false), (l.Piezas.Count, l.HayMas));
        Assert.Equal(Enumerable.Range(1, 45), l.Piezas.Select(p => p.E.Numero));
        Assert.Contains("\t-I\t1:30\t", banco.Llamadas()[0]);
        Assert.Contains("\t-I\t31:60\t", banco.Llamadas()[1]);
    }

    [Fact]
    public async Task Un_canal_ensena_sus_apartados()
    {
        var l = (await Pantalla("canal")).ListaAbierta!;
        Assert.Equal(["Vídeos", "Directos"], l.Secciones.Select(s => s.ToString())); // Es lo que lee el lector de pantalla.
        Assert.Equal(30, l.Piezas.Count);
        l.Seccion = l.Secciones[1];
        await Hasta(() => l.Piezas.Count == 3);
        Assert.Equal(("Canal", false), (l.Titulo, l.HayMas));
    }

    [Fact]
    public async Task Un_perfil_de_fotos_se_sigue_y_se_descarga_junto_si_no_tiene_enlaces()
    {
        var m = await Pantalla("perfil");
        var l = m.ListaAbierta!;
        Assert.Equal((30, "Autora"), (l.Piezas.Count, l.Titulo));
        await l.Cargar();
        Assert.Equal((40, false), (l.Piezas.Count, l.HayMas));
        l.Piezas[0].Elegida = l.Piezas[34].Elegida = true;
        l.Descargar.Execute(null);
        var t = Assert.Single(m.Tarjetas);
        await Hasta(() => t.Terminada, t.QueHaPasado);
        Assert.Contains("\t--post-range\t1,35\t", banco.Llamadas()[^1]);
        Assert.EndsWith("https://falso.test/publicaciones", banco.Llamadas()[^1]);
    }

    [Fact]
    public void Las_publicaciones_de_X_e_Instagram_llevan_su_enlace_y_su_fecha()
    {
        var a = Galeria("""
            [[2,{}],[3,"https://pbs.twimg.com/media/A?format=jpg&name=orig",{"category":"twitter","tweet_id":1234567890123456789,"author":{"name":"nasa","nick":"NASA"},"content":"Dos fotos","extension":"jpg","date":"2026-12-01 23:30:00"}],
             [3,"https://a.es/2.jpg",{"category":"twitter","extension":"jpg"}],
             [2,{}],[3,"https://a.es/3.mp4",{"category":"instagram","post_shortcode":"AbC","extension":"mp4"}]]
            """);
        Assert.True(a.EsLista);
        Assert.Equal((ClaseElemento.Carrusel, 2, "https://x.com/nasa/status/1234567890123456789", new DateOnly(2026, 12, 2 - (TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 1)).TotalMinutes >= 30 ? 0 : 1))),
            (a.Contenido[0].Clase, a.Contenido[0].Archivos, a.Contenido[0].Enlace!.AbsoluteUri, a.Contenido[0].Fecha!.Value));
        Assert.Equal((ClaseElemento.Video, "https://www.instagram.com/p/AbC/"), (a.Contenido[1].Clase, a.Contenido[1].Enlace!.AbsoluteUri));
    }

    static string Archivos(int n, string extra = "") => "[[2,{}]," + string.Join(",", Enumerable.Range(1, n).Select(i => $$"""[3,"https://a.es/{{i}}.jpg",{"extension":"jpg"{{extra}}}]""")) + "]";

    [Fact]
    public void Un_carrusel_no_es_una_lista_pero_un_album_y_las_historias_si()
    {
        Assert.False(Galeria(Archivos(20)).EsLista);
        var album = Galeria(Archivos(60));
        Assert.Equal((true, true, 60), (album.EsLista, album.PorArchivos, album.Contenido.Count));
        Assert.All(album.Contenido, e => Assert.Null(e.Enlace));
        var historias = Galeria(Archivos(3, ",\"subcategory\":\"stories\""));
        Assert.Equal((true, true, 3, false), (historias.EsLista, historias.PorArchivos, historias.Contenido.Count, historias.HayMas));
        var texto = Galeria("""[[2,{}],[2,{}],[3,"https://a.es/1.jpg",{"extension":"jpg"}],[2,{}],[3,"https://a.es/2.jpg",{"extension":"jpg"}]]""");
        Assert.Equal([2, 3], texto.Contenido.Select(e => e.Numero)); // La primera era solo texto.
        var mas = Galeria(Archivos(1), 31);
        Assert.Equal((true, 31), (mas.EsLista, mas.Contenido[0].Numero)); // La última página de un perfil puede traer una sola.
    }

    [Fact]
    public async Task Sin_sesion_Instagram_dice_que_la_cuenta_no_existe_y_no_es_verdad()
    {
        Assert.Equal(["gallery-dl"], Redes.Identificar(new("https://www.instagram.com/stories/nasa/")).Motores);
        Assert.Equal(["gallery-dl"], Redes.Identificar(new("https://www.instagram.com/nasa/")).Motores);
        Assert.Equal("yt-dlp", Redes.Identificar(new("https://www.instagram.com/p/AbC/")).Motores[0]);
        Assert.Equal("yt-dlp", Redes.Identificar(new("https://x.com/nasa/status/1")).Motores[0]);
        Assert.Equal(Fallo.RequiereSesion, (await banco.Motores.Buscar(new("https://falso.test/sin-cuenta"))).Mejor.Fallo);
        Assert.Equal(Fallo.SinEmitir, Fallos.Clasificar("ERROR: [youtube] x: This live event will begin in 3 days."));
        Assert.Equal(Fallo.SinEmitir, Fallos.Clasificar("ERROR: [twitch:stream] nasa: The channel is not currently live"));
    }

    // ---------- Elegir y descargar ----------

    [Fact]
    public async Task Filtra_por_fecha_y_selecciona_solo_lo_que_se_ve()
    {
        var l = (await Pantalla("lista")).ListaAbierta!;
        Assert.False(l.HayElegidas);
        Assert.False(l.HayFiltros); // Todo son vídeos, salvo la otra lista, que no se filtra.
        l.Desde = "ayer";
        Assert.NotEqual("", l.ErrorFecha);
        var limite = l.Piezas[9].E.Fecha!.Value;
        l.Desde = limite.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(("", 10), (l.ErrorFecha, l.Piezas.Count(p => p.Visible)));
        l.Todas.Execute(null);
        // De las diez no cuentan un directo, uno sin empezar y otra lista.
        Assert.Equal("7 publicaciones seleccionadas", l.Resumen);
        l.Desde = "";
        l.Piezas[20].Elegida = true;
        Assert.Equal("8 publicaciones seleccionadas", l.Resumen);
        l.Ninguna.Execute(null);
        Assert.False(l.HayElegidas);
    }

    [Fact]
    public async Task Descarga_lo_elegido_y_la_proxima_vez_lo_salta()
    {
        var m = await Pantalla("lista");
        var l = m.ListaAbierta!;
        l.Piezas[0].Elegida = l.Piezas[1].Elegida = l.Piezas[6].Elegida = true;
        l.Descargar.Execute(null);
        Assert.Null(m.ListaAbierta);
        Assert.Equal(3, m.Tarjetas.Count);
        await Hasta(() => m.Tarjetas.All(t => t.Terminada), string.Join(" / ", m.Tarjetas.Select(t => t.Texto + t.QueHaPasado)));
        await Hasta(() => !m.Cola.HayActivas);
        Assert.Equal(3, banco.Servicios.Historial.Buscar().Count);
        await m.Lanzar();
        l = m.ListaAbierta!;
        Assert.Equal([1, 2, 7], l.Piezas.Where(p => p.Tengo).Select(p => p.E.Numero));
        l.Todas.Execute(null);
        Assert.Equal("24 publicaciones seleccionadas", l.Resumen); // 30, menos esas 3, el directo, el que no ha empezado y la otra lista.
    }

    [Fact]
    public async Task Otra_lista_o_un_directo_se_abren_en_vez_de_marcarse()
    {
        var m = await Pantalla("lista");
        var l = m.ListaAbierta!;
        l.Piezas[4].Elegida = true;
        await Hasta(() => m.ListaAbierta is null && m.Actual?.SePuede == true);
        Assert.Equal("https://falso.test/ok/5", m.Texto);
        Assert.False(l.Piezas[4].Elegida);
    }

    [Fact]
    public async Task Si_la_red_pide_parar_el_resto_queda_en_pausa()
    {
        var m = await Pantalla("lista429");
        foreach (var p in m.ListaAbierta!.Piezas.Skip(5).Take(8)) p.Elegida = true;
        m.ListaAbierta.Descargar.Execute(null);
        await Hasta(() => m.Tarjetas.All(t => t.Fallida || t.EnPausa));
        Assert.InRange(m.Tarjetas.Count(t => t.Fallida), 1, 2); // Las que ya estaban en marcha.
        Assert.InRange(banco.Llamadas().Length, 2, 3);
    }

    [Fact]
    public async Task Entre_dos_peticiones_a_la_misma_red_hay_una_pausa()
    {
        var f = new FrenoRedes(pausa: TimeSpan.FromMilliseconds(200));
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        await f.Turno("A", default);
        await f.Turno("B", default);
        Assert.True(reloj.ElapsedMilliseconds < 150);
        await f.Turno("A", default);
        Assert.True(reloj.ElapsedMilliseconds >= 180);
    }

    // ---------- Directos ----------

    [Theory]
    [InlineData(false, true, "rehecho:grabado")]
    [InlineData(true, true, "rehecho:imagen+sonido")]
    [InlineData(false, false, "grabado")] // Sin FFmpeg se entrega lo grabado tal cual: no se puede repetir.
    public async Task Al_parar_un_directo_se_guarda_lo_que_lleva(bool principio, bool ffmpeg, string contenido)
    {
        if (ffmpeg) banco.PonerFfmpeg();
        var cola = new Cola(banco.Motores);
        var e = cola.Anadir(await banco.Buscar("directo"), new() { DesdeElPrincipio = principio }, banco.Destino);
        cola.Arrancar();
        await Hasta(() => e.Avance is { Etapa: Etapa.Grabando, Bytes: > 0 });
        cola.Pausar(e); // Un directo no se pausa.
        Assert.True(e.Grabando);
        cola.Parar(e);
        await Hasta(() => e.Estado == EstadoCola.Terminada, e.Resultado?.ToString() ?? "");
        string f = Assert.Single(e.Resultado!.Archivos);
        Assert.Equal((contenido, ffmpeg ? ".mp4" : ".ts"), (File.ReadAllText(f), Path.GetExtension(f)));
        Assert.Single(Directory.EnumerateFileSystemEntries(banco.Destino));
    }

    [Fact]
    public void Quita_el_ultimo_fotograma_que_queda_a_medias()
    {
        static byte[] Paquete(byte marca, params byte[] datos) { var p = new byte[188]; p[0] = 0x47; p[1] = marca; p[3] = 0x10; datos.CopyTo(p, 4); return p; }
        byte[] video = [0, 0, 1, 0xE0], sonido = [0, 0, 1, 0xC0];
        Directory.CreateDirectory(banco.Datos);
        string f = Path.Combine(banco.Datos, "x.ts");
        File.WriteAllBytes(f, [.. Paquete(0x40, video), .. Paquete(0), .. Paquete(0x40, sonido), .. Paquete(0x40, video), .. Paquete(0), 0x47, 1, 2]);
        DescargaActiva.QuitarUltimoFotograma(f);
        Assert.Equal(3 * 188, new FileInfo(f).Length);
        File.WriteAllText(f, "otra cosa");
        DescargaActiva.QuitarUltimoFotograma(f);
        Assert.Equal("otra cosa", File.ReadAllText(f));
    }

    [Fact]
    public async Task Cerrar_guarda_el_directo_que_no_quita_sitio_a_las_demas()
    {
        banco.PonerFfmpeg();
        var cola = new Cola(banco.Motores, 1);
        var d = cola.Anadir(await banco.Buscar("directo"), new(), banco.Destino);
        var otra = cola.Anadir(await banco.Buscar("ok"), new(), banco.Destino);
        cola.Arrancar();
        await Hasta(() => otra.Estado == EstadoCola.Terminada && d.Avance is { Bytes: > 0 });
        Assert.True(cola.HayGrabaciones);
        await cola.Cerrar();
        Assert.Equal((EstadoCola.Terminada, false), (d.Estado, cola.HayActivas));
        Assert.Equal(2, Directory.EnumerateFileSystemEntries(banco.Destino).Count());
    }

    [Fact]
    public async Task La_ficha_de_un_directo_ofrece_grabar()
    {
        banco.PonerFfmpeg();
        var m = await Pantalla("directo");
        Assert.Equal(("Grabar", true, false, false), (m.TextoDescargar, m.Actual!.SePuede, m.Actual.VerFormatos, m.Actual.VerInicios));
        Assert.False(m.Actual.Tipos[1].Disponible);
        m.Descargar.Execute(null);
        var t = m.Tarjetas[0];
        await Hasta(() => t.Texto.Contains("Grabando"), t.Texto);
        Assert.Equal((true, false, ""), (t.SePuedeParar, t.SePuedePausar, m.TextoPausarTodo));
        t.Parar.Execute(null);
        await Hasta(() => t.Terminada && !m.Cola.HayActivas);
        Assert.StartsWith("Directo", banco.Servicios.Historial.Buscar()[0].Detalle);
    }
}
