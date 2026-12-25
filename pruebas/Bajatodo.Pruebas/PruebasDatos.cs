using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Bajatodo.Nucleo;

namespace Bajatodo.Pruebas;

/// <summary>Ajustes, historial y actualización de motores.</summary>
public sealed class PruebasDatos : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("datos ñ ").FullName;
    readonly Ubicaciones sitio;
    public PruebasDatos() { sitio = new(Path.Combine(raiz, "bin"), Path.Combine(raiz, "datos")); Directory.CreateDirectory(sitio.Motores); }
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
        archivo.Guardar(new() { ALaVez = 3, Aspecto = Aspecto.Claro, Nombre = NombreArchivo.Titulo, UltimasOpciones = new() { Audio = FormatoAudio.Flac, Subtitulo = new("es", "", false) } });
        var a = archivo.Leer();
        Assert.Equal((3, Aspecto.Claro, NombreArchivo.Titulo, FormatoAudio.Flac), (a.ALaVez, a.Aspecto, a.Nombre, a.UltimasOpciones.Audio));
        Assert.Null(a.UltimasOpciones.Subtitulo);
        File.WriteAllText(Path.Combine(sitio.Datos, "ajustes.json"), "{ roto");
        Assert.Equal(2, archivo.Leer().ALaVez);
        Assert.True(File.Exists(Path.Combine(sitio.Datos, "ajustes.json.estropeado")));
    }

    [Fact]
    public void Las_rutas_funcionan_al_cambiar_la_letra_del_USB_y_al_mover_el_programa()
    {
        string usb1 = Path.Combine(raiz, "E"), usb2 = Path.Combine(raiz, "F");
        Directory.CreateDirectory(Path.Combine(usb1, "Bajatodo"));
        Directory.CreateDirectory(Path.Combine(usb1, "Videos"));
        var r = RutaGuardada.De(Path.Combine(usb1, "Videos"), Path.Combine(usb1, "Bajatodo"));
        Assert.Equal(@"..\Videos", r.Relativa);
        Directory.Move(usb1, usb2);
        Assert.Equal(Path.Combine(usb2, "Videos"), r.Resolver(Path.Combine(usb2, "Bajatodo")));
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
        File.WriteAllText(Path.Combine(sitio.Datos, "historial.db"), new string('x', 5000));
        using var h = new Historial(sitio);
        Assert.True(h.Recuperado);
        Assert.Empty(h.Buscar());
        Assert.Single(Directory.GetFiles(sitio.Datos, "historial.db.estropeado*"));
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
        string t = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(sitio.Datos, "registro"))));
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
