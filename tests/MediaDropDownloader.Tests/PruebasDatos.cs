using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Ajustes, historial y actualización de motores.</summary>
public sealed class PruebasDatos : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("datos ñ ").FullName;
    readonly Ubicaciones sitio;
    public PruebasDatos() { sitio = new(Path.Combine(raiz, "bin"), Path.Combine(raiz, "data")); Directory.CreateDirectory(sitio.Motores); }
    public void Dispose() => Directory.Delete(raiz, true);

    // ---------- Ajustes ----------

    [Fact]
    public void Dice_que_motores_faltan_en_la_carpeta_bin()
    {
        var sitio = new Ubicaciones(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), "datos");
        Directory.CreateDirectory(sitio.Motores);
        try
        {
            foreach (var m in new[] { "yt-dlp", "ffmpeg", "ffprobe" }) File.WriteAllText(sitio.Motor(m), "");
            Assert.Equal(["gallery-dl.exe", "deno.exe"], sitio.Faltan());
        }
        finally { Directory.Delete(sitio.Motores, true); }
    }

    [Fact]
    public void Los_ajustes_se_guardan_y_uno_estropeado_no_impide_abrir()
    {
        var archivo = new ArchivoAjustes(sitio);
        Assert.Equal(1080, archivo.Leer().UltimasOpciones.Alto);
        archivo.Guardar(new() { ALaVez = 3, Aspecto = Aspecto.Claro, Nombre = "{título}", Tema = "Aurora", UltimasOpciones = new() { Audio = FormatoAudio.Flac, Subtitulo = new("es", "", false) } });
        var a = archivo.Leer();
        Assert.Equal((3, Aspecto.Claro, "{título}", "Aurora", FormatoAudio.Flac), (a.ALaVez, a.Aspecto, a.Nombre, a.Tema, a.UltimasOpciones.Audio));
        Assert.Null(a.UltimasOpciones.Subtitulo);
        File.WriteAllText(Path.Combine(sitio.Datos, "settings.json"), "{ roto");
        Assert.Equal(2, archivo.Leer().ALaVez);
        Assert.True(File.Exists(Path.Combine(sitio.Datos, "settings.json.estropeado")));
    }

    /// <summary>Quien venga de la 1.0 conserva su nombre de archivos, y la sesión del navegador empieza apagada.</summary>
    [Fact]
    public void Los_ajustes_de_la_1_0_se_entienden()
    {
        Directory.CreateDirectory(sitio.Datos);
        File.WriteAllText(Path.Combine(sitio.Datos, "settings.json"), """{ "Nombre": "FechaAutorTitulo", "SesionFirefox": true, "ALaVez": 3 }""");
        var a = new ArchivoAjustes(sitio).Leer();
        Assert.Equal(("{fecha} - {autor} - {título}", false, 3), (a.Nombre, a.SesionNavegador, a.ALaVez));
        Assert.False(new Ajustes().SesionNavegador);
    }

    // ---------- Nombre de los archivos ----------

    static readonly DatosNombre Pan = new("Horno", "Pan: ¿masa madre?", new(2026, 12, 20), "YouTube", "1080p", "abc", new(2026, 12, 25, 9, 5, 0));

    [Theory]
    [InlineData("{autor} - {título}", "Horno - Pan_ ¿masa madre_")]
    [InlineData("Mis recetas, {titulo} [{calidad}] {RED}", "Mis recetas, Pan_ ¿masa madre_ [1080p] YouTube")]
    [InlineData("{descargado} {hora} {fecha} {id}", "2026-12-25 09.05 2026-12-20 abc")]
    [InlineData("a/b: {nada}", "a_b_ {nada}")]
    [InlineData("  ", "Horno - Pan_ ¿masa madre_")]
    public void El_nombre_mezcla_texto_y_datos(string plantilla, string esperado) => Assert.Equal(esperado, Plantilla.Nombre(plantilla, Pan));

    [Theory]
    [InlineData("{autor} - {título}", "Pan")]
    [InlineData("{título} ({calidad}) - {id}", "Pan")]
    [InlineData("{id} · {calidad} · {título} [{autor}]", "Pan")]
    [InlineData("{red} - {autor} - {título}", "Vimeo - Pan")]
    [InlineData("{autor}", "Sin título")]
    public void Un_dato_que_falta_se_va_con_su_separador(string plantilla, string esperado) =>
        Assert.Equal(esperado, Plantilla.Nombre(plantilla, new(null, "Pan", null, "Vimeo", "", "", DateTime.Now)));

    [Fact]
    public void Si_no_cabe_se_acorta_el_titulo_y_no_lo_que_va_detras()
    {
        string n = Plantilla.Nombre("{título} ({calidad}) mío", Pan with { Titulo = new string('a', 400) }, 80);
        Assert.EndsWith("aaa (1080p) mío", n);
        Assert.InRange(n.Length, 70, 80);
        Assert.Equal("Horno - Pan", Plantilla.Nombre("{autor} - {título}", Pan with { Titulo = "Horno - Pan" }));
        Assert.Null(Plantilla.Desconocido("{TÍTULO} {titulo} x"));
        Assert.Equal("{canal}", Plantilla.Desconocido("{título} {canal}"));
    }

    // ---------- Colecciones ----------

    [Fact]
    public void Las_colecciones_agrupan_sin_mover_ni_borrar_nada()
    {
        long pan, sopa, recetas;
        using (var h = new Historial(sitio))
        {
            (pan, sopa) = (h.Anadir(Nueva("Pan")).Id, h.Anadir(Nueva("Sopa", "Vimeo")).Id);
            recetas = h.CrearColeccion("  Recetas   de casa ")!.Value;
            Assert.Equal(recetas, h.CrearColeccion("RECETAS de casa")); // La misma, sin duplicarla.
            Assert.Null(h.CrearColeccion("  "));
            h.Meter(recetas, pan); h.Meter(recetas, pan); h.Meter(recetas, sopa);
            h.CrearColeccion("Álbum");
        }
        using (var h = new Historial(sitio))
        {
            Assert.Equal([("Recetas de casa", 2, 200L), ("Álbum", 0, 0L)], h.Colecciones().Select(c => (c.Nombre, c.Cuantas, c.Bytes)).OrderBy(c => -c.Cuantas));
            Assert.Equal(["Sopa"], h.DeColeccion(recetas, "sopa").Select(e => e.Titulo));
            Assert.False(h.RenombrarColeccion(recetas, "album")); // Ya hay otra.
            Assert.True(h.RenombrarColeccion(recetas, "Recetas"));
            h.Sacar(recetas, sopa);
            Assert.Equal([recetas], h.ColeccionesDe(pan));
            h.Quitar(pan);
            Assert.Equal(0, h.Coleccion(recetas)!.Cuantas);
            h.BorrarColeccion(recetas);
            Assert.Single(h.Colecciones());
            Assert.Single(h.Buscar());
        }
    }

    [Fact]
    public void Borrar_pregunta_y_lo_que_no_se_pueda_borrar_sigue_apuntado()
    {
        using var banco = new BancoDePruebas();
        string Archivo(string n) { string f = Path.Combine(raiz, n); File.WriteAllText(f, "x"); return f; }
        string a = Archivo("a.mp4"), b = Archivo("b.mp4"), c = Archivo("c.mp4");
        foreach (var f in new[] { a, b, c }) banco.Servicios.Historial.Anadir(Nueva(Path.GetFileName(f), archivos: f));
        var m = PorDia(new(banco.Servicios, _ => { }));
        m.ALaPapelera = f => { foreach (var x in f.Where(x => x != b)) File.Delete(x); };
        m.Marcar(m.Entradas.Where(t => t.Titulo != "c.mp4"));
        m.Borrar.Execute(null); // Sin confirmar no pasa nada.
        Assert.True(File.Exists(a) && m.Entradas.Count == 3);
        string? pregunta = null;
        m.Confirmar = (titulo, texto, _) => { pregunta = titulo + texto; return true; };
        m.Borrar.Execute(null);
        Assert.Contains("2 descargas", pregunta);
        Assert.Contains("Papelera", pregunta);
        Assert.False(File.Exists(a));
        Assert.Equal(["c.mp4", "b.mp4"], m.Entradas.Select(t => t.Titulo));
        Assert.Contains("No se ha borrado todo", m.Aviso);
        // Quitar del historial no toca el archivo.
        m.Elegida = m.Entradas[0];
        m.Quitar.Execute(null);
        Assert.True(File.Exists(c));
        Assert.Equal(["b.mp4"], banco.Servicios.Historial.Buscar().Select(e => e.Titulo));
    }

    [Fact]
    public void El_historial_maneja_colecciones_con_varias_a_la_vez()
    {
        using var banco = new BancoDePruebas();
        foreach (var t in new[] { "a", "b", "c" }) banco.Servicios.Historial.Anadir(Nueva(t));
        var m = new ModeloHistorial(banco.Servicios, _ => { }) { PedirNombre = (_, _) => "Mías", Confirmar = (_, _, _) => true };
        PorDia(m);
        Assert.False(m.HayColecciones);
        m.Marcar(m.Entradas.Take(2));
        m.MeterEnNueva();
        var mias = m.Colecciones[0];
        Assert.Equal(("Mías", 2), (mias.Nombre, mias.Cuantas));
        m.Marcar(m.Entradas.Where(t => t.Titulo != "a"));
        Assert.True(m.Estan(mias.Id));
        m.AbrirColeccion(mias.Id);
        Assert.Equal(2, m.Entradas.Count);
        Assert.False(m.HayElegida); // El detalle no sale hasta que se elige algo.
        m.Elegida = m.Entradas[0];
        Assert.Equal("En la colección Mías", m.DondeEsta);
        m.Marcar(m.Entradas.ToArray());
        m.Alternar(mias.Id); // Estaban todas: se sacan.
        Assert.Equal(("Esta colección está vacía", 0), (m.TituloVacio, m.Entradas.Count));
        m.Deshacer(m.Abierta!);
        Assert.Equal((false, 3), (m.HayColecciones, m.Entradas.Count));
    }

    static ModeloHistorial PorDia(ModeloHistorial m) { m.Vista = m.Vistas[1]; m.Refrescar(); return m; }

    [Fact]
    public void Se_guarda_dentro_del_programa_salvo_que_se_cambie()
    {
        using var s = new Servicios(sitio, carpetaNavegadores: raiz);
        Assert.Equal(Path.Combine(sitio.Programa, "downloads"), s.Destino);
        Assert.Equal($"{Path.GetFileName(sitio.Programa)} / downloads / X", s.Leer(s.DestinoDe("X")));
        var m = new ModeloAjustes(s, () => new(s.Motores));
        m.PlantillaNombre = "Mío {título}";
        Assert.Equal(("Mío {título}", "A medida", ""), (s.Ajustes.Nombre, m.Modelo.Texto, m.ErrorNombre));
        m.PlantillaNombre = "{titulo";
        m.PlantillaNombre = "{canal}";
        Assert.Contains("{canal}", m.ErrorNombre);
        Assert.NotEqual("{canal}", s.Ajustes.Nombre);
        m.Modelo = m.Modelos[1];
        Assert.Equal(("{título}", ""), (s.Ajustes.Nombre, m.ErrorNombre));
    }

    [Fact]
    public void Las_rutas_funcionan_al_cambiar_la_letra_del_USB_y_al_mover_el_programa()
    {
        string usb1 = Path.Combine(raiz, "E"), usb2 = Path.Combine(raiz, "F");
        Directory.CreateDirectory(Path.Combine(usb1, "Programa"));
        Directory.CreateDirectory(Path.Combine(usb1, "Videos"));
        var r = RutaGuardada.De(Path.Combine(usb1, "Videos"), Path.Combine(usb1, "Programa"));
        Assert.Equal(@"..\Videos", r.Relativa);
        Directory.Move(usb1, usb2);
        Assert.Equal(Path.Combine(usb2, "Videos"), r.Resolver(Path.Combine(usb2, "Programa")));
        // El destino sigue en su sitio y lo que se ha movido es el programa.
        Directory.CreateDirectory(Path.Combine(usb1, "Videos"));
        Assert.Equal(Path.Combine(usb1, "Videos"), r.Resolver(Path.Combine(raiz, "otra", "carpeta")));
        Assert.Null(RutaGuardada.De(@"Z:\x", @"C:\p").Relativa);
    }

    // ---------- Historial ----------

    static Entrada Nueva(string titulo, string red = "YouTube", string autor = "Horno", DateTime? fecha = null, params string[] archivos) => new()
    {
        Titulo = titulo, Red = red, Autor = autor, Enlace = "https://e.com/" + titulo.Length, Clave = red + ":" + titulo, Formato = "MP4",
        Bytes = 100, Fecha = fecha ?? DateTime.Now, Archivos = archivos
    };

    [Fact]
    public void El_historial_guarda_busca_y_quita_sin_borrar_el_archivo()
    {
        string archivo = Path.Combine(raiz, "vídeo 🍞.mp4");
        File.WriteAllText(archivo, "x");
        using (var h = new Historial(sitio))
        {
            h.Anadir(Nueva("Canción 100 % de otoño", "SoundCloud", fecha: DateTime.Now.AddDays(-1)));
            h.Anadir(Nueva("Pan ' ; DROP TABLE descargas", archivos: archivo));
            h.Anadir(Nueva("Viejo", fecha: DateTime.Now.AddMonths(-2)));
        }
        using (var h = new Historial(sitio)) // Al volver a abrir sigue todo.
        {
            Assert.Equal(["Pan ' ; DROP TABLE descargas", "Canción 100 % de otoño", "Viejo"], h.Buscar().Select(e => e.Titulo));
            Assert.Equal("SoundCloud", Assert.Single(h.Buscar("OTONO cancion")).Red);
            Assert.Single(h.Buscar("100 %"));
            Assert.Empty(h.Buscar("_an"));
            Assert.Single(h.Buscar("horno", "SoundCloud"));
            Assert.Equal(["YouTube", "SoundCloud"], h.Redes());
            Assert.Single(h.Buscar(cuantas: 1, desde: 2));
            var pan = h.Ultima("YouTube:Pan ' ; DROP TABLE descargas")!;
            Assert.Equal(archivo, Assert.Single(pan.Archivos));
            File.WriteAllText(h.Miniatura(pan.Id), "m");
            h.Quitar(pan.Id);
            Assert.Null(h.Ultima(pan.Clave));
            Assert.False(File.Exists(h.Miniatura(pan.Id)));
            Assert.True(File.Exists(archivo));
            Assert.Equal((0, 0), h.EsteMes(DateTime.Now.AddMonths(1)));
        }
    }

    [Fact]
    public void Un_historial_estropeado_se_aparta_y_se_empieza_otro()
    {
        Directory.CreateDirectory(sitio.Datos);
        File.WriteAllText(Path.Combine(sitio.Datos, "history.db"), new string('x', 5000));
        using var h = new Historial(sitio);
        Assert.True(h.Recuperado);
        Assert.Empty(h.Buscar());
        Assert.Single(Directory.GetFiles(sitio.Datos, "history.db.estropeado*"));
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@a/video/1?_r=1&_t=x", "https://m.tiktok.com/@a/video/1/")]
    [InlineData("https://e.com/ver?id=7&utm_source=x", "https://e.com/ver?id=7")]
    public void El_mismo_enlace_compartido_de_otra_forma(string a, string b) => Assert.Equal(Redes.Normalizar(new(a)), Redes.Normalizar(new(b)));

    // ---------- Actualización ----------

    /// <summary>Internet de mentira: solo contesta a las direcciones que se le dan.</summary>
    sealed class RedFalsa(Dictionary<string, byte[]> paginas) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) =>
            Task.FromResult(paginas.TryGetValue(r.RequestUri!.AbsoluteUri, out var b)
                ? new HttpResponseMessage { Content = new ByteArrayContent(b) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>En las pruebas los «motores» son archivos de texto que contienen su versión.</summary>
    sealed class ActualizadorDePrueba(Motores m, HttpMessageHandler r) : Actualizador(m, r)
    {
        protected override Task<string?> LeerVersion(string p) =>
            Task.FromResult(File.Exists(p) && File.ReadAllText(p) is var t && t != "roto" ? t : null);
    }

    static byte[] B(string t) => Encoding.UTF8.GetBytes(t);
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    string En(string f) => Path.Combine(sitio.Motores, f);

    ActualizadorDePrueba ConYtDlp(string contenido, string? suma = null, string sitioWeb = "https://github.com")
    {
        string b = sitioWeb + "/yt-dlp/yt-dlp/releases/download/2/";
        return new(new Motores(sitio), new RedFalsa(new()
        {
            ["https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest"] = B($$"""{"tag_name":"2026.12.20","assets":[{"name":"yt-dlp.exe","browser_download_url":"{{b}}yt-dlp.exe"},{"name":"SHA2-256SUMS","browser_download_url":"{{b}}SHA2-256SUMS"}]}"""),
            [b + "yt-dlp.exe"] = B(contenido),
            [b + "SHA2-256SUMS"] = B($"{new string('0', 64)}  yt-dlp\n{suma ?? Sha(B(contenido))}  yt-dlp.exe\n")
        }));
    }

    static readonly MotorExterno YtDlp = Actualizador.Todos[0], FFmpeg = Actualizador.Todos[2];

    [Fact]
    public async Task Actualiza_guarda_la_anterior_y_se_puede_volver()
    {
        File.WriteAllText(En("yt-dlp.exe"), "2026.12.12");
        var a = ConYtDlp("2026.12.20");
        var p = await a.Ultima(YtDlp);
        Assert.True(Actualizador.EsPosterior(p.Version, await a.Instalada(YtDlp)));
        await a.Instalar(YtDlp, p);
        Assert.Equal(("2026.12.20", "2026.12.12"), (await a.Instalada(YtDlp), await a.Guardada(YtDlp)));
        await a.Restaurar(YtDlp);
        Assert.Equal(("2026.12.12", "2026.12.20"), (await a.Instalada(YtDlp), await a.Guardada(YtDlp)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(sitio.Temporal));
    }

    [Theory]
    [InlineData("2026.12.20", "1111111111111111111111111111111111111111111111111111111111111111", "https://github.com")] // Suma distinta.
    [InlineData("roto", null, "https://github.com")] // No arranca.
    [InlineData("2026.12.20", null, "https://github.com.malo.es")] // No es el sitio oficial.
    public async Task Si_algo_no_cuadra_se_queda_la_que_habia(string contenido, string? suma, string web)
    {
        File.WriteAllText(En("yt-dlp.exe"), "2026.12.12");
        var a = ConYtDlp(contenido, suma, web);
        await Assert.ThrowsAsync<ErrorActualizacion>(async () => await a.Instalar(YtDlp, await a.Ultima(YtDlp)));
        Assert.Equal("2026.12.12", await a.Instalada(YtDlp));
        Assert.Null(await a.Guardada(YtDlp));
    }

    [Fact]
    public async Task FFmpeg_viene_en_un_zip_con_dos_programas()
    {
        using var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var n in new[] { "ffmpeg", "ffprobe", "ffplay" })
                using (var w = new StreamWriter(z.CreateEntry($"ffmpeg-9.2/bin/{n}.exe").Open())) w.Write("9.2");
        const string b = "https://www.gyan.dev/ffmpeg/builds/";
        var a = new ActualizadorDePrueba(new Motores(sitio), new RedFalsa(new()
        { [b + "release-version"] = B("9.2"), [b + "ffmpeg-release-essentials.zip"] = m.ToArray(), [b + "ffmpeg-release-essentials.zip.sha256"] = B(Sha(m.ToArray())) }));
        await a.Instalar(FFmpeg, await a.Ultima(FFmpeg));
        Assert.Equal(["ffmpeg.exe", "ffprobe.exe"], Directory.GetFiles(sitio.Motores).Select(Path.GetFileName));
    }

    [Fact]
    public void Compara_versiones_y_entiende_las_sumas()
    {
        Assert.True(Actualizador.EsPosterior("1.32.10", "1.32.9"));
        Assert.False(Actualizador.EsPosterior("9.1", "9.1.0"));
        Assert.False(Actualizador.EsPosterior("2026.11.30", "2026.12.1"));
        string s = new('A', 64);
        Assert.Equal(s, Actualizador.LeerSuma($"\nAlgorithm : SHA256\nHash      : {s}\nPath      : C:\\deno.zip\n", "deno.zip"));
        Assert.Null(Actualizador.LeerSuma($"{s}  a.exe\n{new string('B', 64)}  b.exe", "c.exe"));
    }

    [Fact]
    public void El_registro_no_guarda_datos_de_sesion()
    {
        new Registro(sitio).Anotar("Fallo", "Cookie: sessionid=SECRETO\nhttps://e.com/x?token=SECRETO");
        string t = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(sitio.Datos, "logs"))));
        Assert.DoesNotContain("SECRETO", t);
    }

    [Fact]
    public async Task Al_cerrar_se_paran_los_motores_y_no_quedan_restos()
    {
        var e = new Ejecutor(sitio.Temporal);
        var t = e.Lanzar(Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "30", "127.0.0.1"]);
        await Task.Delay(300);
        await e.Cerrar();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => e.Lanzar("ping.exe", []));
        Assert.Empty(Directory.EnumerateFileSystemEntries(sitio.Temporal));
    }
}
