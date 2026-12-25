using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public sealed class TarjetaHistorial(Entrada e, string miniatura, Func<string, string>? leer = null) : Observable
{
    public Entrada E => e;
    public string Titulo => e.Titulo;
    public string Dia => Textos.Dia(e.Fecha, DateTime.Now);
    public string Dato => Textos.Unir(e.Red, e.Formato, Textos.Tamano(e.Bytes));
    public string Autor => e.Autor.Length > 0 ? Tr("{0} en {1}", e.Autor, e.Red) : e.Red;
    public string Datos => string.Join("\n", new[] { e.Detalle, Textos.Unir(e.Formato, Textos.Tamano(e.Bytes)), Tr("Descargado a las {0}", Textos.Hora(e.Fecha)),
        e.Archivos.Count > 0 ? (leer ?? (r => Textos.Ruta(r)))(Path.GetDirectoryName(e.Archivos[0])!) : "" }.Where(t => t.Length > 0));
    public override string ToString() => $"{Titulo}. {Dato}" + (Falta ? ". " + Tr("El archivo ya no está") : "");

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

/// <param name="Id">Null es «Todo».</param>
public sealed record OpcionColeccion(long? Id, string Nombre, int Cuantas)
{
    public override string ToString() => Id is null ? Tr("Todo") : $"{Nombre} ({Cuantas})";
}

public sealed class ModeloHistorial : Observable
{
    const int Pagina = 60;
    static string Todas => Tr("Todas");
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
        AbrirOriginal = new(() => { if (Elegida is { } t) Carpetas.AbrirEnlace(t.E.Enlace); });
        CopiarArchivo = new(() => { if (Elegidas.SelectMany(t => t.E.Archivos).Where(File.Exists).ToArray() is { Length: > 0 } f) Carpetas.CopiarArchivos(f); });
        Quitar = new(() => Retirar(Elegidas));
        Borrar = new(BorrarElegidas);
        NuevaColeccion = new(() => { if (PedirNombre(Tr("Nueva colección"), "") is { } n) { servicios.Historial.CrearColeccion(n); Refrescar(); } });
        RenombrarColeccion = new(() =>
        {
            if (Coleccion is not { Id: { } id } c || PedirNombre(Tr("Cambiar el nombre"), c.Nombre) is not { } n) return;
            if (!servicios.Historial.RenombrarColeccion(id, n)) Aviso = Tr("Ya hay otra colección con ese nombre.");
            Refrescar();
        });
        BorrarColeccion = new(() =>
        {
            if (Coleccion is not { Id: { } id } c || !Confirmar(Tr("¿Deshacer la colección «{0}»?", c.Nombre), Tr("Sus descargas siguen en el historial y los archivos no se borran."), Tr("Deshacer"))) return;
            servicios.Historial.BorrarColeccion(id);
            Refrescar();
        });
    }

    public Orden Mas { get; }
    public Orden Abrir { get; }
    public Orden Ensenar { get; }
    public Orden OtroFormato { get; }
    public Orden CopiarEnlace { get; }
    public Orden CopiarArchivo { get; }
    public Orden AbrirOriginal { get; }
    /// <summary>Solo quita la anotación.</summary>
    public Orden Quitar { get; }
    /// <summary>Manda los archivos a la Papelera y quita la anotación.</summary>
    public Orden Borrar { get; }
    public Orden NuevaColeccion { get; }
    public Orden RenombrarColeccion { get; }
    public Orden BorrarColeccion { get; }

    // Las pone la ventana. Sin ella no se borra ni se crea nada.
    public Func<string, string, string, bool> Confirmar { get; set; } = (_, _, _) => false;
    public Func<string, string, string?> PedirNombre { get; set; } = (_, _) => null;
    public Action<IReadOnlyList<string>> ALaPapelera { get; set; } = _ => { };

    string aviso = "";
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }

    // ---------- Una o varias a la vez ----------
    IReadOnlyList<TarjetaHistorial> varias = [];
    /// <summary>Sobre lo que actúan el menú y los botones.</summary>
    public IReadOnlyList<TarjetaHistorial> Elegidas => varias.Count > 1 ? varias : Elegida is { } t ? [t] : [];
    /// <summary>La lista avisa de todo lo que hay marcado.</summary>
    public void Marcar(IEnumerable<TarjetaHistorial> cuales) { varias = [.. cuales]; Avisar(nameof(VariasElegidas)); Avisar(nameof(TextoVarias)); }
    public bool VariasElegidas => varias.Count > 1;
    public string TextoVarias => VariasElegidas ? Cuantos(varias.Count, "{0} descarga elegida", "{0} descargas elegidas") : "";

    void Retirar(IReadOnlyList<TarjetaHistorial> cuales)
    {
        if (cuales.Count == 0) return;
        int i = Entradas.IndexOf(cuales[0]);
        foreach (var t in cuales.ToArray()) { servicios.Historial.Quitar(t.E.Id); Entradas.Remove(t); }
        varias = [];
        Elegida = Entradas.Count == 0 ? null : Entradas[Math.Clamp(i, 0, Entradas.Count - 1)];
        LeerColecciones();
        Resumir();
    }

    void BorrarElegidas()
    {
        Aviso = "";
        var cuales = Elegidas;
        if (cuales.Count == 0) return;
        var archivos = cuales.SelectMany(t => t.E.Archivos).Where(File.Exists).ToArray();
        string titulo = cuales.Count == 1 ? Tr("¿Borrar «{0}»?", cuales[0].Titulo) : Cuantos(cuales.Count, "¿Borrar {0} descarga?", "¿Borrar {0} descargas?");
        string texto = archivos.Length == 0 ? Tr("Los archivos ya no están en su sitio. Solo se quita del historial.")
            : Cuantos(archivos.Length, "Se manda a la Papelera un archivo ({1}) y se quita del historial.", "Se mandan a la Papelera {0} archivos ({1}) y se quitan del historial.", Textos.Tamano(archivos.Sum(f => (double)new FileInfo(f).Length)));
        if (!Confirmar(titulo, texto, Tr("Borrar"))) return;
        ALaPapelera(archivos);
        // Lo que Windows no haya podido borrar sigue apuntado, para no perderle la pista.
        var fuera = cuales.Where(t => !t.E.Archivos.Any(File.Exists)).ToArray();
        Retirar(fuera);
        if (fuera.Length < cuales.Count) Aviso = Tr("No se ha borrado todo. Puede que algún archivo esté abierto en otro programa: ciérralo y vuelve a intentarlo.");
    }

    // ---------- Colecciones ----------
    static readonly OpcionColeccion Todo = new(null, "Todo", 0);
    public IReadOnlyList<OpcionColeccion> Colecciones { get; private set; } = [Todo];
    public bool HayColecciones => Colecciones.Count > 1;
    OpcionColeccion coleccion = Todo;
    public OpcionColeccion Coleccion { get => coleccion; set { if (value != null && Poner(ref coleccion, value)) { Avisar(nameof(EnColeccion)); Traer(0); } } }
    public bool EnColeccion => coleccion.Id != null;

    void LeerColecciones()
    {
        Colecciones = [Todo, .. servicios.Historial.Colecciones().Select(c => new OpcionColeccion(c.Id, c.Nombre, c.Cuantas))];
        coleccion = Colecciones.FirstOrDefault(c => c.Id == coleccion.Id) ?? Colecciones[0];
        foreach (var p in new[] { nameof(Colecciones), nameof(HayColecciones), nameof(Coleccion), nameof(EnColeccion), nameof(DondeEsta) }) Avisar(p);
    }

    /// <summary>«En las colecciones Recetas y Viajes», de la descarga elegida.</summary>
    public string DondeEsta => Elegida is not { } t || servicios.Historial.ColeccionesDe(t.E.Id) is not { Count: > 0 } en ? ""
        : Cuantos(en.Count, "En la colección {1}", "En las colecciones {1}", Textos.Unir(Colecciones.Where(c => c.Id is { } i && en.Contains(i)).Select(c => c.Nombre)));

    /// <summary>Si todas las elegidas están ya en esa colección.</summary>
    public bool Estan(long id) => Elegidas.Count > 0 && Elegidas.All(t => servicios.Historial.ColeccionesDe(t.E.Id).Contains(id));

    /// <summary>Mete las elegidas en una colección o, si ya están todas, las saca.</summary>
    public void Alternar(long id)
    {
        bool sacar = Estan(id);
        foreach (var t in Elegidas) if (sacar) servicios.Historial.Sacar(id, t.E.Id); else servicios.Historial.Meter(id, t.E.Id);
        LeerColecciones();
        if (EnColeccion) Traer(0);
    }

    public void MeterEnNueva()
    {
        var cuales = Elegidas;
        if (cuales.Count == 0 || PedirNombre(Tr("Nueva colección"), "") is not { } n || servicios.Historial.CrearColeccion(n) is not { } id) return;
        foreach (var t in cuales) servicios.Historial.Meter(id, t.E.Id);
        LeerColecciones();
    }

    public ObservableCollection<TarjetaHistorial> Entradas { get; } = [];
    public IReadOnlyList<string> Redes { get; private set; } = [Todas];
    public bool HayRedes => Redes.Count > 1;
    public bool HayMas { get; private set; }
    public string Resumen { get; private set; } = "";
    public bool Vacio => Entradas.Count == 0;
    bool ColeccionVacia => EnColeccion && coleccion.Cuantas == 0;
    public string TituloVacio => ColeccionVacia ? Tr("Esta colección está vacía") : texto.Trim().Length > 0 || red.Length > 0 ? Tr("No hay nada con esa búsqueda") : Tr("Todavía no has descargado nada");
    public string TextoVacio => ColeccionVacia ? Tr("Elige «Todo», pulsa con el botón derecho en una descarga y añádela.") : texto.Trim().Length > 0 || red.Length > 0 ? Tr("Prueba con otra palabra o elige «Todas».") : Tr("Lo que descargues quedará apuntado aquí para volver a encontrarlo.");

    string texto = "";
    public string Texto { get => texto; set { if (Poner(ref texto, value)) _ = Esperar(); } }
    /// <summary>Vacía son todas.</summary>
    string red = "";
    public string Red { get => red.Length == 0 ? Todas : red; set { if (value != null && Poner(ref red, value == Todas ? "" : value)) Traer(0); } }
    TarjetaHistorial? elegida;
    public TarjetaHistorial? Elegida { get => elegida; set { if (Poner(ref elegida, value)) { Avisar(nameof(HayElegida)); Aviso = ""; Avisar(nameof(DondeEsta)); } } }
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
        if (!Redes.Contains(red)) red = "";
        Avisar(nameof(Redes));
        Avisar(nameof(HayRedes));
        Avisar(nameof(Red));
        LeerColecciones();
        Traer(0);
    }

    void Traer(int desde)
    {
        long? antes = elegida?.E.Id;
        var pagina = servicios.Historial.Buscar(texto, red.Length == 0 ? null : red, Pagina + 1, desde, coleccion.Id);
        if (desde == 0) Entradas.Clear();
        foreach (var e in pagina.Take(Pagina))
        {
            var t = new TarjetaHistorial(e, servicios.Historial.Miniatura(e.Id), servicios.Leer);
            Entradas.Add(t);
            _ = t.Cargar();
        }
        if (desde == 0) varias = [];
        HayMas = pagina.Count > Pagina;
        if (desde == 0) Elegida = Entradas.FirstOrDefault(t => t.E.Id == antes) ?? Entradas.FirstOrDefault();
        Resumir();
    }

    void Resumir()
    {
        var (n, b) = servicios.Historial.EsteMes(DateTime.Now);
        Resumen = n == 0 ? Tr("Ninguna descarga este mes") : Cuantos(n, "{0} descarga este mes, {1}", "{0} descargas este mes, {1}", Textos.Tamano(b).Replace(' ', '\u00a0'));
        foreach (var p in new[] { nameof(Resumen), nameof(HayMas), nameof(Vacio), nameof(TituloVacio), nameof(TextoVacio) }) Avisar(p);
    }
}
