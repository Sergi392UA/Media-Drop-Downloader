using System.IO;
using Bajatodo.Nucleo;

namespace Bajatodo;

/// <summary>Lo que comparten las tres pantallas.</summary>
public sealed class Servicios : IDisposable
{
    readonly ArchivoAjustes archivo;
    readonly string? destinoFijo;
    readonly string programa;

    public Servicios(Ubicaciones sitio, string? destinoFijo = null, Func<Motores, Actualizador>? actualizador = null, string? carpetaFirefox = null, FrenoRedes? freno = null)
    {
        this.destinoFijo = destinoFijo;
        programa = sitio.Programa;
        archivo = new(sitio);
        Ajustes = archivo.Leer();
        Motores = new(sitio, freno);
        Historial = new(sitio);
        Sesiones = new(sitio, carpetaFirefox);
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
        try { archivo.Guardar(Ajustes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registro.Anotar("No se han podido guardar los ajustes", e.Message); }
        CambioAjustes?.Invoke();
    }

    public string PorDefecto => Path.Combine(Carpetas.Descargas(), "Bajatodo");
    public string JuntoAlPrograma => Path.Combine(programa, "descargas");
    public string Destino => destinoFijo ?? Ajustes.Carpeta?.Resolver(programa) ?? PorDefecto;
    public string DestinoDe(string red) => Ajustes.SubcarpetaPorRed ? Path.Combine(Destino, Nombres.Seguro(red)) : Destino;

    /// <summary>Qué se sabe de la sesión en esa red y con qué se usaría.</summary>
    public (EstadoSesion Estado, Sesion? Origen) Sesion(Red red)
    {
        var e = Sesiones.Estado(Ajustes, red);
        return (e, e is EstadoSesion.Disponible or EstadoSesion.Posible ? Sesiones.Origen(Ajustes) : null);
    }

    public bool UsaArchivo => Ajustes.ArchivoCookies != null;
    public string TextoUsarSesion => UsaArchivo ? "Usar mi archivo de cookies" : "Usar mi sesión de Firefox";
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
