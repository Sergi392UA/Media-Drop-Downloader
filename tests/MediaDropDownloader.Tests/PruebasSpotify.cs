using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Leer los títulos de Spotify y buscar cada canción. Sin red: con páginas de ejemplo y el motor simulado.</summary>
public sealed class PruebasSpotify : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();

    const string Id = "AAAAAAAAAAAAAAAAAAAAAA";
    static string Pagina(string nombre) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pages", nombre));
    static ListaSpotify Lista(string nombre, TipoSpotify tipo)
    {
        var (l, f, d) = LectorSpotify.LeerPagina(Pagina(nombre), tipo, Id);
        Assert.True(l is not null, $"{f} {d}");
        return l;
    }

    // ---------- Leer ----------

    [Theory]
    [InlineData("https://open.spotify.com/playlist/7AbCdEfGhIjKlMnOpQrStU?si=0123abcd", TipoSpotify.Lista, "https://open.spotify.com/playlist/7AbCdEfGhIjKlMnOpQrStU")]
    [InlineData("https://open.spotify.com/intl-es/album/7AbCdEfGhIjKlMnOpQrStU", TipoSpotify.Album, "https://open.spotify.com/album/7AbCdEfGhIjKlMnOpQrStU")]
    [InlineData("https://open.spotify.com/embed/track/7AbCdEfGhIjKlMnOpQrStU/", TipoSpotify.Cancion, "https://open.spotify.com/track/7AbCdEfGhIjKlMnOpQrStU")]
    public void Reconoce_el_enlace_y_le_quita_quien_lo_comparte(string enlace, TipoSpotify tipo, string limpio)
    {
        var e = LectorSpotify.LeerId(new Uri(enlace))!.Value;
        Assert.Equal((tipo, limpio), (e.Tipo, LectorSpotify.Limpio(e.Tipo, e.Id).AbsoluteUri));
    }

    [Theory]
    [InlineData("https://open.spotify.com/artist/7AbCdEfGhIjKlMnOpQrStU")]
    [InlineData("https://open.spotify.com/playlist/corto")]
    [InlineData("https://spotify.com.malo.test/playlist/7AbCdEfGhIjKlMnOpQrStU")]
    public async Task Lo_que_no_es_una_lista_no_se_pide(string enlace)
    {
        var red = new RedFalsa("");
        Assert.Equal(Fallo.NoCompatible, (await LectorSpotify.Leer(new Uri(enlace), red: red)).Fallo);
        Assert.Empty(red.Pedidas);
    }

    [Fact]
    public void Lee_una_lista()
    {
        var l = Lista("spotify-playlist.html", TipoSpotify.Lista);
        Assert.Equal(("Mi lista", null, false, "https://image-cdn-ak.spotifycdn.com/image/portada"), (l.Titulo, l.Autor, l.PuedeHaberMas, l.Caratula!.AbsoluteUri));
        Assert.Equal([1, 2, 3, 4], l.Canciones.Select(c => c.Posicion));
        Assert.Equal(["Autora", "Tyler, The Creator"], l.Canciones[0].Artistas); // La coma del nombre no separa.
        Assert.Equal((200.5, "1111111111111111111111", false), (l.Canciones[0].Segundos, l.Canciones[0].Clave, l.Canciones[0].Podcast));
        Assert.True(l.Canciones[2].Podcast);
        Assert.Equal("No disponible aquí", l.Canciones[3].Titulo); // Spotify no la reproduce, pero puede estar en YouTube Music.
    }

    [Fact]
    public void Lee_un_album_y_una_cancion()
    {
        var a = Lista("spotify-album.html", TipoSpotify.Album);
        Assert.Equal(("Disco", "Autora", 2), (a.Titulo, a.Autor, a.Canciones.Count));
        var c = Lista("spotify-track.html", TipoSpotify.Cancion);
        Assert.Equal(("Canción", "Autora, Invitado", 200.0, 2003, false), (c.Canciones[0].Titulo, c.Canciones[0].Artista, c.Canciones[0].Segundos, c.Ano, c.PuedeHaberMas));
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    public void Con_cien_justas_avisa_de_que_puede_haber_mas(int cuantas, bool aviso)
    {
        string canciones = string.Join(',', Enumerable.Range(1, cuantas).Select(i => $$"""{"uri":"spotify:track:{{i}}","title":"T{{i}}","subtitle":"A","duration":1000}"""));
        string html = Regex.Replace(Pagina("spotify-playlist.html"), @"""trackList"":\[.*?\](?=,""fin"")", $"\"trackList\":[{canciones}]", RegexOptions.Singleline);
        var l = LectorSpotify.LeerPagina(html, TipoSpotify.Lista, Id).Lista!;
        Assert.Equal((cuantas, aviso), (l.Canciones.Count, l.PuedeHaberMas));
    }

    [Fact]
    public void Si_es_privada_explica_como_hacerla_publica()
    {
        var f = LectorSpotify.LeerPagina(Pagina("spotify-missing.html"), TipoSpotify.Lista, Id).Fallo;
        Assert.Equal(Fallo.Eliminado, f);
        Assert.Contains("hazla pública", LectorSpotify.Explicar(f).QueHacer);
    }

    [Theory]
    [InlineData("<html>otra cosa</html>")]
    [InlineData("""<script id="__NEXT_DATA__" type="application/json">{"props":{}}</script>""")]
    [InlineData("""<script id="__NEXT_DATA__" type="application/json">{"props":{"pageProps":{"status":403}}}</script>""")]
    [InlineData("""<script id="__NEXT_DATA__" type="application/json">{"props":{"pageProps":{"state":{"data":{"entity":{"title":"X","trackList":[{"uri":"a","name":"y","duration":1}]}}}}}}</script>""")]
    [InlineData("""<script id="__NEXT_DATA__" type="application/json">{"props":{"pageProps":{"state":{"data":{"entity":{"title":"X","trackList":[{"title":"a","duration":"mucho"}]}}}}}}</script>""")]
    [InlineData("""<script id="__NEXT_DATA__" type="application/json">{roto</script>""")]
    public void Si_la_pagina_cambia_lo_dice(string html)
    {
        var (l, f, _) = LectorSpotify.LeerPagina(html, TipoSpotify.Lista, Id);
        Assert.Equal((null, Fallo.PaginaCambiada), (l, f));
    }

    [Fact]
    public async Task Pide_una_sola_pagina_sin_cookies_y_no_se_queda_con_sus_claves()
    {
        var red = new RedFalsa(Pagina("spotify-playlist.html"));
        var (l, _, d) = await LectorSpotify.Leer(new Uri($"https://open.spotify.com/playlist/{Id}?si=yo"), red: red);
        var p = Assert.Single(red.Pedidas);
        Assert.Equal($"https://open.spotify.com/embed/playlist/{Id}", p.RequestUri!.AbsoluteUri);
        Assert.False(p.Headers.Contains("Cookie") || p.Headers.Contains("Authorization"));
        Assert.DoesNotContain("Mozilla", p.Headers.UserAgent.ToString());
        string guardado = JsonSerializer.Serialize(l) + d;
        Assert.DoesNotContain("CLAVE-SECRETA", guardado);
        Assert.DoesNotContain("avance", guardado);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, Fallo.DemasiadasPeticiones)]
    [InlineData(HttpStatusCode.Forbidden, Fallo.PaginaCambiada)]
    [InlineData(HttpStatusCode.GatewayTimeout, Fallo.TiempoAgotado)] // Pasó de verdad: no es que haya cambiado la página.
    [InlineData(HttpStatusCode.Found, Fallo.PaginaCambiada)] // No se sigue a ningún otro sitio.
    public async Task Si_no_contesta_bien_no_insiste(HttpStatusCode estado, Fallo esperado)
    {
        var red = new RedFalsa("", estado);
        Assert.Equal(esperado, (await LectorSpotify.Leer(new Uri($"https://open.spotify.com/album/{Id}"), red: red)).Fallo);
        Assert.Single(red.Pedidas);
    }

    sealed class RedFalsa(string pagina, HttpStatusCode estado = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Pedidas { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage p, CancellationToken c)
        {
            Pedidas.Add(p);
            return Task.FromResult(new HttpResponseMessage(estado) { Content = new StringContent(pagina) });
        }
    }

    // ---------- Puntuar ----------

    static CancionPedida Pedida(string titulo, string artistas, double segundos) => new(1, titulo, artistas.Split('|'), segundos);
    static Candidata Catalogo(string titulo, string artista, double segundos, string album = "Disco") => new("a", titulo, artista, segundos) { DeCatalogo = true, Artistas = [artista], Album = album };
    static Candidata Video(string titulo, string canal, double segundos) => new("v", titulo, canal, segundos);

    [Theory]
    [InlineData("Godzilla (feat. Juice WRLD)", "Eminem|Juice WRLD", "Godzilla", "Eminem")]
    [InlineData("In the End - Remastered 2009", "Linkin Park", "In the End", "Linkin Park")]
    [InlineData("Cómo Te Atreves", "Morat", "COMO TE ATREVES", "Morat")]
    [InlineData("See Me Fall - Y2K Remix", "Ro Ransom", "See Me Fall (Y2K Remix)", "Ro Ransom")]
    [InlineData("Live Forever", "Oasis", "Live Forever", "Oasis")]
    [InlineData("ＫＩＣＫ　ＢＡＣＫ", "Kenshi Yonezu", "KICK BACK", "Kenshi Yonezu")]
    [InlineData("紅蓮華", "LiSA", "紅蓮華", "LiSA")]
    public void Es_segura(string titulo, string artistas, string suyo, string artista)
    {
        var v = Parecido.Valorar(Pedida(titulo, artistas, 200), Catalogo(suyo, artista, 201))!;
        Assert.Empty(v.Reparos);
    }

    [Theory]
    [InlineData("Numb", "Numb (Live)", Reparo.Directo)]
    [InlineData("Numb", "Numb (Remix)", Reparo.Remix)]
    [InlineData("Numb", "Numb (Acoustic Version)", Reparo.Version)]
    [InlineData("Numb", "Numb (Karaoke)", Reparo.Karaoke)]
    [InlineData("Numb", "Numb (Instrumental)", Reparo.Instrumental)]
    [InlineData("Numb", "Numb (Sped Up)", Reparo.Acelerada)]
    [InlineData("Numb (Live)", "Numb", Reparo.Directo)] // Y al revés: si pide el directo, la de estudio no vale.
    [InlineData("Numb - Remix", "Numb", Reparo.Remix)]
    [InlineData("Numb (Sped Up)", "Numb", Reparo.Acelerada)]
    public void Otra_version_es_dudosa(string titulo, string suyo, Reparo reparo)
    {
        var e = BuscadorMusica.Decidir(Pedida(titulo, "Linkin Park", 187), [Catalogo(suyo, "Linkin Park", 187)]);
        Assert.Equal(Coincidencia.Dudosa, e.Estado);
        Assert.Contains(reparo, e.Candidatas[0].Reparos);
    }

    [Fact]
    public void Un_titulo_en_dos_alfabetos_es_el_mismo()
    {
        var c = Pedida("光るなら", "Goose house", 252);
        var latina = Catalogo("Hikarunara", "Goose house", 253);
        Assert.Equal([Reparo.Titulo], Parecido.Valorar(c, latina)!.Reparos); // Sin saber que es la misma, se pregunta.
        Assert.Empty(Parecido.Valorar(c, latina with { OtroTitulo = "光るなら" })!.Reparos);
        Assert.Equal(["ja", "ko", null], new[] { "Goose house 光るなら", "아이유 밤편지", "Morat Cómo Te Atreves" }.Select(Parecido.Idioma));
    }

    [Fact]
    public void Una_version_de_otra_persona_no_es_segura_aunque_cite_al_autor()
    {
        var c = Pedida("青のすみか", "Tatsuya Kitani", 196);
        var suya = Catalogo("青のすみか", "Tatsuya Kitani", 195);
        Assert.Empty(Parecido.Valorar(c, suya)!.Reparos);
        Assert.Contains(Reparo.Artista, Parecido.Valorar(c, suya with { Canal = "Otra", Artistas = ["Otra", "Tatsuya Kitani"] })!.Reparos);
        Assert.Contains(Reparo.Version, Parecido.Valorar(c, suya with { Album = "J-Pop Cover Vol.14" })!.Reparos);
        Assert.Contains(Reparo.Artista, Parecido.Valorar(c, suya with { Canal = "キタニタツヤ", Artistas = ["キタニタツヤ"] })!.Reparos); // En otro alfabeto no se puede saber.
    }

    [Theory]
    [InlineData("🔥🔥", "Numb")]
    [InlineData("Numb", "🔥")]
    [InlineData("???", "...")]
    [InlineData("(Intro)", "[]")]
    [InlineData("-", "")]
    [InlineData("Official Video", "Official Video")]
    public void Los_titulos_raros_no_rompen_nada(string titulo, string suyo)
    {
        Parecido.Valorar(Pedida(titulo, "!!!", 100), Video(suyo, "", 100));
        Parecido.OtraVersion(Pedida(titulo, "", 100), Catalogo(suyo, "", 100, ""));
    }

    [Fact]
    public void Prefiere_el_audio_del_catalogo_y_la_version_pedida()
    {
        var e = BuscadorMusica.Decidir(Pedida("Numb", "Linkin Park", 187),
            [Video("Linkin Park - Numb (Official Video)", "Linkin Park", 188), Catalogo("Numb (Live)", "Linkin Park", 187, "Live in Texas"), Catalogo("Numb", "Linkin Park", 188, "Meteora")]);
        Assert.Equal((Coincidencia.Segura, "Meteora"), (e.Estado, e.Candidatas[0].Candidata.Album));
    }

    [Fact]
    public void Un_video_de_otro_canal_o_con_otra_duracion_es_dudoso()
    {
        var c = Pedida("Numb", "Linkin Park", 187);
        Assert.Equal([Reparo.Canal], Parecido.Valorar(c, Video("Linkin Park - Numb (Lyrics)", "Letras", 187))!.Reparos);
        Assert.Equal([Reparo.Duracion], Parecido.Valorar(c, Catalogo("Numb", "Linkin Park", 205))!.Reparos);
        Assert.Empty(Parecido.Valorar(c, Video("Numb", "Linkin Park - Topic", 187))!.Reparos);
        Assert.Contains(Reparo.Artista, Parecido.Valorar(c, Catalogo("Numb", "Otra Gente", 187))!.Reparos);
        Assert.Null(Parecido.Valorar(c, Catalogo("Otra cosa", "Otra Gente", 187)));
    }

    // ---------- Buscar ----------

    async Task<(Dictionary<string, Encontrada> Son, Fallo Parada)> Buscar(params string[] titulos)
    {
        var r = new Dictionary<string, Encontrada>();
        var p = await new BuscadorMusica(banco.Motores).Buscar(titulos.Select((t, i) => new CancionPedida(i + 1, t, ["Autora"], 200)), e => { lock (r) r[e.Pedida.Titulo] = e; });
        return (r, p);
    }

    [Fact]
    public async Task Busca_en_el_catalogo_y_solo_va_a_YouTube_si_hace_falta()
    {
        var (r, p) = await Buscar("Canción");
        Assert.Equal((Fallo.Ninguno, Coincidencia.Segura, "buena", "Disco"), (p, r["Canción"].Estado, r["Canción"].Candidatas[0].Candidata.Id, r["Canción"].Candidatas[0].Candidata.Album));
        Assert.Equal(2, banco.Llamadas().Length); // Buscar y pedir los detalles de la que se parece.
        Assert.DoesNotContain(banco.Llamadas(), l => l.Contains("ytsearch") || l.Contains("v=otra"));

        (r, _) = await Buscar("Rara", "Inexistente");
        Assert.Equal((Coincidencia.Segura, "video"), (r["Rara"].Estado, r["Rara"].Candidatas[0].Candidata.Id));
        Assert.Equal(Coincidencia.NoEncontrada, r["Inexistente"].Estado);
    }

    [Fact]
    public async Task Un_guion_en_el_titulo_no_excluye_la_palabra()
    {
        await Buscar("Rara -rain-");
        Assert.All(banco.Llamadas().Where(l => l.Contains("search")), l => Assert.DoesNotContain(" -rain", Uri.UnescapeDataString(l)));
        Assert.Contains(banco.Llamadas(), l => Uri.UnescapeDataString(l).Contains("Rara rain"));
    }

    [Fact]
    public async Task Una_cancion_retirada_no_para_a_las_demas()
    {
        var (r, p) = await Buscar("Retirada", "Canción");
        Assert.Equal((Fallo.Ninguno, 2, "video"), (p, r.Count, r["Retirada"].Candidatas[0].Candidata.Id));
    }

    [Fact]
    public async Task Con_un_429_no_pide_nada_mas()
    {
        var (r, p) = await Buscar(["Demasiadas", .. Enumerable.Range(1, 20).Select(i => "Rara " + i)]);
        Assert.Equal(Fallo.DemasiadasPeticiones, p);
        Assert.True(r.Count < 20 && banco.Llamadas().Length < 15, $"{r.Count} canciones, {banco.Llamadas().Length} peticiones");
        int antes = banco.Llamadas().Length;
        Assert.Equal(Fallo.DemasiadasPeticiones, (await Buscar("Canción")).Parada); // Y se acuerda.
        Assert.Equal(antes, banco.Llamadas().Length);
    }

    [Fact]
    public async Task Cancelar_se_nota_como_cancelacion()
    {
        using var c = new CancellationTokenSource();
        c.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new BuscadorMusica(banco.Motores).Buscar([Pedida("Canción", "Autora", 200)], _ => { }, c.Token));
    }
}
