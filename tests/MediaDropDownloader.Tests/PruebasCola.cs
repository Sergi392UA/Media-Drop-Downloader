using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

public sealed class PruebasCola : IDisposable
{
    readonly BancoDePruebas banco = new();
    readonly Cola cola;
    public PruebasCola() => cola = new(banco.Motores);
    public void Dispose() => banco.Dispose();

    async Task<ElementoCola> Anadir(string caso)
    {
        var e = cola.Anadir(await banco.Buscar(caso), new(), banco.Destino);
        cola.Arrancar();
        return e;
    }

    static async Task Hasta(Func<bool> listo)
    {
        for (int i = 0; i < 200 && !listo(); i++) await Task.Delay(100);
        Assert.True(listo());
    }

    [Fact]
    public async Task Como_mucho_dos_a_la_vez_y_al_pausar_entra_la_siguiente()
    {
        ElementoCola a = await Anadir("lento"), b = await Anadir("lento"), c = await Anadir("ok");
        for (int i = 0; i < 200 && (a.Avance == null || b.Avance == null); i++) await Task.Delay(100);
        Assert.True(a.Avance != null && b.Avance != null && c.Estado == EstadoCola.Esperando, $"a {a.Estado} {a.Resultado} / b {b.Estado} {b.Resultado} / c {c.Estado}");
        cola.Pausar(a);
        await Hasta(() => c.Estado == EstadoCola.Terminada);
        Assert.Equal(EstadoCola.Pausada, a.Estado);
        cola.Continuar(a);
        await Hasta(() => a.Estado == EstadoCola.Terminada);
        Assert.Equal("mitad+resto", File.ReadAllText(Assert.Single(a.Resultado!.Archivos)));
        await cola.Cerrar();
        Assert.False(cola.HayActivas);
        Assert.Equal(2, Directory.EnumerateFileSystemEntries(banco.Destino).Count());
    }

    [Fact]
    public async Task Pausar_y_continuar_enseguida_no_arranca_dos_motores()
    {
        var a = await Anadir("lento");
        await Hasta(() => a.Avance != null);
        cola.Pausar(a);
        cola.Continuar(a);
        await Hasta(() => a.Estado == EstadoCola.Terminada);
        Assert.Single(Directory.EnumerateFileSystemEntries(banco.Destino));
    }

    [Fact]
    public async Task Quitar_borra_lo_que_esta_a_medias_pero_no_lo_terminado()
    {
        ElementoCola a = await Anadir("lento"), b = await Anadir("ok");
        await Hasta(() => a.Avance != null && b.Estado == EstadoCola.Terminada);
        cola.Quitar(a);
        cola.Quitar(b);
        await Hasta(() => Directory.GetDirectories(banco.Destino).Length == 0);
        Assert.Single(Directory.GetFiles(banco.Destino));
        Assert.False(cola.HayActivas);
    }

    [Fact]
    public async Task Una_fallida_se_puede_reintentar_en_otra_carpeta()
    {
        File.WriteAllText(banco.Destino, "no es una carpeta");
        var a = await Anadir("ok");
        await Hasta(() => a.Estado == EstadoCola.Fallida);
        Assert.Equal(Fallo.SinPermiso, a.Resultado!.Fallo);
        cola.Continuar(a, otroDestino: banco.Destino + " 2");
        await Hasta(() => a.Estado == EstadoCola.Terminada);
        Assert.StartsWith(banco.Destino + " 2", a.Resultado.Archivos[0]);
    }

    [Fact]
    public void Saca_los_enlaces_de_un_texto() =>
        Assert.Equal(["https://youtu.be/a", "https://x.com/b/status/1", "https://www.tiktok.com/@c/video/2"], Redes.LeerEnlaces(
            "https://youtu.be/a\r\nx.com/b/status/1\n\nMira esto: https://www.tiktok.com/@c/video/2.\nhttps://youtu.be/a\nsin enlace").Select(u => u.AbsoluteUri));
}
