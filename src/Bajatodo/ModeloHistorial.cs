using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using Bajatodo.Nucleo;

namespace Bajatodo;

public sealed class TarjetaHistorial(Entrada e, string miniatura) : Observable
{
    public Entrada E => e;
    public string Titulo => e.Titulo;
    public string Dia => Textos.Dia(e.Fecha, DateTime.Now);
    public string Dato => $"{e.Red}, {e.Formato}, {Textos.Tamano(e.Bytes)}";
    public string Autor => e.Autor.Length > 0 ? $"{e.Autor} en {e.Red}" : e.Red;
    public string Datos => string.Join("\n", new[] { e.Detalle, $"{e.Formato}, {Textos.Tamano(e.Bytes)}", $"Descargado a las {e.Fecha:H:mm}",
        e.Archivos.Count > 0 ? Textos.Ruta(Path.GetDirectoryName(e.Archivos[0])!) : "" }.Where(t => t.Length > 0));
    public override string ToString() => $"{Titulo}. {Dato}{(Falta ? ". El archivo ya no está" : "")}";

    ImageSource? imagen;
    public ImageSource? Imagen { get => imagen; private set => Poner(ref imagen, value); }
    bool falta;
    public bool Falta { get => falta; private set { if (Poner(ref falta, value)) Avisar(); } }
    public string? Primero => e.Archivos.FirstOrDefault(File.Exists);

    /// <summary>Mira el disco sin parar la pantalla: el destino puede ser una unidad lenta o desconectada.</summary>
    public async Task Cargar()
    {
        var (i, f) = await Task.Run(() =>
        {
            try { return (File.Exists(miniatura) ? Imagenes.Leer(File.ReadAllBytes(miniatura), 480) : null, Primero is null); }
            catch (IOException) { return (null, Primero is null); }
        });
        Imagen = i;
        Falta = f;
    }
}

public sealed class ModeloHistorial : Observable
{
    const int Pagina = 60;
    const string Todas = "Todas";
    readonly Servicios servicios;
    int vuelta;

    public ModeloHistorial(Servicios s, Action<string> buscarEnlace)
    {
        servicios = s;
        Mas = new(() => Traer(Entradas.Count));
        Abrir = new(() => { if (Elegida is { } t) { if (t.Primero is { } f) Carpetas.Abrir(f); else buscarEnlace(t.E.Enlace); } });
        Ensenar = new(() => { if (Elegida is { } t) Carpetas.Ensenar(t.Primero ?? t.E.Archivos.FirstOrDefault() ?? ""); });
        OtroFormato = new(() => { if (Elegida is { } t) buscarEnlace(t.E.Enlace); });
        CopiarEnlace = new(() => { if (Elegida is { } t) Carpetas.Copiar(t.E.Enlace); });
        Quitar = new(() =>
        {
            if (Elegida is not { } t) return;
            int i = Entradas.IndexOf(t);
            servicios.Historial.Quitar(t.E.Id);
            Entradas.Remove(t);
            Elegida = Entradas.Count == 0 ? null : Entradas[Math.Min(i, Entradas.Count - 1)];
            Resumir();
        });
    }

    public Orden Mas { get; }
    public Orden Abrir { get; }
    public Orden Ensenar { get; }
    public Orden OtroFormato { get; }
    public Orden CopiarEnlace { get; }
    public Orden Quitar { get; }

    public ObservableCollection<TarjetaHistorial> Entradas { get; } = [];
    public IReadOnlyList<string> Redes { get; private set; } = [Todas];
    public bool HayRedes => Redes.Count > 1;
    public bool HayMas { get; private set; }
    public string Resumen { get; private set; } = "";
    public bool Vacio => Entradas.Count == 0;
    public string TituloVacio => texto.Trim().Length > 0 || red != Todas ? "No hay nada con esa búsqueda" : "Todavía no has descargado nada";
    public string TextoVacio => texto.Trim().Length > 0 || red != Todas ? "Prueba con otra palabra o elige «Todas»." : "Lo que descargues quedará apuntado aquí para volver a encontrarlo.";

    string texto = "";
    public string Texto { get => texto; set { if (Poner(ref texto, value)) _ = Esperar(); } }
    string red = Todas;
    public string Red { get => red; set { if (value != null && Poner(ref red, value)) Traer(0); } }
    TarjetaHistorial? elegida;
    public TarjetaHistorial? Elegida { get => elegida; set { if (Poner(ref elegida, value)) Avisar(nameof(HayElegida)); } }
    public bool HayElegida => elegida != null;

    async Task Esperar()
    {
        int esta = ++vuelta;
        await Task.Delay(200); // Mientras se escribe no se busca con cada letra.
        if (esta == vuelta) Traer(0);
    }

    public void Refrescar()
    {
        Redes = [Todas, .. servicios.Historial.Redes()];
        if (!Redes.Contains(red)) red = Todas;
        Avisar(nameof(Redes));
        Avisar(nameof(HayRedes));
        Avisar(nameof(Red));
        Traer(0);
    }

    void Traer(int desde)
    {
        long? antes = elegida?.E.Id;
        var pagina = servicios.Historial.Buscar(texto, red == Todas ? null : red, Pagina + 1, desde);
        if (desde == 0) Entradas.Clear();
        foreach (var e in pagina.Take(Pagina))
        {
            var t = new TarjetaHistorial(e, servicios.Historial.Miniatura(e.Id));
            Entradas.Add(t);
            _ = t.Cargar();
        }
        HayMas = pagina.Count > Pagina;
        if (desde == 0) Elegida = Entradas.FirstOrDefault(t => t.E.Id == antes) ?? Entradas.FirstOrDefault();
        Resumir();
    }

    void Resumir()
    {
        var (n, b) = servicios.Historial.EsteMes(DateTime.Now);
        Resumen = n == 0 ? "Ninguna descarga este mes" : $"{n.ToString("N0", CultureInfo.GetCultureInfo("es-ES"))} {(n == 1 ? "descarga" : "descargas")} este mes, {Textos.Tamano(b)}";
        foreach (var p in new[] { nameof(Resumen), nameof(HayMas), nameof(Vacio), nameof(TituloVacio), nameof(TextoVacio) }) Avisar(p);
    }
}
