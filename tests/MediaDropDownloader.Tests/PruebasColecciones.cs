using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Colecciones que se crean solas, lo que falta, el orden y las dos vistas del historial.</summary>
public sealed class PruebasColecciones : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();
    Historial H => banco.Servicios.Historial;

    static async Task Hasta(Func<bool> listo, string que = "")
    {
        for (int i = 0; i < 200 && !listo(); i++) await Task.Delay(50);
        Assert.True(listo(), que);
    }

    async Task<ModeloDescargar> Abierta(string caso)
    {
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/" + caso);
        await m.Lanzar();
        Assert.NotNull(m.ListaAbierta);
        return m;
    }

    static async Task Bajar(ModeloDescargar m, params int[] cuales)
    {
        var l = m.ListaAbierta!;
        foreach (var p in l.Piezas) p.Elegida = cuales.Contains(p.E.Numero);
        l.Descargar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
    }

    static OrigenColeccion Origen(string enlace, string nombre = "Viaje", TipoColeccion tipo = TipoColeccion.Lista) => new(tipo, nombre, new Uri(enlace), "YouTube");
    Entrada Poner(string titulo, DateTime? cuando = null, string archivo = "a.m4a", long origen = 0, string red = "YouTube", int segundos = 60)
    {
        string f = Path.Combine(banco.Destino, titulo + " " + archivo);
        Directory.CreateDirectory(banco.Destino);
        File.WriteAllText(f, titulo);
        return H.Anadir(new() { Fecha = cuando ?? DateTime.Now, Red = red, Titulo = titulo, Autor = "Autora", Enlace = "https://falso.test/ok/" + titulo, Clave = "falso:" + titulo, Formato = "M4A", Bytes = 10, Archivos = [f], Origen = origen, Segundos = segundos });
    }

    // ---------- La base de datos de la 1.2 ----------

    [Fact]
    public void Abre_el_historial_de_la_1_2_y_la_1_2_puede_volver_a_abrirlo()
    {
        Directory.CreateDirectory(banco.Datos);
        string archivo = Path.Combine(banco.Datos, "history.db");
        const string Meter = "INSERT INTO descargas(fecha, red, titulo, autor, enlace, clave, formato, detalle, bytes, archivos, busca) VALUES(?,?,?,?,?,?,?,?,?,?,?)";
        using (var db = new Sqlite(archivo))
        {
            // Copiado de la 1.2.0.
            db.Hacer("CREATE TABLE descargas(id INTEGER PRIMARY KEY AUTOINCREMENT, fecha INTEGER NOT NULL, red TEXT NOT NULL, titulo TEXT NOT NULL, autor TEXT NOT NULL, enlace TEXT NOT NULL, clave TEXT NOT NULL, formato TEXT NOT NULL, detalle TEXT NOT NULL, bytes INTEGER NOT NULL, archivos TEXT NOT NULL, busca TEXT NOT NULL)");
            db.Hacer("CREATE TABLE colecciones(id INTEGER PRIMARY KEY AUTOINCREMENT, nombre TEXT NOT NULL, busca TEXT NOT NULL UNIQUE)");
            db.Hacer("CREATE TABLE en_coleccion(coleccion INTEGER NOT NULL, descarga INTEGER NOT NULL, PRIMARY KEY(coleccion, descarga)) WITHOUT ROWID");
            foreach (var (t, f, b) in new[] { ("Canción", "a.mp3", "cancion"), ("Vídeo", "b.mp4", "video"), ("Foto", "c.jpg", "foto") })
                db.Hacer(Meter, DateTime.UtcNow.Ticks, "YouTube", t, "Ana", "https://e.com/" + t, "k:" + t, "X", "Audio, 3:24", 5, $$"""[{"Completa":"C:\\{{f}}","Relativa":null}]""", b);
            db.Hacer("INSERT INTO colecciones(nombre, busca) VALUES('Mías', 'mias')");
            db.Hacer("INSERT INTO en_coleccion VALUES(1, 1)");
            db.Hacer("INSERT INTO en_coleccion VALUES(1, 3)");
        }
        for (int vez = 0; vez < 2; vez++) // La segunda vez ya está ampliada.
        {
            using var h = new Historial(new Ubicaciones(banco.Bin, banco.Datos));
            Assert.False(h.Recuperado);
            Assert.Equal(3, h.Buscar().Count);
            Assert.Equal(["Canción"], h.Buscar(clase: Clase.Musica).Select(e => e.Titulo));
            Assert.Equal(["Vídeo"], h.Buscar(sueltas: true).Select(e => e.Titulo));
            var c = Assert.Single(h.Colecciones());
            Assert.Equal(("Mías", 2, TipoColeccion.Mia, 1, 1, 0), (c.Nombre, c.Cuantas, c.Tipo, c.Musica, c.Fotos, c.Faltan));
            Assert.Equal(204, h.Buscar("cancion")[0].Segundos);
            if (vez == 1) { h.Abrir(Origen("https://falso.test/lista", "Mías")); h.Abrir(Origen("https://falso.test/otra", "Mías")); }
        }
        // Lo que hace la 1.2 con una base ya ampliada: leer, apuntar, crear, meter y contar.
        using (var db = new Sqlite(archivo))
        {
            db.Hacer("CREATE TABLE IF NOT EXISTS colecciones(id INTEGER PRIMARY KEY AUTOINCREMENT, nombre TEXT NOT NULL, busca TEXT NOT NULL UNIQUE)");
            db.Hacer(Meter, DateTime.UtcNow.Ticks, "X", "De la 1.2", "Ana", "https://e.com/4", "k:4", "MP4", "Vídeo", 5, """[{"Completa":"C:\\d.mp4","Relativa":null}]""", "de la 1.2");
            long id = db.Insertar("INSERT INTO colecciones(nombre, busca) VALUES(?, ?)", "Nueva", "nueva");
            db.Hacer("INSERT OR IGNORE INTO en_coleccion(coleccion, descarga) VALUES(?, ?)", id, 4L);
            Assert.Equal([("Mías", 2L), ("Mías", 0L), ("Mías", 0L), ("Nueva", 1L)], db.Pedir("SELECT c.id, c.nombre, COUNT(d.id), COALESCE(SUM(d.bytes), 0) FROM colecciones c LEFT JOIN en_coleccion e ON e.coleccion = c.id LEFT JOIN descargas d ON d.id = e.descarga GROUP BY c.id ORDER BY c.busca", l => (l.Texto(1)!, l.Numero(2))));
        }
        using var otra = new Historial(new Ubicaciones(banco.Bin, banco.Datos));
        Assert.Equal(("De la 1.2", Clase.Video), (otra.Buscar("de la")[0].Titulo, otra.Buscar("de la")[0].Clase));
    }

    // ---------- Se crean solas ----------

    [Fact]
    public async Task Descargar_de_una_lista_crea_su_coleccion_y_la_siguiente_vez_se_anade_a_ella()
    {
        var m = await Abierta("lista");
        await Bajar(m, 1, 2, 7);
        var c = Assert.Single(H.Colecciones());
        Assert.Equal(("Mi lista", TipoColeccion.Lista, "https://falso.test/lista", 3, 45, 0), (c.Nombre, c.Tipo, c.Enlace, c.Cuantas, c.Total, c.Faltan));
        Assert.Equal([1, 2, 7], H.DeColeccion(c.Id).Select(e => e.Posicion));
        Assert.All(H.DeColeccion(c.Id), e => Assert.Equal("Mi lista", Path.GetFileName(Path.GetDirectoryName(e.Archivos[0]))));
        Assert.DoesNotContain(H.DeColeccion(c.Id), e => Path.GetFileName(e.Archivos[0]).StartsWith("0")); // Los vídeos no se numeran.

        // Cambiarle el nombre no mueve nada, y se sigue reconociendo por su enlace.
        var antes = H.DeColeccion(c.Id).Select(e => e.Archivos[0]).ToArray();
        Assert.True(H.RenombrarColeccion(c.Id, "Para el viaje"));
        m = await Abierta("lista");
        Assert.Equal([1, 2, 7], m.ListaAbierta!.Piezas.Where(p => p.Tengo).Select(p => p.E.Numero));
        await Bajar(m, 2, 9); // La 2 ya está: solo se baja la 9.
        c = Assert.Single(H.Colecciones());
        Assert.Equal(("Para el viaje", 4), (c.Nombre, c.Cuantas));
        Assert.All(antes, f => Assert.True(File.Exists(f)));
        Assert.Equal(Path.GetDirectoryName(antes[0]), Path.GetDirectoryName(H.DeColeccion(c.Id)[^1].Archivos[0]));
        H.BorrarColeccion(c.Id);
        Assert.All(antes, f => Assert.True(File.Exists(f)));
        Assert.Equal(4, H.Buscar().Count);
    }

    [Fact]
    public async Task Una_sola_publicacion_de_una_lista_no_hace_coleccion()
    {
        var m = await Abierta("lista");
        await Bajar(m, 3 + 3);
        Assert.Empty(H.Colecciones());
        Assert.Single(H.Buscar());
    }

    [Fact]
    public async Task La_musica_de_una_lista_se_numera_y_lo_ya_bajado_no_se_repite()
    {
        banco.PonerFfmpeg();
        var m = await Abierta("lista");
        m.ListaAbierta!.Formato = m.ListaAbierta.Formatos[2];
        await Bajar(m, 2, 6);
        var c = Assert.Single(H.Colecciones());
        Assert.True(c.EsMusica);
        Assert.Equal(["02 - ", "06 - "], H.DeColeccion(c.Id).Select(e => Path.GetFileName(e.Archivos[0])[..5]));
        // Tener la canción no es tener el vídeo.
        m = await Abierta("lista");
        Assert.Equal([2, 6], m.ListaAbierta!.Piezas.Where(p => p.Tengo).Select(p => p.E.Numero));
        m.ListaAbierta.Formato = m.ListaAbierta.Formatos[0];
        Assert.DoesNotContain(m.ListaAbierta.Piezas, p => p.Tengo);
    }

    [Fact]
    public async Task Las_fotos_de_un_perfil_quedan_cada_una_por_su_lado()
    {
        var m = await Abierta("perfil");
        await Bajar(m, 1, 5);
        var c = Assert.Single(H.Colecciones());
        Assert.Equal((TipoColeccion.Perfil, 0), (c.Tipo, c.Faltan));
        Assert.True(c.Cuantas >= 1);
        Assert.Equal(c.Cuantas, H.DeColeccion(c.Id).Select(e => e.Clave).Distinct().Count());
    }

    [Fact]
    public async Task Lo_que_falla_queda_apuntado_y_se_puede_volver_a_pedir()
    {
        var m = await Abierta("listarota");
        await BajarAunqueFalle(m, 1, 2);
        var c = Assert.Single(H.Colecciones());
        Assert.Equal((0, 2), (c.Cuantas, c.Faltan));
        Assert.All(H.Faltas(c.Id), f => Assert.True(Enum.Parse<Fallo>(f.Motivo) != Fallo.Ninguno));
        // La segunda vez va bien: solo se pide lo que falta, y a la misma colección.
        foreach (var f in H.Faltas(c.Id)) { H.QuitarFalta(c.Id, f.Clave); H.AnotarFalta(c.Id, f with { Enlace = f.Enlace.Replace("/privado/", "/ok/") }); }
        banco.Servicios.EnCola.Clear(); // Como si se hubiera cerrado y vuelto a abrir la aplicación.
        var otra = new ModeloDescargar(banco.Servicios, () => "");
        otra.PedirLoQueFalta(H.Coleccion(c.Id)!);
        Assert.Equal(2, otra.Tarjetas.Count);
        otra.PedirLoQueFalta(H.Coleccion(c.Id)!); // Lo que ya está en la cola no se pide dos veces.
        Assert.Equal(2, otra.Tarjetas.Count);
        await Hasta(() => !otra.Cola.HayActivas);
        c = Assert.Single(H.Colecciones());
        Assert.Equal((2, 0), (c.Cuantas, c.Faltan));
        Assert.Equal([1, 2], H.DeColeccion(c.Id).Select(e => e.Posicion));
        await m.Cola.Cerrar();
    }

    [Fact]
    public async Task Lo_que_ha_fallado_se_reintenta_en_su_misma_tarjeta()
    {
        var m = await Abierta("listarota");
        await BajarAunqueFalle(m, 1, 2);
        var esta = Assert.Single(H.Colecciones());
        int van = m.Tarjetas.Count, llamadas = banco.Llamadas().Length;
        m.PedirLoQueFalta(esta);
        Assert.Equal(van, m.Tarjetas.Count);
        await Hasta(() => banco.Llamadas().Length >= llamadas + 2 && !m.Cola.HayActivas);
        await m.Cola.Cerrar();
    }

    async Task BajarAunqueFalle(ModeloDescargar m, params int[] cuales)
    {
        foreach (var p in m.ListaAbierta!.Piezas) p.Elegida = cuales.Contains(p.E.Numero);
        m.ListaAbierta.Descargar.Execute(null);
        await Hasta(() => H.Colecciones() is [var c] && H.Faltas(c.Id).All(f => f.Motivo.Length > 0) && !m.Cola.HayActivas);
    }

    [Fact]
    public async Task Quitar_de_la_cola_sin_intentarlo_no_deja_nada_pendiente()
    {
        var m = await Abierta("lista");
        m.Cola.ALaVez = 1;
        foreach (var p in m.ListaAbierta!.Piezas) p.Elegida = p.E.Numero is 1 or 2 or 6 or 7;
        m.ListaAbierta.Descargar.Execute(null);
        var c = Assert.Single(H.Colecciones());
        m.Tarjetas[^1].Quitar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        await Hasta(() => H.Coleccion(c.Id)!.Cuantas == 3);
        Assert.Empty(H.Faltas(c.Id));
        Assert.Empty(banco.Servicios.EnCola);
    }

    [Fact]
    public async Task Buscar_lo_nuevo_marca_solo_lo_que_no_se_tiene()
    {
        await Bajar(await Abierta("lista"), 1, 2);
        var m = new ModeloDescargar(banco.Servicios, () => "");
        await m.BuscarNuevas(H.Colecciones()[0].Enlace);
        var l = m.ListaAbierta!;
        Assert.Equal((45, false), (l.Piezas.Count, l.HayMas)); // Lo nuevo de una lista suele estar al final.
        // Ni los dos que ya están, ni un directo, uno programado u otra lista.
        Assert.Equal([1, 2, 3, 4, 5], l.Piezas.Where(p => !p.Elegida).Select(p => p.E.Numero));
    }

    // ---------- Reconocerlas ----------

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLabc", TipoColeccion.Lista, "lista:PLabc")]
    [InlineData("https://music.youtube.com/playlist?list=PLabc&si=x", TipoColeccion.Lista, "lista:PLabc")]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_abc", TipoColeccion.Album, "lista:OLAK5uy_abc")]
    [InlineData("https://nadie.bandcamp.com/album/disco", TipoColeccion.Album, null)]
    [InlineData("https://soundcloud.com/alguien/sets/mezcla", TipoColeccion.Lista, null)]
    [InlineData("https://vimeo.com/showcase/123", TipoColeccion.Lista, null)]
    [InlineData("https://www.tiktok.com/@alguien", TipoColeccion.Perfil, null)]
    public void Sabe_si_es_lista_album_o_perfil(string enlace, TipoColeccion tipo, string? clave)
    {
        var a = new Analisis(Argumentos.YtDlp, Fallo.Ninguno, "");
        Assert.Equal(tipo, OrigenColeccion.TipoDe(new(enlace), a));
        if (clave != null) Assert.Equal(clave, Origen(enlace, tipo: tipo).Clave);
    }

    [Fact]
    public void Dos_listas_que_se_llaman_igual_son_dos_colecciones()
    {
        var a = H.Abrir(Origen("https://www.youtube.com/playlist?list=PLuna"));
        var b = H.Abrir(Origen("https://www.youtube.com/playlist?list=PLotra"));
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(["Viaje", "Viaje"], H.Colecciones().Select(c => c.Nombre));
        Assert.Equal(a.Id, H.Abrir(Origen("https://music.youtube.com/playlist?list=PLuna", "Otro nombre")).Id);
        // Y no comparten carpeta.
        string una = banco.Servicios.CarpetaDe(Origen("https://www.youtube.com/playlist?list=PLuna"), a);
        H.PonerCarpeta(a.Id, una);
        Assert.Equal(una + " (2)", banco.Servicios.CarpetaDe(Origen("https://www.youtube.com/playlist?list=PLotra"), b));
        // Los apartados de un canal son el mismo canal.
        Assert.Equal(Origen("https://www.youtube.com/@canal/videos", tipo: TipoColeccion.Perfil).Clave, Origen("https://www.youtube.com/@canal", tipo: TipoColeccion.Perfil).Clave);
    }

    [Fact]
    public void Si_la_lista_cambia_de_orden_manda_el_nuevo_y_los_archivos_no_se_tocan()
    {
        var c = H.Abrir(Origen("https://falso.test/lista"));
        var (a, b) = (Poner("una"), Poner("dos"));
        H.Meter(c.Id, a.Id, 1); H.Meter(c.Id, b.Id, 2);
        H.PonerCarpeta(c.Id, banco.Destino);
        H.PonerConLista(c.Id, true);
        banco.Servicios.PonerListaAlDia(c.Id);
        string lista = Assert.Single(Directory.GetFiles(banco.Destino, "*.m3u8"));
        Assert.Equal("#EXTM3U\n#EXTINF:60,Autora - una\nuna a.m4a\n#EXTINF:60,Autora - dos\ndos a.m4a\n", File.ReadAllText(lista));
        H.Ordenar(c.Id, new Dictionary<string, int> { [a.Clave] = 5, [b.Clave] = 1 });
        banco.Servicios.PonerListaAlDia(c.Id);
        Assert.Equal(["dos", "una"], H.DeColeccion(c.Id).Select(e => e.Titulo));
        Assert.StartsWith("#EXTM3U\n#EXTINF:60,Autora - dos\ndos a.m4a\n", File.ReadAllText(lista));
        Assert.True(File.Exists(a.Archivos[0]));
    }

    [Fact]
    public void Una_lista_en_el_formato_de_Windows_aguanta_tildes_y_signos()
    {
        var e = new Entrada { Titulo = "t", Archivos = [@"C:\Música & más\ñandú «1».mp3"] };
        var x = System.Xml.Linq.XDocument.Parse(ListaM3u.Wpl("Rock & «roll»", [e, new() { Archivos = [@"C:\f.jpg"] }]));
        Assert.Equal([e.Archivos[0]], x.Descendants("media").Select(m => (string)m.Attribute("src")!));
        Assert.Equal("Rock & «roll»", (string)x.Descendants("title").Single());
    }

    // ---------- La pantalla ----------

    [Fact]
    public void Por_dia_lo_bajado_junto_es_una_pila_y_cada_lista_la_suya()
    {
        var a = H.Abrir(Origen("https://falso.test/a", "Una"));
        var b = H.Abrir(Origen("https://falso.test/b", "Dos"));
        // Las 0:30 de hoy: en España, en UTC todavía es ayer.
        var hoy = DateTime.Today.AddMinutes(30);
        foreach (var (t, d, o) in new[] { ("a1", hoy, a.Id), ("a2", hoy, a.Id), ("a3", hoy.AddDays(-1), a.Id), ("a4", hoy.AddDays(-1).AddHours(20), a.Id), ("b1", hoy, b.Id), ("b2", hoy, b.Id), ("s1", hoy, 0), ("s2", hoy, 0) })
            Poner(t, d, origen: o);
        var h = new ModeloHistorial(banco.Servicios, _ => { });
        h.Vista = h.Vistas[1];
        Assert.Equal(["Dos", "Una", "Una", "s1", "s2"], h.Entradas.Select(t => t.Titulo).Order(StringComparer.Ordinal));
        Assert.Equal(["YouTube, 2 canciones"], h.Entradas.Where(t => t.EsMonton).Select(t => t.Dato).Distinct());
        Assert.Equal(["Ayer", "Hoy"], h.Entradas.Where(t => t.Titulo == "Una").Select(t => t.Dia).Order());
        Assert.Equal(["s2"], H.PorDias(cuantas: 1).Select(m => m.E.Titulo));
        Assert.Equal(4, H.PorDias(desde: 1).Count);
        // La última vista usada se recuerda.
        Assert.Equal(VistaHistorial.PorDia, new ModeloHistorial(banco.Servicios, _ => { }).Vista.Valor);
        // Un montón solo se abre: no se puede borrar ni copiar entero sin querer.
        h.Elegida = h.Entradas.First(t => t.EsMonton);
        Assert.Empty(h.Elegidas);
        Assert.False(h.HayElegida);
        h.Abrir.Execute(null);
        Assert.True(h.EnColeccion);
    }

    [Fact]
    public async Task Filtra_busca_y_ensena_lo_suelto_debajo()
    {
        var c = H.Abrir(Origen("https://falso.test/a", "Noches"));
        H.Meter(c.Id, Poner("Canción").Id, 1);
        H.CrearColeccion("Recetas");
        H.Meter(H.Colecciones().First(x => x.Nombre == "Recetas").Id, Poner("Sopa", archivo: "a.mp4").Id);
        Poner("Suelta", archivo: "a.jpg", red: "Instagram");
        Poner("Otra", archivo: "a.mp4", red: "TikTok");
        var h = new ModeloHistorial(banco.Servicios, _ => { });
        h.Refrescar();
        Assert.True(h.VerColecciones); // La primera vez se abre por colecciones.
        Assert.Equal(["Noches", "Recetas"], h.Tarjetas.Select(t => t.Titulo).Order());
        Assert.Equal(["Otra", "Suelta"], h.Sueltas.Select(t => t.Titulo).Order());
        Assert.Contains("Lista de YouTube, 1 canción", h.Tarjetas.Select(t => t.Dato));
        Assert.Contains("Hecha por ti, 1 vídeo", h.Tarjetas.Select(t => t.Dato));
        h.Filtro = h.Filtros[1];
        Assert.Equal((1, 0), (h.Tarjetas.Count, h.Sueltas.Count));
        h.Filtro = h.Filtros[3];
        Assert.Equal((0, 1), (h.Tarjetas.Count, h.Sueltas.Count));
        h.Filtro = h.Filtros[0];
        h.Red = "TikTok";
        Assert.Equal((0, "Otra"), (h.Tarjetas.Count, h.Sueltas.Single().Titulo));
        h.Red = "Todas las redes";
        // Encuentra colecciones por su nombre y descargas aunque estén dentro de una.
        h.Texto = "recetas";
        await Hasta(() => h.Tarjetas.Count == 1);
        h.Texto = "cancion";
        await Hasta(() => h.Sueltas.Count == 1 && h.Sueltas[0].Titulo == "Canción");
        // Al abrir una se ve entera, y al volver sigue la búsqueda.
        h.AbrirColeccion(c.Id);
        Assert.Equal(("", 1), (h.Texto, h.Entradas.Count));
        h.Volver.Execute(null);
        Assert.Equal("cancion", h.Texto);
    }

    [Fact]
    public void Una_coleccion_de_musica_es_una_tabla_en_su_orden_y_se_escucha_entera()
    {
        var c = H.Abrir(Origen("https://falso.test/a", "Noches"));
        foreach (var (t, n) in new[] { ("tercera", 3), ("primera", 1), ("segunda", 2) }) H.Meter(c.Id, Poner(t).Id, n);
        H.AnotarFalta(c.Id, new("x", 4, "Cuarta", "", "https://falso.test/ok/4", nameof(Fallo.Eliminado)));
        H.AnotarFalta(c.Id, new("y", 5, "Quinta", "", "https://falso.test/ok/5", ""));
        banco.Servicios.EnCola[(c.Id, "y")] = 0;
        string? sonando = null;
        var h = new ModeloHistorial(banco.Servicios, _ => { }) { Reproducir = f => sonando = f, HayPrograma = _ => true, Confirmar = (_, _, _) => true, PedirNombre = (_, _) => "Otro" };
        h.AbrirColeccion(c.Id);
        Assert.True(h.EnTabla);
        Assert.Equal(["1, primera, Autora, 1:00", "2, segunda, Autora, 1:00", "3, tercera, Autora, 1:00"], h.Entradas.Select(t => t.ToString()));
        Assert.Equal("1", h.Elegida!.Numero); // La primera, para que el panel de etiquetas no salga vacío.
        // Lo que está en la cola no falta: viene de camino.
        Assert.Equal("Falta 1 canción", h.TextoFaltan);
        Assert.StartsWith("Cuarta: ", h.CualesFaltan);
        Assert.Contains("3 de 4 canciones", h.DatosAbierta);
        Assert.Contains("1 más en la cola", h.DatosAbierta);
        h.Escuchar.Execute(null);
        Assert.EndsWith("Noches.m3u8", sonando);
        Assert.Equal(["primera", "segunda", "tercera"], File.ReadAllLines(sonando!).Where(l => l.StartsWith("#EXTINF")).Select(l => l.Split(" - ")[1]));
        h.HayPrograma = x => x == ".wpl"; // Windows 11 recién instalado.
        h.Escuchar.Execute(null);
        Assert.EndsWith("Noches.wpl", sonando);
        h.OlvidarFaltas.Execute(null);
        Assert.Equal(["y"], H.Faltas(c.Id).Select(f => f.Clave));
        h.CambiarNombre(h.Abierta!);
        Assert.Equal("Otro", h.NombreAbierta);
        h.Deshacer(h.Abierta!);
        Assert.False(h.EnAbierta);
        Assert.Equal((0, 3), (h.Tarjetas.Count, h.Sueltas.Count));
        Assert.All(H.Buscar(), e => Assert.True(File.Exists(e.Archivos[0])));
    }
}
