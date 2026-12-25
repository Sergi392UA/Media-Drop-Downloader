using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>La lógica de la pantalla Descargar, sin abrir ninguna ventana.</summary>
public sealed class PruebasPantalla : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();

    ModeloDescargar Modelo(string? portapapeles = null) => new(banco.Servicios, () => portapapeles);

    [Fact]
    public async Task Pegar_no_ensena_lo_que_no_sea_un_enlace()
    {
        var m = Modelo("mi clave privada");
        await m.Lanzar();
        Assert.Equal("", m.Texto);
        Assert.NotEqual("", m.Aviso);
        Assert.True(m.Vacia);
    }

    [Fact]
    public async Task Lo_escrito_manda_sobre_el_portapapeles()
    {
        var m = Modelo("https://falso.test/privado");
        Assert.Equal("Pegar y buscar", m.TextoBuscar);
        m.Texto = "https://falso.test/ok";
        Assert.Equal("Buscar", m.TextoBuscar);
        await m.Lanzar();
        Assert.True(m.Actual!.SePuede);
        Assert.Equal("Pegar y buscar", m.TextoBuscar);
        await m.Lanzar();
        Assert.Equal(Fallo.Privado, m.Actual!.Busqueda!.Mejor.Fallo);
    }

    [Fact]
    public async Task Varios_enlaces_y_descargar_todos_los_que_se_puede()
    {
        var m = Modelo("https://falso.test/ok\nhttps://falso.test/privado\nhttps://falso.test/fotos");
        await m.Lanzar();
        Assert.Equal("Enlace 1 de 3", m.Posicion);
        Assert.Equal("Descargar los 2", m.TextoDescargarTodas);
        m.DescargarTodas.Execute(null);
        Assert.Equal(["Título ñ 🍞: ¿qué?", "Fotos"], m.Tarjetas.Select(t => t.Titulo));
        for (int i = 0; i < 150 && m.Cola.HayActivas; i++) await Task.Delay(100);
        Assert.All(m.Tarjetas, t => Assert.True(t.Terminada));
        Assert.Equal(3, Directory.GetFiles(banco.Destino, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Lo_elegido_se_conserva_al_cambiar_de_tipo_y_de_enlace()
    {
        var m = Modelo("https://falso.test/ok");
        await m.Lanzar();
        var f = m.Actual!;
        f.Formato = f.Formatos.First(x => x.Valor is FormatoVideo.Mkv);
        f.Tipo = f.Tipos[1];
        f.Calidad = f.Calidades.First(c => c.Kbps == 192);
        f.Tipo = f.Tipos[0];
        Assert.Equal((FormatoVideo.Mkv, 720), (f.Opciones().Video, f.Opciones().Alto));
        f.Tipo = f.Tipos[1];
        Assert.Equal(192, f.Opciones().Kbps);
        m.Descargar.Execute(null);
        await m.Lanzar();
        Assert.Equal((TipoDescarga.Audio, 192), (m.Actual!.Opciones().Tipo, m.Actual.Opciones().Kbps));
        for (int i = 0; i < 150 && m.Cola.HayActivas; i++) await Task.Delay(100);
    }

    [Fact]
    public async Task La_calidad_baja_de_un_video_no_se_contagia_a_los_demas()
    {
        var m = Modelo("https://falso.test/bajo\nhttps://falso.test/ok");
        await m.Lanzar();
        Assert.Equal(240, m.Actual!.Opciones().Alto);
        m.DescargarTodas.Execute(null);
        Assert.Equal([240, 720], m.Tarjetas.Select(t => t.E.Opciones.Alto));
        for (int i = 0; i < 150 && m.Cola.HayActivas; i++) await Task.Delay(100);
        await m.Lanzar();
        Assert.Equal(720, m.Fichas[1].Opciones().Alto);
    }

    [Fact]
    public async Task Un_fragmento_mal_escrito_no_deja_descargar()
    {
        var m = Modelo("https://falso.test/ok");
        await m.Lanzar();
        var f = m.Actual!;
        f.SoloFragmento = true;
        Assert.True(f.FragmentoBien);
        foreach (var (desde, hasta) in new[] { ("0:08", "0:03"), ("x", "0:03"), ("0:00", "9:00") })
        {
            (f.Desde, f.Hasta) = (desde, hasta);
            Assert.False(f.FragmentoBien);
            m.Descargar.Execute(null);
        }
        Assert.True(m.ColaVacia);
        (f.Desde, f.Hasta) = ("0:02", "7,5");
        Assert.Equal((TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(7.5)), f.Opciones().Fragmento);
    }

    [Theory]
    [InlineData("90", 90.0)]
    [InlineData("1:30", 90.0)]
    [InlineData("1:02:03,5", 3723.5)]
    [InlineData("1:75", null)]
    [InlineData("-5", null)]
    [InlineData("", null)]
    public void Lee_horas(string texto, double? segundos) => Assert.Equal(segundos, Textos.LeerHora(texto)?.TotalSeconds);

    [Fact]
    public void Escribe_tamanos_y_tiempos()
    {
        Assert.Equal(["5,2 MB", "412 MB", "1,8 GB", "54 KB"], new[] { 5.2 * 1048576, 412 * 1048576.0, 1.8 * 1073741824, 54 * 1024 }.Select(Textos.Tamano));
        Assert.Equal(["0:19", "14:32", "1:00:05"], new[] { 19.0, 872, 3605 }.Select(Textos.Duracion));
        Assert.Equal("Español, del autor", Textos.Idioma(new("es", "Spanish", false)));
        Assert.Equal("Inglés original, automáticos", Textos.Idioma(new("en-orig", "English (Original)", true)));
    }

    // ---------- Historial y ajustes ----------

    static async Task Acabar(ModeloDescargar m) { for (int i = 0; i < 150 && m.Cola.HayActivas; i++) await Task.Delay(100); }

    [Fact]
    public async Task Lo_descargado_queda_en_el_historial_y_se_avisa_si_se_repite()
    {
        var m = Modelo("https://falso.test/ok");
        await m.Lanzar();
        Assert.Equal("", m.Actual!.Repetida);
        m.Descargar.Execute(null);
        await Acabar(m);
        var e = Assert.Single(banco.Servicios.Historial.Buscar());
        Assert.Equal(("https://falso.test/ok", "MP4"), (e.Enlace, e.Formato));
        Assert.True(e.Bytes > 0 && File.Exists(e.Archivos[0]));
        await m.Lanzar();
        Assert.StartsWith("Ya lo descargaste: hoy", m.Actual!.Repetida);
        Assert.True(m.Actual.SePuede);
        banco.Servicios.Cambiar(a => a with { AvisarRepetidos = false });
        await m.Lanzar();
        Assert.Equal("", m.Actual!.Repetida);
    }

    [Fact]
    public async Task Un_fallo_no_entra_en_el_historial_y_queda_en_el_registro()
    {
        var m = Modelo("https://falso.test/privado");
        await m.Lanzar();
        Assert.Empty(banco.Servicios.Historial.Buscar());
        Assert.Contains("Privado", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(banco.Datos, "logs")))));
    }

    [Fact]
    public async Task Los_ajustes_de_nombre_y_subcarpeta_se_aplican()
    {
        banco.Servicios.Cambiar(a => a with { Nombre = "{fecha} - {autor} - {título}", SubcarpetaPorRed = false, LimiteMB = 5 });
        var m = Modelo("https://falso.test/ok");
        await m.Lanzar();
        m.Descargar.Execute(null);
        Assert.Equal(5 * 1048576L, m.Tarjetas[0].E.Opciones.BytesPorSegundo);
        await Acabar(m);
        string f = Assert.Single(Directory.GetFiles(banco.Destino));
        Assert.Matches(@"^\d{4}-\d\d-\d\d - .+Título", Path.GetFileName(f));
    }

    [Fact]
    public async Task Historial_busca_quita_y_ofrece_volver_a_descargar()
    {
        var m = Modelo("https://falso.test/ok\nhttps://falso.test/fotos");
        await m.Lanzar();
        m.DescargarTodas.Execute(null);
        await Acabar(m);
        string? pedido = null;
        var h = new ModeloHistorial(banco.Servicios, e => pedido = e);
        h.Vista = h.Vistas[1];
        h.Refrescar();
        Assert.Equal(2, h.Entradas.Count);
        Assert.Contains(h.Entradas, t => t.Dato.Contains("2 fotos"));
        Assert.All(h.Entradas, t => Assert.Equal("Hoy", t.Dia));
        Assert.StartsWith("2 descargas este mes", h.Resumen);
        h.Texto = "titulo";
        for (int i = 0; i < 30 && h.Entradas.Count != 1; i++) await Task.Delay(50);
        var t = Assert.Single(h.Entradas);
        h.Elegida = t;
        string archivo = t.E.Archivos[0];
        File.Move(archivo, archivo + ".fuera");
        await t.Cargar();
        Assert.True(t.Falta);
        h.Abrir.Execute(null);
        Assert.Equal("https://falso.test/ok", pedido);
        h.Quitar.Execute(null);
        Assert.True(h.Vacio && !h.HayElegida);
        Assert.Equal("No hay nada con esa búsqueda", h.TituloVacio);
        Assert.True(File.Exists(archivo + ".fuera"));
        Assert.Single(banco.Servicios.Historial.Buscar());
    }

    [Fact]
    public async Task Ajustes_se_guardan_y_no_se_actualiza_con_descargas_en_marcha()
    {
        var m = Modelo("https://falso.test/lento");
        var a = new ModeloAjustes(banco.Servicios, () => m.Cola);
        a.ALaVez = a.Cantidades[2];
        a.Limite = a.Limites[1];
        Assert.Equal(3, m.Cola.ALaVez);
        var leidos = new ArchivoAjustes(new(banco.Bin, banco.Datos)).Leer();
        Assert.Equal((3, 10), (leidos.ALaVez, leidos.LimiteMB));
        await m.Lanzar();
        m.Descargar.Execute(null);
        await a.Actualizar(a.Motores[0]);
        Assert.StartsWith("Espera a que terminen", a.Mensaje);
        await m.Cola.Cerrar();
    }

    [Fact]
    public void Una_carpeta_en_la_que_no_se_puede_escribir_no_se_acepta()
    {
        var s = banco.Servicios;
        Directory.CreateDirectory(banco.Destino);
        string archivo = Path.Combine(banco.Destino, "soy un archivo");
        File.WriteAllText(archivo, "");
        Assert.False(s.CambiarDestino(archivo));
        Assert.Null(s.Ajustes.Carpeta);
        Assert.True(s.CambiarDestino(Path.Combine(banco.Destino, "nueva")));
        Assert.Equal(@"..\destino\nueva".Replace(@"..\", ""), s.Ajustes.Carpeta!.Relativa);
    }

    [Fact]
    public void Escribe_los_dias()
    {
        var hoy = new DateTime(2026, 12, 25, 9, 0, 0);
        Assert.Equal(["Hoy", "Ayer", "Martes, 22 de diciembre", "3 de enero de 2025"],
            new[] { hoy, hoy.AddDays(-1), new(2026, 12, 22), new(2025, 1, 3) }.Select(d => Textos.Dia(d, hoy)));
    }

    [Fact]
    public async Task Descargar_unas_fotos_no_cambia_el_tipo_del_siguiente_video()
    {
        var m = Modelo("https://falso.test/fotos");
        await m.Lanzar();
        Assert.Equal(TipoDescarga.Imagen, m.Actual!.Opciones().Tipo);
        m.Descargar.Execute(null);
        await Acabar(m);
        Assert.Equal(TipoDescarga.Video, banco.Servicios.Ajustes.UltimasOpciones.Tipo);
    }

    [Fact]
    public void Un_historial_largo_se_ensena_por_partes()
    {
        for (int i = 0; i < 130; i++)
            banco.Servicios.Historial.Anadir(new() { Fecha = DateTime.Now.AddMinutes(-i), Red = i % 2 == 0 ? "X" : "TikTok", Titulo = "n" + i, Formato = "MP4" });
        var h = new ModeloHistorial(banco.Servicios, _ => { });
        h.Vista = h.Vistas[1];
        h.Refrescar();
        Assert.Equal((60, true), (h.Entradas.Count, h.HayMas));
        h.Mas.Execute(null);
        h.Mas.Execute(null);
        Assert.Equal((130, false), (h.Entradas.Count, h.HayMas));
        Assert.Equal(130, h.Entradas.Select(t => t.E.Id).Distinct().Count());
        h.Red = "X";
        Assert.Equal(60, h.Entradas.Count);
        Assert.All(h.Entradas, t => Assert.Equal("X", t.E.Red));
    }
}
