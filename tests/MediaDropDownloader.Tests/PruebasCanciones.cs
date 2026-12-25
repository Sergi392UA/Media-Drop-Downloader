using System.Net;
using System.Net.Http;
using System.Text.Json;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>La pantalla de Spotify: buscar cada canción, revisar las dudosas y bajar la lista a su colección. Sin red.</summary>
public sealed class PruebasCanciones : IDisposable
{
    const string Id = "AAAAAAAAAAAAAAAAAAAAAA", Lista = "https://open.spotify.com/playlist/" + Id;
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();
    Historial H => banco.Servicios.Historial;

    /// <summary>Contesta a cualquier dirección con una página de Spotify. Las carátulas no son imágenes: no salen.</summary>
    internal sealed class Pagina(string html) : HttpMessageHandler
    {
        public List<string> Pedidas { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage p, CancellationToken c)
        {
            lock (Pedidas) Pedidas.Add(p.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(p.RequestUri!.Host == "open.spotify.com" ? HttpStatusCode.OK : HttpStatusCode.NotFound) { Content = new StringContent(html) });
        }
    }

    internal static string Html(object entidad) => "<script id=\"__NEXT_DATA__\" type=\"application/json\">" + JsonSerializer.Serialize(new { props = new { pageProps = new { state = new { data = new { entity = entidad } } } } }) + "</script>";
    internal static string DeLista(params string[] titulos) => Html(new { title = "Mi lista", subtitle = "Autora", trackList = titulos.Select(t => new { uri = "spotify:track:id-" + t, title = t, subtitle = "Autora", duration = 200000 }) });

    async Task<ModeloDescargar> Abrir(string html, string enlace = Lista, bool acabar = true)
    {
        banco.Servicios.Motores.RedDePrueba = new Pagina(html);
        var m = new ModeloDescargar(banco.Servicios, () => enlace);
        await m.Lanzar();
        if (acabar && m.CancionesAbiertas is { } s) await Hasta(() => !s.Buscando);
        return m;
    }

    static async Task Hasta(Func<bool> listo)
    {
        for (int i = 0; i < 400 && !listo(); i++) await Task.Delay(25);
        Assert.True(listo());
    }

    static FilaCancion De(ModeloSpotify s, string titulo) => s.Filas.First(f => f.Titulo == titulo);
    static string[] Vistas(ModeloSpotify s) => [.. s.Filas.Where(f => f.Visible).Select(f => f.Titulo)];
    int Busquedas => banco.Llamadas().Count(l => l.Contains("--print"));

    [Fact]
    public async Task Busca_cada_cancion_y_empieza_por_las_que_hay_que_revisar()
    {
        var s = (await Abrir(DeLista("Canción", "Dudosa", "Inexistente", "Rara"))).CancionesAbiertas!;
        Assert.Equal([EstadoCancion.Segura, EstadoCancion.Dudosa, EstadoCancion.NoEncontrada, EstadoCancion.Segura], s.Filas.Select(f => f.Estado));
        Assert.Equal((QueCanciones.PorRevisar, "Dudosa"), (s.Filtro.Cual, s.Fila!.Titulo));
        Assert.Equal(["Dudosa", "Inexistente"], Vistas(s));
        Assert.Equal(["Por revisar, 2", "Seguras, 2", "Todas, 4"], s.FiltrosVisibles.Select(f => f.Texto));
        Assert.Equal(("Mi lista", "Descargar 2 canciones", true), (s.Titulo, s.TextoDescargar, s.SePuedeDescargar));
        Assert.StartsWith("Lista de Spotify, 4 canciones. De Spotify solo se leen los títulos", s.Subtitulo);
        // Se dice por qué hay dudas: la mejor es de otro canal, y la otra es un directo que dura más.
        Assert.Equal(["Letras, 3:20. No es su canal oficial", "Autora, 3:49. Dura 29 s más. Es un directo"], s.Fila.Opciones.Select(o => o.Detalle).OrderByDescending(d => d.StartsWith("Letras")));
        Assert.Equal(("Nada parecido", "No encontrada"), (De(s, "Inexistente").Hallada, De(s, "Inexistente").Etiqueta));
        s.Filtro = s.Filtros[1];
        Assert.Equal(["Canción", "Rara"], Vistas(s));
    }

    [Fact]
    public async Task Las_dudosas_no_se_descargan_hasta_confirmarlas_y_todo_va_a_su_coleccion()
    {
        var m = await Abrir(DeLista("Canción", "Dudosa", "Inexistente", "Rara"));
        var s = m.CancionesAbiertas!;
        s.Fila!.Marcada = s.Fila.Opciones.First(o => o.Id == "letra");
        Uri? oida = null;
        s.Reproducir = u => oida = u;
        s.Escuchar.Execute(null);
        Assert.Equal("https://www.youtube.com/watch?v=letra", oida!.AbsoluteUri);
        s.Usar.Execute(null);
        Assert.Equal(("Inexistente", EstadoCancion.Segura, "Descargar 3 canciones"), (s.Fila.Titulo, De(s, "Dudosa").Estado, s.TextoDescargar)); // Pasa a la siguiente.
        Assert.Equal(["Dudosa", "Inexistente"], Vistas(s)); // La revisada sigue a la vista, por si se cambia de idea.
        s.Saltar.Execute(null);
        Assert.Equal((EstadoCancion.SinDescargar, "Por revisar, 0", "Todo revisado. Ya puedes descargar."), (De(s, "Inexistente").Estado, s.Filtros[0].Texto, s.Pie));
        s.Descargar.Execute(null);
        Assert.Null(m.CancionesAbiertas);
        await Hasta(() => !m.Cola.HayActivas);

        var c = Assert.Single(H.Colecciones());
        Assert.Equal(("Mi lista", TipoColeccion.Lista, "Spotify", Lista, 3, 0, 4), (c.Nombre, c.Tipo, c.Red, c.Enlace, c.Cuantas, c.Faltan, c.Total));
        string carpeta = Path.Combine(banco.Destino, "Spotify", "Mi lista");
        // Con el nombre de la lista y no con el del vídeo, y en su sitio.
        Assert.Equal(["01 - Autora - Canción.mp3", "02 - Autora - Dudosa.mp3", "04 - Autora - Rara.mp3", "Mi lista.m3u8"], Directory.GetFiles(carpeta).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        Assert.Equal([("Canción", "YouTube", 1), ("Dudosa", "YouTube", 2), ("Rara", "YouTube", 4)], H.DeColeccion(c.Id).Select(e => (e.Titulo, e.Red, e.Posicion)));
        Assert.Contains(banco.Llamadas(), l => l.Contains("=Dudosa=:(?s)^=(?P<meta_title>.*)=$"));
    }

    [Fact]
    public async Task Al_volver_solo_busca_lo_nuevo()
    {
        var m = await Abrir(DeLista("Canción", "Rara"));
        m.CancionesAbiertas!.CrearLista = false;
        m.CancionesAbiertas.Descargar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        int antes = Busquedas;
        // La lista ha cambiado de orden y tiene una más.
        var s = (await Abrir(DeLista("Inexistente", "Rara", "Canción"))).CancionesAbiertas!;
        Assert.Equal([EstadoCancion.NoEncontrada, EstadoCancion.Tengo, EstadoCancion.Tengo], s.Filas.Select(f => f.Estado));
        Assert.Equal((antes + 3, "Ya las tienes, 2", false, false), (Busquedas, s.Filtros[2].Texto, s.SePuedeDescargar, s.CrearLista));
        // Al añadir algo, lo anterior se pone en su sitio nuevo.
        s.Enlace = "https://falso.test/ok";
        s.Usar.Execute(null);
        await Hasta(() => De(s, "Inexistente").Estado == EstadoCancion.Segura);
        Assert.Equal("Enlace tuyo", De(s, "Inexistente").QuienHallada);
        s.Descargar.Execute(null);
        await Hasta(() => H.Buscar().Count == 3);
        Assert.Equal(["Inexistente", "Rara", "Canción"], H.DeColeccion(H.Colecciones().Single().Id).Select(e => e.Titulo));
    }

    [Fact]
    public async Task Lo_que_ya_estaba_descargado_se_junta_sin_bajarlo_otra_vez()
    {
        string f = Path.Combine(banco.Destino, "suelta.mp3");
        Directory.CreateDirectory(banco.Destino);
        File.WriteAllText(f, "x");
        H.Anadir(new() { Fecha = DateTime.Now, Red = "YouTube", Titulo = "Canción", Autor = "Autora", Enlace = "https://music.youtube.com/watch?v=buena", Clave = "Youtube:buena", Formato = "MP3", Bytes = 1, Archivos = [f] });
        var m = await Abrir(DeLista("Canción"));
        var s = m.CancionesAbiertas!;
        Assert.Equal((EstadoCancion.Tengo, "Juntar en su colección", true), (s.Filas[0].Estado, s.TextoDescargar, s.SePuedeDescargar));
        s.Descargar.Execute(null);
        Assert.Equal((0, 1, "Ya están en la colección «Mi lista».", false), (m.Tarjetas.Count, H.Colecciones().Single().Cuantas, s.Aviso, s.SePuedeDescargar));
        Assert.True(File.Exists(f));
    }

    [Fact]
    public async Task Un_enlace_a_mano_se_comprueba_antes_de_aceptarlo()
    {
        var s = (await Abrir(DeLista("Inexistente"))).CancionesAbiertas!;
        Assert.False(s.SePuedeUsar || s.SePuedeEscuchar);
        foreach (var (enlace, error) in new[] { ("hola", "no parece un enlace"), (Lista, "De Spotify no se puede"), ("https://falso.test/lista", "varias publicaciones"), ("https://falso.test/fotos", "varias publicaciones"), ("https://falso.test/privado", "privad") })
        {
            s.Enlace = enlace;
            Assert.True(s.SePuedeUsar);
            s.Usar.Execute(null);
            await Hasta(() => !s.Comprobando);
            Assert.Contains(error, s.ErrorEnlace);
            Assert.Equal(EstadoCancion.NoEncontrada, s.Filas[0].Estado);
        }
        s.Enlace = "https://falso.test/ok";
        Assert.Equal("", s.ErrorEnlace);
        s.Usar.Execute(null);
        await Hasta(() => s.Filas[0].Estado == EstadoCancion.Segura);
        Assert.Equal("", s.Enlace);
    }

    [Fact]
    public async Task Se_puede_parar_y_seguir_y_un_429_para_solo()
    {
        var m = await Abrir(DeLista([.. Enumerable.Range(1, 12).Select(i => "Rara " + i)]), acabar: false);
        var s = m.CancionesAbiertas!;
        Assert.False(s.SePuedeDescargar); // Mientras busca, no.
        s.Parar.Execute(null);
        Assert.Equal((false, true), (s.Buscando, s.SePuedeSeguir));
        Assert.All(s.Filas.Where(f => f.Estado == EstadoCancion.SinBuscar), f => Assert.Equal("Sin buscar", f.Etiqueta));
        s.Seguir.Execute(null);
        await Hasta(() => !s.Buscando);
        Assert.DoesNotContain(s.Filas, f => f.Estado == EstadoCancion.SinBuscar);
        Assert.False(s.SePuedeSeguir);

        s = (await Abrir(DeLista("Demasiadas", "Otra"))).CancionesAbiertas!;
        Assert.NotEqual("", s.Aviso);
        Assert.True(s.SePuedeSeguir);
    }

    [Fact]
    public async Task Si_es_privada_lo_explica_y_no_abre_nada()
    {
        var m = await Abrir(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pages", "spotify-missing.html")));
        Assert.Null(m.CancionesAbiertas);
        Assert.Contains("hazla pública", m.Actual!.Error!.QueHacer);
        Assert.Empty(banco.Llamadas());
        Assert.Contains("listas, álbumes y canciones", (await Abrir("", "https://open.spotify.com/artist/" + Id)).Actual!.Error!.QueHaPasado);
    }

    [Fact]
    public async Task Una_cancion_suelta_no_hace_coleccion()
    {
        var m = await Abrir(Html(new { name = "Canción", artists = new[] { new { name = "Autora" } }, duration = 200000 }), "https://open.spotify.com/track/" + Id);
        var s = m.CancionesAbiertas!;
        Assert.Equal((false, false, "Descargar 1 canción", "Ver la canción en Spotify"), (s.HayFiltros, s.VerCrearLista, s.TextoDescargar, s.TextoOriginal));
        s.Descargar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        Assert.Empty(H.Colecciones());
        Assert.True(File.Exists(Path.Combine(banco.Destino, "Spotify", "Autora - Canción.mp3")));
    }

    [Fact]
    public async Task Lo_que_falla_se_reintenta_con_su_nombre_y_su_sitio()
    {
        var m = await Abrir(DeLista("Canción", "Privada"));
        m.CancionesAbiertas!.Descargar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        var c = H.Colecciones().Single();
        var f = Assert.Single(H.Faltas(c.Id));
        Assert.Equal(("id-Privada", 2, "Privada", new Cancion("Privada", "Autora")), (f.Clave, f.Posicion, f.Titulo, f.Opciones!.Cancion));
        // Otro día, sin las tarjetas de la cola.
        var otro = new ModeloDescargar(banco.Servicios, () => null);
        otro.PedirLoQueFalta(c);
        var t = Assert.Single(otro.Tarjetas);
        Assert.Equal(("Privada", 2), (t.Titulo, t.E.Opciones.Sitio!.Posicion));
        await Hasta(() => !otro.Cola.HayActivas);
    }

    [Fact]
    public async Task Un_album_lleva_su_nombre_y_su_autor_en_las_etiquetas()
    {
        var m = await Abrir(Html(new { title = "100%: el disco", subtitle = "Autora", trackList = new[] { new { uri = "spotify:track:id-c", title = "Canción", subtitle = "Autora", duration = 200000 } } }), "https://open.spotify.com/album/" + Id);
        m.CancionesAbiertas!.Descargar.Execute(null);
        await Hasta(() => !m.Cola.HayActivas);
        var c = H.Colecciones().Single();
        Assert.Equal((TipoColeccion.Album, "Autora", "100%: el disco"), (c.Tipo, c.Autor, H.DeColeccion(c.Id)[0].Album));
        string l = banco.Llamadas().Single(x => x.Contains("--parse-metadata"));
        Assert.Contains(@"=100%%\: el disco=:(?s)^=(?P<meta_album>.*)=$", l); // Ni los dos puntos ni el porcentaje significan nada para yt-dlp.
        Assert.Contains("=Autora=:(?s)^=(?P<meta_album_artist>.*)=$", l);
        Assert.Contains("=1=:(?s)^=(?P<meta_track>.*)=$", l);
        Assert.Contains(":(?P<meta_date>)", l); // El año no es el de subida a YouTube.
    }

    [Fact]
    public async Task Con_cien_justas_avisa_y_la_repetida_se_busca_una_vez()
    {
        var m = await Abrir(DeLista([.. Enumerable.Repeat("Canción", 100)]));
        var s = m.CancionesAbiertas!;
        Assert.Contains("primeras 100", s.AvisoTope);
        Assert.Equal((2, "Descargar 1 canción"), (Busquedas, s.TextoDescargar));
        Assert.All(s.Filas, f => Assert.Equal(EstadoCancion.Segura, f.Estado));
    }
}
