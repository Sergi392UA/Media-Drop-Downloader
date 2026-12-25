using Bajatodo.Nucleo;

namespace Bajatodo.Pruebas;

/// <summary>La lógica de la pantalla Descargar, sin abrir ninguna ventana.</summary>
public sealed class PruebasPantalla : IDisposable
{
    readonly BancoDePruebas banco = new();
    public void Dispose() => banco.Dispose();

    ModeloDescargar Modelo(string? portapapeles = null) => new(banco.Motores, banco.Destino, () => portapapeles);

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
}
