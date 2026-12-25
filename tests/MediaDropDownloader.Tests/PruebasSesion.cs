using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Sesión del navegador y archivo de cookies, con perfiles inventados.</summary>
public sealed class PruebasSesion : IDisposable
{
    readonly BancoDePruebas banco = new();
    public PruebasSesion() => banco.Servicios.Cambiar(a => a with { SesionNavegador = true }); // De fábrica está apagada.
    public void Dispose() => banco.Dispose();
    static readonly long Dentro = DateTimeOffset.UtcNow.AddDays(9).ToUnixTimeSeconds();
    static Red Red(string enlace) => Redes.Identificar(new(enlace));
    static readonly Red Instagram = Red("https://instagram.com/p/1"), X = Red("https://x.com/a/status/1"), Reddit = Red("https://reddit.com/r/a/comments/1"), Falsa = Red("https://falso.test/x");

    /// <summary>Como la base de Firefox. Devuelta abierta y en modo WAL se comporta como Firefox en marcha.</summary>
    Sqlite Perfil(string nombre, bool abierto, params (string Dominio, string Nombre, long Caduca)[] cookies)
    {
        string carpeta = Directory.CreateDirectory(Path.Combine(banco.Firefox, nombre)).FullName;
        var db = new Sqlite(Path.Combine(carpeta, "cookies.sqlite"));
        db.Hacer("CREATE TABLE moz_cookies(id INTEGER PRIMARY KEY, originAttributes TEXT, name TEXT, value TEXT, host TEXT, path TEXT, expiry INTEGER)");
        if (abierto) db.Hacer("PRAGMA journal_mode=WAL");
        foreach (var c in cookies) db.Hacer("INSERT INTO moz_cookies(name, value, host, path, expiry) VALUES(?, 'VALOR-SECRETO', ?, '/', ?)", c.Nombre, c.Dominio, c.Caduca);
        return db;
    }

    string ArchivoCookies(params string[] lineas)
    {
        string f = Path.Combine(banco.Datos, "mis cookies.txt");
        Directory.CreateDirectory(banco.Datos);
        File.WriteAllLines(f, ["# Netscape HTTP Cookie File", .. lineas]);
        return f;
    }
    static string Linea(string dominio, string nombre, long caduca, string valor = "v") => $"{dominio}\tTRUE\t/\tTRUE\t{caduca}\t{nombre}\t{valor}";

    string[] Llamadas() => File.Exists(Path.Combine(banco.Bin, "llamadas.txt")) ? File.ReadAllLines(Path.Combine(banco.Bin, "llamadas.txt")) : [];
    EstadoSesion Estado(Red r) => banco.Servicios.Sesiones.Estado(banco.Servicios.Ajustes, r);

    // ---------- Mirar si hay sesión ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconoce_la_sesion_con_Firefox_cerrado_y_abierto_sin_tocar_el_perfil(bool abierto)
    {
        var db = Perfil("a.default", abierto, (".instagram.com", "sessionid", Dentro), (".x.com", "auth_token", 100), (".notx.com", "auth_token", Dentro),
            (".reddit.com", "loid", Dentro), (".falso.test", "algo", Dentro * 1000));
        if (!abierto) db.Dispose();
        string perfil = Path.Combine(banco.Firefox, "a.default");
        string Foto() => string.Join('|', new DirectoryInfo(perfil).GetFiles().OrderBy(f => f.Name).Select(f => $"{f.Name} {f.Length} {f.LastWriteTimeUtc.Ticks}"));
        string antes = Foto();
        Assert.Equal(EstadoSesion.Disponible, Estado(Instagram));
        Assert.Equal(EstadoSesion.NoHay, Estado(X)); // Caducada, y otra web cuyo nombre termina igual.
        Assert.Equal(EstadoSesion.NoHay, Estado(Reddit)); // Hay cookies, pero no la de la sesión.
        Assert.Equal(EstadoSesion.Posible, Estado(Falsa));
        Assert.Equal(antes, Foto());
        Assert.True(!Directory.Exists(Path.Combine(banco.Datos, "tmp")) || !Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp")).Any());
        db.Dispose();
    }

    [Fact]
    public void Elige_el_perfil_mas_reciente_y_respeta_el_interruptor()
    {
        Assert.Equal(EstadoSesion.NoHay, Estado(Instagram)); // No hay Firefox.
        Perfil("viejo", false, (".instagram.com", "sessionid", Dentro)).Dispose();
        File.SetLastWriteTimeUtc(Path.Combine(banco.Firefox, "viejo", "cookies.sqlite"), DateTime.UtcNow.AddDays(-3));
        Perfil("nuevo", false).Dispose();
        Assert.EndsWith("nuevo", banco.Servicios.Sesiones.Elegido(banco.Servicios.Ajustes)!.Perfil());
        Assert.Equal(EstadoSesion.NoHay, Estado(Instagram));
        banco.Servicios.Cambiar(a => a with { SesionNavegador = false });
        Assert.Equal(EstadoSesion.Apagada, Estado(Instagram));
        Assert.Null(banco.Servicios.Sesiones.Origen(banco.Servicios.Ajustes));
    }

    [Fact]
    public void Una_base_estropeada_cuenta_como_que_no_hay_sesion()
    {
        Directory.CreateDirectory(Path.Combine(banco.Firefox, "a"));
        File.WriteAllText(Path.Combine(banco.Firefox, "a", "cookies.sqlite"), new string('x', 3000));
        Assert.Equal(EstadoSesion.NoHay, Estado(Instagram));
    }

    // ---------- Navegadores como Chrome ----------

    /// <summary>Como la base de Chromium. El prefijo dice con qué está cifrada: v10 se puede usar y v20 está atada al navegador.</summary>
    void Chromium(string id, string perfil, params (string Dominio, string Nombre, string Cifrado, long Caduca)[] cookies)
    {
        string raiz = Path.Combine(banco.Navegadores, id), red = Directory.CreateDirectory(Path.Combine(raiz, perfil, "Network")).FullName;
        File.WriteAllText(Path.Combine(raiz, "Local State"), """{"os_crypt":{"encrypted_key":"CLAVE"},"profile":{"info_cache":{"Default":{"user_name":"persona@correo.es"}}}}""");
        using var db = new Sqlite(Path.Combine(red, "Cookies"));
        db.Hacer("CREATE TABLE cookies(host_key TEXT, name TEXT, value TEXT, encrypted_value BLOB, expires_utc INTEGER)");
        foreach (var c in cookies) db.Hacer("INSERT INTO cookies VALUES(?, ?, '', CAST(? AS BLOB), ?)", c.Dominio, c.Nombre, c.Cifrado + "SECRETO", c.Caduca == 0 ? 0 : (c.Caduca + 11644473600) * 1000000);
    }

    [Fact]
    public async Task Se_elige_entre_los_navegadores_que_haya()
    {
        Perfil("a", false, (".instagram.com", "sessionid", Dentro)).Dispose();
        Chromium("brave", "Default", (".x.com", "auth_token", "v10", Dentro), (".instagram.com", "sessionid", "v10", 100));
        Chromium("chrome", "Profile 2", (".x.com", "auth_token", "v20", Dentro));
        var a = new ModeloAjustes(banco.Servicios, () => new(banco.Motores));
        await a.LeerSesiones();
        Assert.Equal(["Firefox", "Brave", "Chrome"], a.Navegadores.Select(n => n.Nombre));
        Assert.True(a.VerNavegadores);
        Assert.Equal("Firefox", a.Navegador!.Nombre);
        Assert.Equal((EstadoSesion.Disponible, EstadoSesion.NoHay), (Estado(Instagram), Estado(X)));
        a.Navegador = a.Navegadores[1];
        await a.LeerSesiones();
        Assert.Equal((EstadoSesion.NoHay, EstadoSesion.Disponible), (Estado(Instagram), Estado(X))); // La de Instagram está caducada.
        Assert.Equal(("Usar mi sesión de Brave", ""), (banco.Servicios.TextoUsarSesion, a.NotaNavegador));
        a.Navegador = a.Navegadores[2];
        await a.LeerSesiones();
        Assert.Equal((EstadoSesion.NoHay, EstadoSesion.Protegida), (Estado(Instagram), Estado(X)));
        Assert.Contains("Chrome cifra sus sesiones", a.NotaNavegador);
        // Si se desinstala el elegido, se usa el primero que quede.
        Directory.Delete(Path.Combine(banco.Navegadores, "chrome"), true);
        Assert.Equal(EstadoSesion.Disponible, Estado(Instagram));
        a.SesionNavegador = false;
        Assert.Equal((EstadoSesion.Apagada, false), (Estado(Instagram), a.VerNavegadores));
        await a.LeerSesiones();
        Assert.Empty(a.Navegadores);
    }

    [Fact]
    public async Task De_un_Chromium_el_motor_recibe_solo_lo_de_esa_red_y_no_datos_de_la_cuenta()
    {
        Chromium("brave", "Default", (".falso.test", "mia", "v10", Dentro), (".banco.es", "ajena", "v10", Dentro));
        var origen = banco.Servicios.Sesiones.Origen(banco.Servicios.Ajustes)!;
        string copia = Directory.CreateDirectory(Path.Combine(banco.Datos, "copia")).FullName;
        foreach (var motor in new[] { "yt-dlp", "gallery-dl" })
        {
            Directory.Delete(copia, true); Directory.CreateDirectory(copia);
            Assert.Equal(["--cookies-from-browser", "chrome:" + Path.Combine(copia, "Default")], origen.Argumentos(motor, Falsa, copia));
        }
        Assert.Equal("""{"os_crypt":{"encrypted_key":"CLAVE"}}""", File.ReadAllText(Path.Combine(copia, "Local State")));
        Assert.DoesNotContain("ajena", File.ReadAllText(Path.Combine(copia, "Default", "Cookies"))); // Ni en los huecos del archivo.
        var b = await banco.Motores.Buscar(new("https://falso.test/sesion"), default, origen);
        Assert.Equal(Fallo.Ninguno, b.Mejor.Fallo);
        using var recibida = Sqlite.SoloLeer(Path.Combine(banco.Bin, "recibida.sqlite"));
        Assert.Equal(["mia"], recibida.Pedir("SELECT name FROM cookies", f => f.Texto(0)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp")));
    }

    [Fact]
    public async Task Si_el_navegador_protege_la_sesion_o_esta_abierto_se_explica_y_no_se_intenta()
    {
        Chromium("edge", "Default", (".falso.test", "algo", "v20", Dentro));
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/sesion");
        await m.Lanzar();
        Assert.Equal((EstadoSesion.Protegida, false, true), (m.Actual!.Sesion, m.Actual.SeOfreceSesion, m.Actual.SeArreglaEnAjustes));
        Assert.Contains("Edge la protege", m.Actual.Error!.QueHacer);
        using (new FileStream(Path.Combine(banco.Navegadores, "edge", "Default", "Network", "Cookies"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await m.Lanzar();
            Assert.Equal(EstadoSesion.EnUso, m.Actual!.Sesion);
            Assert.Contains("Ciérralo", m.Actual.Error!.QueHacer);
        }
        Assert.All(Llamadas(), l => Assert.DoesNotContain("--cookies", l));
    }

    // ---------- Archivo de cookies ----------

    [Fact]
    public async Task El_motor_recibe_solo_las_cookies_de_esa_red_y_el_original_no_cambia()
    {
        string f = ArchivoCookies(Linea(".falso.test", "mia", Dentro), "#HttpOnly_" + Linea("www.falso.test", "oculta", 0), Linea(".banco.es", "ajena", Dentro), Linea(".nofalso.test", "otra", Dentro));
        string antes = File.ReadAllText(f);
        var s = banco.Servicios;
        Assert.True(s.PonerArchivoCookies(f));
        var m = new ModeloDescargar(s, () => "https://falso.test/sesion");
        await m.Lanzar();
        Assert.True(m.Actual!.SeOfreceSesion);
        Assert.Equal("Usar mi archivo de cookies", m.Actual.TextoUsarSesion);
        await m.Actual.Buscar(default, conSesion: true);
        Assert.True(m.Actual.SePuede);
        string recibidas = File.ReadAllText(Path.Combine(banco.Bin, "cookies-recibidas.txt"));
        Assert.True(recibidas.Contains("mia") && recibidas.Contains("oculta"));
        Assert.False(recibidas.Contains("ajena") || recibidas.Contains("otra"));
        Assert.Equal(antes, File.ReadAllText(f));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp")));
    }

    [Fact]
    public async Task Un_archivo_que_no_es_de_cookies_se_rechaza_y_uno_borrado_se_explica()
    {
        string malo = Path.Combine(banco.Datos, "nota.txt");
        Directory.CreateDirectory(banco.Datos);
        File.WriteAllText(malo, "[{\"name\":\"json\"}]");
        Assert.False(banco.Servicios.PonerArchivoCookies(malo));
        var b = await banco.Motores.Buscar(new("https://falso.test/sesion"), default, new Sesion(malo + ".no", null));
        Assert.Equal(Fallo.CookiesIlegibles, b.Mejor.Fallo);
        Assert.Empty(Llamadas());
    }

    // ---------- Cuándo se usa ----------

    [Fact]
    public async Task Primero_sin_sesion_luego_se_ofrece_y_la_descarga_usa_la_misma()
    {
        Perfil("a", false, (".falso.test", "algo", Dentro)).Dispose();
        var s = banco.Servicios;
        var m = new ModeloDescargar(s, () => "https://falso.test/sesion");
        await m.Lanzar();
        Assert.All(Llamadas(), l => Assert.DoesNotContain("--cookies", l));
        Assert.True(m.Actual!.SeOfreceSesion);
        m.UsarSesion.Execute(null);
        for (int i = 0; i < 100 && !m.Actual.SePuede; i++) await Task.Delay(50);
        Assert.EndsWith("con tu sesión", m.Actual.Cabecera);
        Assert.Contains($"--cookies-from-browser\tfirefox:{Path.Combine(banco.Datos, "tmp")}", Llamadas()[^1]);
        m.Descargar.Execute(null);
        for (int i = 0; i < 100 && m.Cola.HayActivas; i++) await Task.Delay(50);
        Assert.True(m.Tarjetas[0].Terminada);
        Assert.Contains("--cookies-from-browser", Llamadas()[^1]);
        Assert.Empty(s.Ajustes.RedesConSesion);
        // Nada de la sesión queda guardado.
        s.Dispose();
        foreach (var f in Directory.EnumerateFiles(banco.Datos, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("VALOR-SECRETO", File.ReadAllText(f));
    }

    [Fact]
    public async Task Usar_siempre_no_vuelve_a_preguntar_pero_sigue_probando_antes_sin_sesion()
    {
        Perfil("a", false, (".falso.test", "algo", Dentro)).Dispose();
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/sesion");
        await m.Lanzar();
        m.Actual!.Siempre = true;
        m.UsarSesion.Execute(null);
        for (int i = 0; i < 100 && !m.Actual.SePuede; i++) await Task.Delay(50);
        Assert.Equal(["falso.test"], banco.Servicios.Ajustes.RedesConSesion);
        int antes = Llamadas().Length;
        await m.Lanzar();
        Assert.True(m.Actual!.SePuede);
        Assert.DoesNotContain("--cookies", Llamadas()[antes]);
        Assert.Contains("--cookies-from-browser", Llamadas()[^1]);
        // Lo que no pide sesión se baja sin ella.
        antes = Llamadas().Length;
        m.Texto = "https://falso.test/ok";
        await m.Lanzar();
        Assert.All(Llamadas()[antes..], l => Assert.DoesNotContain("--cookies", l));
    }

    [Fact]
    public async Task Explica_si_no_hay_sesion_si_esta_apagada_y_si_no_sirve()
    {
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/caducada");
        await m.Lanzar();
        Assert.False(m.Actual!.SeOfreceSesion);
        Assert.Contains("No hay ninguna sesión", m.Actual.Error!.QueHacer);
        banco.Servicios.Cambiar(a => a with { SesionNavegador = false });
        await m.Lanzar();
        Assert.Contains("activa la sesión", m.Actual!.Error!.QueHacer);
        banco.Servicios.Cambiar(a => a with { SesionNavegador = true });
        Perfil("a", false, (".falso.test", "algo", Dentro)).Dispose();
        await m.Lanzar();
        Assert.True(m.Actual!.SeOfreceSesion);
        await m.Actual.Buscar(default, conSesion: true);
        Assert.Equal((EstadoSesion.Usada, false), (m.Actual.Sesion, m.Actual.SeOfreceSesion));
        Assert.Contains("no ha aceptado la sesión", m.Actual.Error!.QueHaPasado);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Si_la_pide_al_descargar_se_ofrece_en_la_cola(bool siempre)
    {
        Perfil("a", false, (".falso.test", "algo", Dentro)).Dispose();
        if (siempre) banco.Servicios.PonerSiempre("falso.test", true);
        var m = new ModeloDescargar(banco.Servicios, () => "https://falso.test/sesion-tarde");
        await m.Lanzar();
        m.Descargar.Execute(null);
        var t = m.Tarjetas[0];
        for (int i = 0; i < 100 && !(siempre ? t.Terminada : t.Fallida && t.TextoResolver != "Reintentar"); i++) await Task.Delay(50);
        if (!siempre)
        {
            Assert.Equal("Usar mi sesión de Firefox", t.TextoResolver);
            t.Resolver.Execute(null);
            for (int i = 0; i < 100 && !t.Terminada; i++) await Task.Delay(50);
        }
        Assert.True(t.Terminada);
        for (int i = 0; i < 100 && m.Cola.HayActivas; i++) await Task.Delay(50);
        Assert.Single(banco.Servicios.Historial.Buscar());
    }

    [Fact]
    public void Reddit_con_sesion_usa_los_motores_normales_y_gallery_dl_mira_todos_los_contenedores()
    {
        Assert.Equal(["reddit-publico"], Reddit.Motores);
        Assert.Equal(["yt-dlp", "gallery-dl"], Reddit.MotoresConSesion);
        Perfil("a", false).Dispose();
        string copia = Directory.CreateDirectory(Path.Combine(banco.Datos, "copia")).FullName;
        Assert.Equal(["--cookies-from-browser", $"firefox/reddit.com:{copia}::all"], new Sesion(Path.Combine(banco.Firefox, "a"), banco.Servicios.Sesiones.Instalados()[0]).Argumentos("gallery-dl", Reddit, copia));
    }

    /// <summary>Los motores no leen el archivo -wal, donde Firefox abierto guarda lo último.</summary>
    [Fact]
    public async Task Con_Firefox_abierto_el_motor_recibe_lo_ultimo_y_solo_lo_de_esa_red()
    {
        using var firefox = Perfil("a", true, (".falso.test", "mia", Dentro), (".banco.es", "ajena", Dentro));
        var b = await banco.Motores.Buscar(new("https://falso.test/sesion"), default, banco.Servicios.Sesiones.Origen(banco.Servicios.Ajustes));
        Assert.Equal(Fallo.Ninguno, b.Mejor.Fallo);
        using var recibida = Sqlite.SoloLeer(Path.Combine(banco.Bin, "recibida.sqlite"));
        Assert.Equal(["mia"], recibida.Pedir("SELECT name FROM moz_cookies", f => f.Texto(0)));
        Assert.Equal(2, firefox.Pedir("SELECT name FROM moz_cookies", f => f.Texto(0)).Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(banco.Datos, "tmp")));
    }

    [Fact]
    public void Las_cookies_de_la_web_principal_valen_en_sus_subdominios()
    {
        var r = Red("https://videos.web.es/1");
        Assert.True(r.EsSuya(".web.es") && r.EsSuya("videos.web.es") && r.EsSuya("a.videos.web.es"));
        Assert.False(r.EsSuya("otra.web.es") || r.EsSuya(".es") || r.EsSuya("nada-web.es") || r.EsSuya(""));
    }

    [Fact]
    public void Entiende_el_401_que_gallery_dl_da_como_aviso() => Assert.Equal(Fallo.RequiereSesion,
        Fallos.Clasificar("[downloader.http][warning] '401 Unauthorized' for 'https://a.es/v.mp4'\n[download][error] Failed to download v.mp4"));

    [Fact]
    public async Task Una_web_que_no_esta_en_la_lista_tambien_se_puede_olvidar()
    {
        banco.Servicios.PonerSiempre("web.es", true);
        var a = new ModeloAjustes(banco.Servicios, () => new(banco.Motores));
        await a.LeerSesiones();
        Assert.Equal(("web.es", true), (a.Sesiones[^1].Nombre, a.Sesiones[^1].Siempre));
        a.Sesiones[^1].Olvidar.Execute(null);
        await a.LeerSesiones();
        Assert.NotEqual("web.es", a.Sesiones[^1].Nombre);
        Assert.Empty(banco.Servicios.Ajustes.RedesConSesion);
    }

    [Fact]
    public async Task Ajustes_ensena_el_estado_y_deja_volver_a_preguntar()
    {
        Perfil("a", false, (".instagram.com", "sessionid", Dentro)).Dispose();
        banco.Servicios.PonerSiempre("Instagram", true);
        var a = new ModeloAjustes(banco.Servicios, () => new(banco.Motores));
        await a.LeerSesiones();
        Assert.Equal(["Instagram", "Facebook", "TikTok", "X"], a.Sesiones.Take(4).Select(f => f.Nombre));
        Assert.Equal(("Sesión encontrada", true, "Solo contenido público"), (a.Sesiones[0].Estado, a.Sesiones[0].Siempre, a.Sesiones[1].Estado));
        a.Sesiones[0].Olvidar.Execute(null);
        Assert.Empty(banco.Servicios.Ajustes.RedesConSesion);
        a.ElegirArchivo = () => ArchivoCookies(Linea(".facebook.com", "c_user", 0));
        a.ElegirCookies.Execute(null);
        await a.LeerSesiones();
        Assert.Equal((false, true), (a.Sesiones[0].Encontrada, a.Sesiones[1].Encontrada));
        Assert.Contains("mis cookies.txt", a.ArchivoCookies);
        a.QuitarCookies.Execute(null);
        a.SesionNavegador = false;
        await a.LeerSesiones();
        Assert.All(a.Sesiones, f => Assert.False(f.Encontrada));
    }
}
