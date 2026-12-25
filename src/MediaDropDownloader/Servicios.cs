using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Lo que comparten las tres pantallas.</summary>
public sealed class Servicios : IDisposable
{
    readonly ArchivoAjustes archivo;
    readonly string? destinoFijo;
    readonly string programa;

    public Servicios(Ubicaciones sitio, string? destinoFijo = null, Func<Motores, Actualizador>? actualizador = null, string? carpetaNavegadores = null, FrenoRedes? freno = null)
    {
        this.destinoFijo = destinoFijo;
        programa = sitio.Programa;
        archivo = new(sitio);
        Ajustes = archivo.Leer();
        Motores = new(sitio, freno);
        Historial = new(sitio);
        Sesiones = new(sitio, new(carpetaNavegadores));
        Registro = new(sitio);
        Actualizador = actualizador?.Invoke(Motores) ?? new(Motores);
    }

    public Motores Motores { get; }
    public Historial Historial { get; }
    public Sesiones Sesiones { get; }
    public Registro Registro { get; }
    public Actualizador Actualizador { get; }
    public Ajustes Ajustes { get; private set; }
    public event Action? CambioAjustes;

    public void Cambiar(Func<Ajustes, Ajustes> como)
    {
        Ajustes = como(Ajustes);
        navegador = null;
        try { archivo.Guardar(Ajustes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registro.Anotar("No se han podido guardar los ajustes", e.Message); }
        CambioAjustes?.Invoke();
    }

    /// <summary>Junto al programa: así todo va en la misma carpeta, también en un USB.</summary>
    public string PorDefecto => Path.Combine(programa, "downloads");
    public string DescargasDeWindows => Path.Combine(Carpetas.Descargas(), "Media Drop Downloader");
    /// <summary>Una carpeta escrita para leerla. Si está dentro del programa, empieza por la suya.</summary>
    public string Leer(string ruta) => Textos.Ruta(ruta.StartsWith(programa + "\\", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(programa) + ruta[programa.Length..] : ruta);
    public string Destino => destinoFijo ?? Ajustes.Carpeta?.Resolver(programa) ?? PorDefecto;
    public string DestinoDe(string red) => Ajustes.SubcarpetaPorRed ? Path.Combine(Destino, Nombres.Seguro(red)) : Destino;

    /// <summary>Qué se sabe de la sesión en esa red y con qué se usaría.</summary>
    public (EstadoSesion Estado, Sesion? Origen) Sesion(Red red)
    {
        navegador = null; // Puede que se haya instalado o quitado uno.
        var e = Sesiones.Estado(Ajustes, red);
        return (e, e is EstadoSesion.Disponible or EstadoSesion.Posible ? Sesiones.Origen(Ajustes) : null);
    }

    public bool UsaArchivo => Ajustes.ArchivoCookies != null;
    public string TextoUsarSesion => UsaArchivo ? Tr("Usar mi archivo de cookies") : Tr("Usar mi sesión de {0}", NombreNavegador);
    string? navegador;
    /// <summary>De dónde sale la sesión, para los mensajes. Null si es un archivo de cookies.</summary>
    public string? NombreNavegador => UsaArchivo ? null : navegador ??= Sesiones.Elegido(Ajustes)?.Nombre ?? "tu navegador";
    public bool SiempreConSesion(string red) => Ajustes.RedesConSesion.Contains(red);
    public void PonerSiempre(string red, bool si) =>
        Cambiar(a => a with { RedesConSesion = [.. a.RedesConSesion.Where(r => r != red), .. si ? new[] { red } : []] });

    public bool PonerArchivoCookies(string? archivo)
    {
        if (archivo != null && !Sesiones.EsCookiesTxt(archivo)) return false;
        Cambiar(a => a with { ArchivoCookies = archivo is null ? null : RutaGuardada.De(archivo, programa) });
        return true;
    }

    /// <summary>Cambia la carpeta si se puede escribir en ella; si no, devuelve false y no cambia nada.</summary>
    public bool CambiarDestino(string? carpeta)
    {
        if (carpeta is null) { Cambiar(a => a with { Carpeta = null }); return true; }
        try { Directory.CreateDirectory(carpeta); new CarpetaTemporal(carpeta).Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        Cambiar(a => a with { Carpeta = RutaGuardada.De(carpeta, programa) });
        return true;
    }

    public void Dispose() => Historial.Dispose();
}
