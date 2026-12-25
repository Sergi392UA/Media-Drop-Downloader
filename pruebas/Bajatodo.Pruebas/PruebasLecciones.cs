using System.Diagnostics;
using Bajatodo.Nucleo;

namespace Bajatodo.Pruebas;

/// <summary>Una prueba, como mínimo, por cada lección del apartado 8 de la especificación.</summary>
public sealed class PruebasLecciones : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("lecciones ñ ").FullName;
    readonly Motores motores;
    string Destino => Path.Combine(raiz, "destino");
    string Bin => Path.Combine(raiz, "bin");
    string Datos => Path.Combine(raiz, "datos");

    public PruebasLecciones()
    {
        Directory.CreateDirectory(Bin);
        foreach (var f in Directory.EnumerateFiles(AppContext.BaseDirectory, "MotorFalso.*"))
            File.Copy(f, Path.Combine(Bin, Path.GetFileName(f)));
        foreach (var m in new[] { "yt-dlp", "gallery-dl" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, "MotorFalso.exe"), Path.Combine(Bin, m + ".exe"));
        motores = new(new Ubicaciones(Bin, Datos));
    }

    public void Dispose() => Directory.Delete(raiz, true);

    Task<Busqueda> Buscar(string caso) => motores.Buscar(new Uri("https://falso.test/" + caso));

    async Task<Descarga> Bajar(string caso, Opciones? o = null)
    {
        using var d = motores.Preparar(await Buscar(caso), o ?? new(), Destino);
        return await d.Continuar();
    }

    string[][] Llamadas() => [.. File.ReadAllLines(Path.Combine(Bin, "llamadas.txt")).Select(l => l.Split('\t'))];

    [Fact]
    public async Task L1_cada_descarga_usa_su_propia_carpeta_vacia()
    {
        // El motor simulado falla si encuentra cualquier archivo anterior.
        Assert.Equal(Fallo.Ninguno, (await Bajar("ok")).Fallo);
        Assert.Equal(Fallo.Ninguno, (await Bajar("ok", new() { Tipo = TipoDescarga.Audio })).Fallo);
        var carpetas = Llamadas().Where(l => l.Contains("-P")).Select(l => l[Array.IndexOf(l, "-P") + 1]).ToArray();
        Assert.Equal(2, carpetas.Distinct().Count());
    }

    [Fact]
    public async Task L2_no_se_sobrescribe_ni_descargando_a_la_vez()
    {
        var b = await Buscar("completo");
        var todas = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => { using var d = motores.Preparar(b, new(), Destino); return await d.Continuar(); }));
        Assert.All(todas, d => Assert.Equal(3, d.Archivos.Count));
        Assert.Equal(12, todas.SelectMany(d => d.Archivos).Distinct().Count(File.Exists));
        const string n = "_CON - Título ñ 🍞_ ¿qué_";
        foreach (var x in new[] { ".mp4", ".es.srt", ".jpg", " (2).mp4", " (4).es.srt" }) Assert.True(File.Exists(Path.Combine(Destino, n + x)), x);
    }

    [Fact]
    public async Task L3_la_carpeta_temporal_esta_oculta_dentro_del_destino_y_desaparece()
    {
        using var d = motores.Preparar(await Buscar("lento"), new(), Destino);
        await Pausar(d);
        var tmp = new DirectoryInfo(Assert.Single(Directory.GetDirectories(Destino)));
        Assert.True(tmp.Attributes.HasFlag(FileAttributes.Hidden));
        d.Dispose(); // Cancelar del todo.
        Assert.Empty(Directory.EnumerateFileSystemEntries(Destino));
    }

    [Fact]
    public async Task L4_cancelar_cierra_todo_el_arbol()
    {
        using var d = motores.Preparar(await Buscar("lento"), new(), Destino);
        await Pausar(d);
        Assert.DoesNotContain(Process.GetProcesses(), p => { try { return p.MainModule?.FileName.StartsWith(Bin) == true; } catch { return false; } });
    }

    [Fact]
    public async Task L5_los_temporales_no_salen_de_datos_y_no_quedan_restos()
    {
        using var d = motores.Preparar(await Buscar("lento"), new(), Destino);
        await Pausar(d); // El motor simulado deja una copia de cookies en TEMP y muere sin borrarla.
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(Datos, "tmp")));
    }

    [Fact]
    public async Task L6_se_ignora_la_configuracion_personal_y_no_se_usan_cookies()
    {
        await Bajar("ok");
        await Bajar("fotos");
        Assert.All(Llamadas(), l => Assert.Equal(l[0] == "yt-dlp" ? "--ignore-config" : "--config-ignore", l[1]));
        Assert.All(Llamadas(), l => Assert.DoesNotContain(l, a => a.StartsWith("--cookies")));
        Assert.Contains(Llamadas(), l => l[0] == "gallery-dl" && l.Contains("cache.file=:memory:"));
    }

    [Fact]
    public async Task L7_progreso_con_prefijo_propio_y_textos_en_utf8()
    {
        var b = await Buscar("lento");
        Assert.Equal("Título ñ 🍞: ¿qué?", b.Mejor.Titulo);
        var avances = new List<Avance>();
        using var d = motores.Preparar(b, new(), Destino);
        await Pausar(d, avances);
        Assert.Equal(0.5, Assert.Single(avances).Fraccion);
        var l = Llamadas()[^1];
        Assert.Equal("utf-8", l[Array.IndexOf(l, "--encoding") + 1]);
        Assert.StartsWith("download:@P|", l[Array.IndexOf(l, "--progress-template") + 1]);
    }

    [Fact]
    public async Task L8_el_enlace_va_solo_detras_de_los_guiones()
    {
        await Bajar("ok?a=1&b=--exec%20calc");
        await Bajar("fotos");
        Assert.All(Llamadas(), l => Assert.Equal("--", l[^2]));
        Assert.Contains(Llamadas(), l => l[^1] == "https://falso.test/ok?a=1&b=--exec%20calc");
    }

    static async Task Pausar(DescargaActiva d, List<Avance>? avances = null)
    {
        using var c = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        bool empezo = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => d.Continuar(a => { avances?.Add(a); empezo = true; c.CancelAfter(200); }, c.Token));
        Assert.True(empezo);
    }

    // ---------- Resto del núcleo ----------

    [Fact]
    public async Task Pausar_y_continuar_aprovecha_lo_ya_bajado()
    {
        using var d = motores.Preparar(await Buscar("lento"), new(), Destino);
        await Pausar(d);
        var r = await d.Continuar();
        Assert.Equal("mitad+resto", File.ReadAllText(Assert.Single(r.Archivos)));
        Assert.Equal(r.Archivos, Directory.EnumerateFileSystemEntries(Destino));
    }

    [Fact]
    public async Task Los_subtitulos_metidos_en_el_video_no_quedan_tambien_sueltos()
    {
        var r = await Bajar("completo", new() { Subtitulo = new("es", "", false), SubtituloDentro = true });
        Assert.Equal([".jpg", ".mp4"], r.Archivos.Select(Path.GetExtension).Order());
    }

    [Fact]
    public async Task Si_no_hay_video_se_prueba_el_motor_de_reserva()
    {
        var b = await Buscar("fotos");
        Assert.Equal(["yt-dlp", "gallery-dl"], b.Intentos.Select(i => i.Motor));
        Assert.True(b.Mejor.TieneImagenes);
        var r = await Bajar("fotos");
        Assert.Equal(["Fotos 01.jpg", "Fotos 02.jpg"], r.Archivos.Select(Path.GetFileName));
    }

    [Fact]
    public async Task No_insiste_si_la_causa_es_definitiva()
    {
        var b = await Buscar("privado");
        Assert.Equal(Fallo.Privado, b.Mejor.Fallo);
        Assert.Single(b.Intentos);
        Assert.Equal(Fallo.NoCompatible, (await Buscar("nada")).Mejor.Fallo);
    }

    [Fact]
    public async Task Tras_un_429_deja_en_paz_a_esa_red()
    {
        Assert.Equal(Fallo.DemasiadasPeticiones, (await Buscar("429")).Mejor.Fallo);
        int antes = Llamadas().Length;
        Assert.Equal(Fallo.DemasiadasPeticiones, (await Buscar("ok")).Mejor.Fallo);
        Assert.Equal(antes, Llamadas().Length);
    }

    [Fact]
    public async Task Avisa_si_falta_un_motor_o_no_se_puede_escribir()
    {
        var b = await Buscar("ok");
        File.WriteAllText(Destino, "esto es un archivo, no una carpeta");
        using (var d = motores.Preparar(b, new(), Destino)) Assert.Equal(Fallo.SinPermiso, (await d.Continuar()).Fallo);
        File.Delete(Path.Combine(Bin, "yt-dlp.exe"));
        Assert.Equal(Fallo.FaltaMotor, (await Buscar("ok")).Mejor.Fallo);
    }

    [Fact]
    public void Cada_fallo_dice_que_ha_pasado_y_que_hacer() =>
        Assert.All(Enum.GetValues<Fallo>().Where(f => f != Fallo.Ninguno), f =>
        {
            var m = Fallos.Explicar(f, "Red");
            Assert.False(string.IsNullOrWhiteSpace(m.QueHaPasado) || string.IsNullOrWhiteSpace(m.QueHacer));
            if (f != Fallo.Desconocido) Assert.NotEqual(Fallos.Explicar(Fallo.Desconocido, "Red"), m);
        });

    [Theory]
    [InlineData("https://www.tiktok.com/@a/photo/1", "gallery-dl")]
    [InlineData("https://www.tiktok.com/@a/video/1", "yt-dlp")]
    [InlineData("https://www.facebook.com/photo/?fbid=1", "gallery-dl")]
    [InlineData("https://www.facebook.com/a/videos/1", "yt-dlp")]
    [InlineData("https://desconocida.es/x", "yt-dlp")]
    public void La_forma_del_enlace_elige_el_motor(string enlace, string motor) => Assert.Equal(motor, Redes.Identificar(new Uri(enlace)).Motores[0]);
}
