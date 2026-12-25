using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>La cola se guarda, se recupera al volver a abrir, y una lista ocupa una sola tarjeta.</summary>
[Collection("De una en una")]
public sealed class PruebasRecuperar : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();
    Historial H => banco.Servicios.Historial;
    /// <summary>Cada red tiene su subcarpeta.</summary>
    string Carpeta => Path.Combine(banco.Destino, "falso.test");

    static async Task Hasta(Func<bool> listo, string que = "")
    {
        for (int i = 0; i < 200 && !listo(); i++) await Task.Delay(50);
        Assert.True(listo(), que);
    }

    /// <summary>Los números de lo que hay apuntado, y si ya está hecho.</summary>
    (long Id, bool Hecho, string Datos)[] Apuntado()
    {
        using var db = new Sqlite(Path.Combine(banco.Datos, "history.db"));
        return [.. db.Pedir("SELECT id, hecho, datos FROM pendientes ORDER BY id", l => (l.Numero(0), l.Numero(1) != 0, l.Texto(2)!))];
    }

    async Task<ModeloDescargar> Pedir(string caso, params int[] cuales)
    {
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/" + caso);
        m.Cola.Detenida = true;
        await m.Lanzar();
        if (cuales.Length == 0) { m.Descargar.Execute(null); return m; }
        foreach (var p in m.ListaAbierta!.Piezas) p.Elegida = cuales.Contains(p.E.Numero);
        m.ListaAbierta.Descargar.Execute(null);
        return m;
    }

    ModeloDescargar Reabrir()
    {
        var m = new ModeloDescargar(banco.Reabrir(), () => "");
        m.Recuperar();
        return m;
    }

    [Fact]
    public async Task Una_lista_a_medias_ocupa_una_tarjeta_y_sigue_por_donde_iba()
    {
        var m = await Pedir("lista", 1, 2, 6, 7);
        var l = Assert.IsType<TarjetaLista>(Assert.Single(m.Filas));
        Assert.Equal((4, 0, 4, "Mi lista"), (l.Total, l.Hechas, l.Quedan, l.Titulo));
        Assert.Equal(4, Apuntado().Length);
        foreach (var t in m.Tarjetas.Skip(1)) m.Cola.Pausar(t.E);
        m.Cola.Detenida = false;
        await Hasta(() => l.Hechas == 1);
        Assert.Equal((1, 4), (Apuntado().Count(f => f.Hecho), Apuntado().Length));
        await m.Cola.Cerrar();

        m = Reabrir();
        l = Assert.IsType<TarjetaLista>(Assert.Single(m.Filas));
        Assert.True(m.Preguntando && !m.SinNada && l.TodoEnPausa);
        Assert.Equal((4, 1, 3), (l.Total, l.Hechas, l.Quedan));
        Assert.Equal(("1 de 4", "1 de 4 publicaciones. En pausa"), (l.CuentaAntes, l.Texto));
        Assert.EndsWith(". Quedan 3 publicaciones", l.DatoAntes);
        // Se despliega en el orden de la lista, con lo que ya estaba.
        Assert.IsType<HechaAntes>(l.Filas[0]);
        Assert.Equal([2, 6, 7], l.Filas.OfType<TarjetaCola>().Select(t => t.Numero));
        Assert.False(m.Cola.SeCortaria); // Cerrar ahora no pierde nada: no hace falta preguntar.

        m.ContinuarRecuperadas.Execute(null);
        Assert.False(m.Preguntando);
        await Hasta(() => l.Terminada, l.Texto + l.QueHaPasado);
        var c = Assert.Single(H.Colecciones());
        Assert.Equal((4, 0), (c.Cuantas, c.Faltan));
        Assert.Equal([1, 2, 6, 7], H.DeColeccion(c.Id).Select(e => e.Posicion));
        Assert.Equal("Guardado, 4 publicaciones", l.Texto);
        Assert.Empty(Apuntado());
        Assert.Empty(Reabrir().Filas);
    }

    [Fact]
    public async Task Tras_un_cierre_brusco_se_recupera_y_no_quedan_carpetas_temporales()
    {
        var m = await Pedir("ok/1");
        long id = Assert.Single(Apuntado()).Id;
        // Lo que deja un corte de luz: la carpeta a medias, la señal de la ventana y ninguna despedida.
        string resto = Directory.CreateDirectory(Path.Combine(Carpeta, ".mdd-aaaaaaaaaaaa")).FullName, senal = Path.Combine(banco.Datos, "tmp", "queue-otra.open");
        File.WriteAllText(Path.Combine(resto, ".en-uso"), "");
        File.WriteAllText(Path.Combine(resto, "0.mp4.part"), "medio");
        File.WriteAllText(senal, "");

        m = Reabrir();
        await m.LimpiezaDeRestos;
        Assert.False(Directory.Exists(resto) || File.Exists(senal));
        var t = Assert.IsType<TarjetaCola>(Assert.Single(m.Filas));
        Assert.Equal((EstadoCola.Pausada, "Sin empezar", id), (t.E.Estado, t.CuentaAntes, Assert.Single(Apuntado()).Id));
        // Dejarlo en pausa: se vuelve a preguntar la próxima vez.
        m.PausarRecuperadas.Execute(null);
        Assert.True(m.SinNada && t.EnPausa);
        m = Reabrir();
        Assert.True(m.Preguntando);
        m.Filas[0].Continuar.Execute(null); // También desde su tarjeta.
        await Hasta(() => !m.Cola.HayActivas);
        Assert.False(m.Preguntando);
        Assert.Single(H.Buscar());
        Assert.Empty(Apuntado());
        Assert.Empty(Directory.GetDirectories(Carpeta));
    }

    [Fact]
    public async Task Lo_que_ya_habia_empezado_empieza_de_nuevo()
    {
        var m = await Pedir("lento");
        m.Cola.Detenida = false;
        await Hasta(() => m.Tarjetas[0].E.Avance != null && Apuntado()[0].Datos.Contains("\"Empezado\":true"));
        Assert.True(m.Cola.SeCortaria);
        await m.Cola.Cerrar();
        Assert.Empty(Directory.EnumerateFileSystemEntries(Carpeta));
        m = Reabrir();
        Assert.Equal("Empieza de nuevo", m.Tarjetas[0].CuentaAntes);
        m.ContinuarRecuperadas.Execute(null);
        // El motor simulado solo termina si encuentra lo que él mismo dejó a medias: aquí no hay nada, así que vuelve a pararse a la mitad.
        await Hasta(() => m.Tarjetas[0].E.Avance != null);
        m.Tarjetas[0].Pausar.Execute(null);
        m.Tarjetas[0].Continuar.Execute(null);
        await Hasta(() => m.Tarjetas[0].Terminada);
        Assert.Equal("mitad+resto", File.ReadAllText(Assert.Single(Directory.GetFiles(Carpeta))));
    }

    [Fact]
    public async Task Descartar_vacia_la_cola_y_la_coleccion_sabe_lo_que_falta()
    {
        await Pedir("lista", 1, 2, 6);
        var m = Reabrir();
        m.DescartarRecuperadas.Execute(null);
        Assert.Equal((0, 0, false), (m.Filas.Count, m.Tarjetas.Count, m.Preguntando));
        Assert.Empty(Apuntado());
        Assert.Empty(banco.Servicios.EnCola);
        var c = Assert.Single(H.Colecciones());
        Assert.Equal(3, c.Faltan);
        // Y se puede volver a pedir desde ella, también en una sola tarjeta.
        m.PedirLoQueFalta(c);
        var l = Assert.IsType<TarjetaLista>(Assert.Single(m.Filas));
        await Hasta(() => l.Terminada, l.Texto + l.QueHaPasado);
        Assert.Equal((3, 0), (H.Coleccion(c.Id)!.Cuantas, H.Coleccion(c.Id)!.Faltan));
        m.QuitarTerminadas.Execute(null);
        Assert.Empty(m.Filas);
    }

    [Fact]
    public async Task Quitar_una_lista_entera_se_pregunta_y_quitar_una_de_ellas_no()
    {
        var m = await Pedir("lista", 1, 2, 6);
        var l = (TarjetaLista)m.Filas[0];
        l.Piezas[1].Quitar.Execute(null);
        Assert.Equal((2, 2, 2), (l.Total, m.Tarjetas.Count, Apuntado().Length));
        l.Quitar.Execute(null); // Contesta que no.
        Assert.Equal(2, m.Tarjetas.Count);
        string? pregunta = null;
        m.Confirmar = (a, b, _) => { pregunta = a + " " + b; return true; };
        l.Quitar.Execute(null);
        Assert.Equal("¿Quitar «Mi lista» de la cola? Quedan 2 publicaciones. Lo que ya se ha descargado no se borra.", pregunta);
        Assert.Empty(m.Filas);
        Assert.Empty(Apuntado());
        Assert.Equal(0, Assert.Single(H.Colecciones()).Faltan); // No se han querido.
        Assert.False(m.Cola.HayActivas);
    }

    [Fact]
    public async Task Lo_que_no_tiene_arreglo_no_vuelve_y_lo_pasajero_si()
    {
        var m = await Pedir("listarota", 1, 2);
        m.Cola.Detenida = false;
        var l = (TarjetaLista)m.Filas[0];
        await Hasta(() => l.Piezas.All(t => t.Fallida) && !m.Cola.HayActivas);
        Assert.True(l.HayFallidas && !l.Terminada);
        Assert.StartsWith("No se han podido descargar 2. ", l.QueHaPasado);
        Assert.Empty(Apuntado()); // Privado: fallaría siempre. En su colección sigue constando que falta.
        l.Resolver.Execute(null);
        await Hasta(() => l.Piezas.All(t => t.Fallida) && !m.Cola.HayActivas);
        l.QuitarFallidas.Execute(null);
        Assert.Empty(m.Filas);
        Assert.Equal(2, Assert.Single(H.Colecciones()).Faltan);

        m = await Pedir("lista429", 1, 2, 6, 7);
        m.Cola.Detenida = false;
        await Hasta(() => m.Tarjetas.All(t => t.Fallida || t.EnPausa));
        await m.Cola.Cerrar();
        m = Reabrir();
        Assert.Equal(4, ((TarjetaLista)Assert.Single(m.Filas)).Quedan);
    }

    [Fact]
    public async Task Un_directo_no_se_recupera_pero_se_limpia_su_carpeta()
    {
        var m = await Pedir("directo");
        string datos = Assert.Single(Apuntado()).Datos;
        Assert.DoesNotContain("https", datos);
        Assert.Contains("Destino", datos);
        string resto = Directory.CreateDirectory(Path.Combine(Carpeta, ".mdd-bbbbbbbbbbbb")).FullName;
        File.WriteAllText(Path.Combine(resto, ".en-uso"), "");
        m = Reabrir();
        await m.LimpiezaDeRestos;
        Assert.Empty(m.Filas);
        Assert.False(m.Preguntando || Directory.Exists(resto));
        Assert.Empty(Apuntado());
    }

    [Fact]
    public async Task Dos_ventanas_no_se_quitan_la_cola()
    {
        var una = await Pedir("ok/1");
        using (var otra = new Historial(new Ubicaciones(banco.Bin, banco.Datos))) Assert.Empty(otra.RecogerPendientes());
        Assert.Single(Apuntado());
        banco.Reabrir(); // Se cierra la primera.
        using var tercera = new Historial(new Ubicaciones(banco.Bin, banco.Datos));
        Assert.Single(tercera.RecogerPendientes());
        Assert.Empty(H.RecogerPendientes());
    }

    [Fact]
    public void No_se_apunta_la_sesion_ni_ninguna_direccion_firmada()
    {
        const string Firma = "https://cdn.falso.test/v.mp4?oh=SECRETO&oe=1";
        var u = new Uri("https://www.instagram.com/p/abc/");
        var b = new Busqueda(u, Redes.Identificar(u), new("gallery-dl", Fallo.Ninguno, "SECRETO")
        {
            Titulo = "Foto", Miniatura = new(Firma), Video = new(Firma), Imagenes = [new(Firma)], Fuente = new(Firma), Solo = "1,3", PorArchivos = true, Elementos = 2
        }, []) { Sesion = new("C:\\SECRETO", null) };
        var o = new Opciones
        {
            Tipo = TipoDescarga.Audio, Audio = FormatoAudio.Opus, Fragmento = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(9.5)), Subtitulo = new("es", "Español", true), Cancion = new("T", "A") { Pista = 3 }
        };
        long id = H.Guardar(Pendiente.De(b, o, banco.Servicios.Guardada(banco.Destino), [new(3, ClaseElemento.Foto) { Titulo = "Foto", Clave = "archivo:3", Miniatura = new(Firma) }], false));
        using (var f = new StreamReader(new FileStream(Path.Combine(banco.Datos, "history.db"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) Assert.DoesNotContain("SECRETO", f.ReadToEnd());
        banco.Reabrir();
        var p = Assert.Single(H.RecogerPendientes());
        Assert.Equal((id, u, o), (p.Id, p.Enlace, p.ConTodo));
        Assert.Equal(("1,3", true, false, 2), (p.Busqueda.Mejor.Solo, p.Busqueda.Mejor.PorArchivos, p.Busqueda.Mejor.SinAbrir, p.Busqueda.Mejor.Elementos));
        Assert.Equal((3, "archivo:3"), (p.Piezas[0].Numero, p.Piezas[0].Id));
        Assert.Null(p.Busqueda.Sesion);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1&index=2", true)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc&t=10", true)]
    [InlineData("https://vimeo.com/123?h=abcdef", true)]
    [InlineData("https://www.facebook.com/share/v/abc/?mibextid=xyz", true)]
    [InlineData("https://x.com/a/status/1?s=20", true)]
    [InlineData("https://scontent.cdninstagram.com/v/a.jpg?stp=1&oh=00_A&oe=68", false)]
    [InlineData("https://rr1.googlevideo.com/videoplayback?expire=1&ei=2&sig=3", false)]
    [InlineData("https://b.s3.amazonaws.com/a.mp4?X-Amz-Signature=1", false)]
    [InlineData("https://v.vimeocdn.com/exp=1~acl=2~hmac=3/a.mp4", false)]
    [InlineData("https://ana:clave@ejemplo.com/video", false)]
    public void Reconoce_los_enlaces_que_no_se_pueden_guardar(string enlace, bool si) => Assert.Equal(si, Redes.SePuedeGuardar(new(enlace)));

    [Fact]
    public async Task Si_se_busca_otro_enlace_la_pregunta_deja_sitio()
    {
        await Pedir("lista", 1, 2);
        var m = Reabrir();
        m.Texto = "https://falso.test/completo";
        await m.Lanzar();
        Assert.True(!m.Preguntando && !m.SinNada && m.Filas.Single().TodoEnPausa);
        m.Cancelar.Execute(null);
        Assert.True(m.Preguntando);
    }

    [Fact]
    public async Task Si_se_deshace_la_coleccion_lo_suyo_sigue_suelto()
    {
        await Pedir("lista", 1, 2);
        H.BorrarColeccion(Assert.Single(H.Colecciones()).Id);
        var m = Reabrir();
        Assert.Equal(2, m.Filas.OfType<TarjetaCola>().Count());
        m.ContinuarRecuperadas.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        Assert.Equal(2, H.Buscar().Count);
        Assert.Empty(Apuntado());
    }

    /// <summary>Sola tarda unos 0,2 s por paso. El límite es ancho porque aquí se cruza con las demás pruebas: solo busca atascos.</summary>
    [Fact]
    public void Mil_a_la_vez_no_atascan_la_pantalla()
    {
        var c = H.Abrir(new(TipoColeccion.Lista, "Larga", new("https://falso.test/larga"), "YouTube"));
        H.Junto(() =>
        {
            for (int n = 1; n <= 1000; n++)
            {
                var u = new Uri("https://falso.test/ok/" + n);
                H.Guardar(Pendiente.De(new(u, Redes.Identificar(u), new("yt-dlp", Fallo.Ninguno, "") { Titulo = "Canción " + n }, []), new() { Tipo = TipoDescarga.Audio }, banco.Servicios.Guardada(banco.Destino), [new(n, ClaseElemento.Audio) { Clave = "l" + n }], false) with { Coleccion = c.Id });
            }
        });
        // Como en la ventana: los avisos se apuntan y se atienden al acabar lo que se esté haciendo.
        var hilo = new HiloDeVentana();
        var antes = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(hilo);
        var m = new ModeloDescargar(banco.Reabrir(), () => "");
        SynchronizationContext.SetSynchronizationContext(antes);
        m.Cola.Detenida = true;
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        long Lleva() { hilo.Atender(); long ms = reloj.ElapsedMilliseconds; reloj.Restart(); return ms; }
        m.Recuperar();
        long leer = Lleva();
        m.ContinuarRecuperadas.Execute(null);
        long seguir = Lleva();
        m.Confirmar = (_, _, _) => true;
        m.Filas[0].Quitar.Execute(null);
        long quitar = Lleva();
        Assert.Empty(Apuntado());
        Assert.True(Math.Max(leer, Math.Max(seguir, quitar)) < 10_000, $"leer {leer} ms, seguir {seguir} ms, quitar {quitar} ms");
        // Con prisa o sin ella, el ordenador puede ir cargado: lo que no depende de eso es cuántas veces se repasa.
        Assert.True(hilo.Atendidos < 100, $"{hilo.Atendidos} avisos");
    }

    sealed class HiloDeVentana : SynchronizationContext
    {
        readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Que, object? Con)> avisos = [];
        public int Atendidos { get; private set; }
        public override void Post(SendOrPostCallback d, object? state) => avisos.Enqueue((d, state));
        public void Atender() { while (avisos.TryDequeue(out var a)) { a.Que(a.Con); Atendidos++; } }
    }
}

/// <summary>Las que miden tiempos van después de las demás: a la vez, lo que se mide es lo ocupado que está el proceso de las pruebas.</summary>
[CollectionDefinition("De una en una", DisableParallelization = true)]
public sealed class DeUnaEnUna;
