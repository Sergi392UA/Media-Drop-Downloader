using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>La ventana: qué sección se ve y cómo se hablan entre ellas.</summary>
public sealed class ModeloPrincipal : Observable
{
    readonly Servicios servicios;
    int seccion;

    public ModeloPrincipal(Servicios s, Func<string?> leerPortapapeles)
    {
        servicios = s;
        Descargar = new(s, leerPortapapeles);
        Historial = new(s, enlace => { EnDescargar = true; _ = Descargar.BuscarEnlace(enlace); });
        Ajustes = new(s, () => Descargar.Cola);
        Historial.BuscarNuevas = enlace => { EnDescargar = true; _ = Descargar.BuscarNuevas(enlace); };
        Historial.PedirLoQueFalta = Descargar.PedirLoQueFalta;
        Descargar.VerColeccion = id => { EnHistorial = true; Historial.AbrirColeccion(id); };
        // Si no se está viendo, se lee al entrar.
        Descargar.AlGuardar += () => { if (EnHistorial) Historial.Refrescar(); };
        Ajustes.PropertyChanged += (_, _) => { Avisar(nameof(EstadoMotores)); Avisar(nameof(FechaMotores)); Avisar(nameof(EstadoEntero)); };
        Ajustes.Version.PropertyChanged += (_, _) => { Avisar(nameof(EstadoVersion)); Avisar(nameof(EstadoEntero)); };
        Ajustes.Version.PausarDescargas = Descargar.PausarParaActualizar;
        Ajustes.Version.AlTraerHistorial = () => Historial.Refrescar();
        IrAAjustes = Descargar.IrAAjustes = new(() => EnAjustes = true);
    }

    public ModeloDescargar Descargar { get; }
    public ModeloHistorial Historial { get; }
    public ModeloAjustes Ajustes { get; }
    public Orden IrAAjustes { get; }

    public bool EnDescargar { get => seccion == 0; set => Ir(value, 0); }
    public bool EnHistorial { get => seccion == 1; set => Ir(value, 1); }
    public bool EnAjustes { get => seccion == 2; set => Ir(value, 2); }

    void Ir(bool si, int cual)
    {
        if (!si || seccion == cual) return;
        seccion = cual;
        Avisar(nameof(EnDescargar)); Avisar(nameof(EnHistorial)); Avisar(nameof(EnAjustes));
        if (cual == 1) Historial.Refrescar();
        if (cual == 2) _ = Ajustes.LeerSesiones();
        if (cual == 2 && Ajustes.Motores.Any(f => !f.Leida)) _ = Ajustes.LeerVersiones();
    }

    /// <summary>Lo que ya estaba escrito se vuelve a escribir. Lo demás se traduce al enseñarlo.</summary>
    public void CambiarIdioma() { Descargar.CambiarIdioma(); Historial.Etiquetas.CambiarIdioma(); Historial.Refrescar(); Ajustes.CambiarIdioma(); Avisar(); }

    public void Anotar(string que) => servicios.Registro.Anotar(que, "");

    /// <summary>Para todo y deja la carpeta temporal vacía.</summary>
    public async Task Cerrar()
    {
        Descargar.Cancelar.Execute(null);
        await Task.WhenAll(Ajustes.Cerrar(), Descargar.Cola.Cerrar());
        await servicios.Motores.Cerrar();
        await Descargar.VistasBorradas;
        servicios.QuitarListasTemporales();
    }

    public string EstadoMotores => Ajustes.EstadoCorto;
    public string FechaMotores => Ajustes.Comprobado;
    public string EstadoVersion => Ajustes.Version.EstadoCorto;
    public string EstadoEntero => Textos.Unir(EstadoVersion, EstadoMotores);
}
