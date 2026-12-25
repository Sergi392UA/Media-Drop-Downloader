using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Lo que comparten las tres pantallas.</summary>
public sealed class Servicios : IDisposable
{
    readonly ArchivoAjustes archivo;
    readonly string? destinoFijo;
    readonly string programa, temporal;

    public Servicios(Ubicaciones sitio, string? destinoFijo = null, Func<Motores, Actualizador>? actualizador = null, string? carpetaNavegadores = null, FrenoRedes? freno = null, ActualizadorApp? version = null)
    {
        this.destinoFijo = destinoFijo;
        Sitio = sitio;
        programa = sitio.Programa;
        temporal = sitio.Temporal;
        archivo = new(sitio);
        Ajustes = archivo.Leer();
        Motores = new(sitio, freno);
        Historial = new(sitio);
        Sesiones = new(sitio, new(carpetaNavegadores));
        Registro = new(sitio);
        Actualizador = actualizador?.Invoke(Motores) ?? new(Motores);
        Version = version ?? new(AppContext.BaseDirectory);
    }

    public Motores Motores { get; }
    public Historial Historial { get; }
    public Sesiones Sesiones { get; }
    public Registro Registro { get; }
    public Actualizador Actualizador { get; }
    /// <summary>El de la propia aplicación.</summary>
    public ActualizadorApp Version { get; }
    public Ubicaciones Sitio { get; }
    /// <summary>Con qué se ha abierto la aplicación, para volver a abrirla igual al actualizarla.</summary>
    public IReadOnlyList<string> Argumentos { get; init; } = [];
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
    /// <summary>Para apuntar una carpeta de modo que siga valiendo si se mueve el programa o cambia la letra del USB.</summary>
    public RutaGuardada Guardada(string ruta) => RutaGuardada.De(ruta, programa);
    public string Resolver(RutaGuardada r) => r.Resolver(programa);
    public string Destino => destinoFijo ?? Ajustes.Carpeta?.Resolver(programa) ?? PorDefecto;
    public string DestinoDe(string red) => Ajustes.SubcarpetaPorRed ? Path.Combine(Destino, Nombres.Seguro(red)) : Destino;

    // ---------- Colecciones ----------
    /// <summary>
    /// La carpeta de una lista, dentro de la de su red. Si ya la tiene y sigue ahí, es esa, aunque se le haya cambiado el nombre
    /// a la colección. Dos listas que se llaman igual no comparten carpeta.
    /// </summary>
    public string CarpetaDe(OrigenColeccion o, Coleccion? c)
    {
        if (c?.Carpeta is { } suya && Directory.Exists(suya)) return suya;
        var ocupadas = Historial.Colecciones().Where(x => x.Id != c?.Id && x.Carpeta != null).Select(x => x.Carpeta!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string b = Path.Combine(DestinoDe(o.Red), Nombres.Seguro(o.Nombre, 60));
        for (int n = 1; ; n++) if ((n == 1 ? b : $"{b} ({n})") is var f && !ocupadas.Contains(f)) return f;
    }

    /// <summary>Lo que se ha pedido de cada colección y está en la cola: todavía no se puede decir que falte.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<(long Coleccion, string Clave), byte> EnCola { get; } = new();

    readonly Lock escribiendoLista = new();
    /// <summary>Escribe o vuelve a escribir la lista de reproducción de una colección. Devuelve dónde.</summary>
    public string EscribirLista(Coleccion c)
    {
        string carpeta = c.Carpeta ?? Destino, archivo = Path.Combine(carpeta, Nombres.Seguro(c.Carpeta is null ? c.Nombre : Path.GetFileName(carpeta), 80) + ".m3u8");
        lock (escribiendoLista) ListaM3u.Guardar(archivo, ListaM3u.Texto(Historial.DeColeccion(c.Id), carpeta));
        return archivo;
    }

    /// <summary>Si la colección tiene su lista de reproducción, la pone al día. Que no se pueda no estropea nada de lo demás.</summary>
    public void PonerListaAlDia(long coleccion)
    {
        if (Historial.Coleccion(coleccion) is not { ConLista: true } c) return;
        try { EscribirLista(c); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registro.Anotar("No se ha podido escribir la lista de reproducción", e.Message); }
    }

    /// <summary>Para escuchar en orden: una lista de usar y tirar, con las rutas completas.</summary>
    /// <param name="wpl">En el formato de Microsoft en vez de .m3u8.</param>
    public string ListaTemporal(Coleccion c, IReadOnlyList<Entrada> entradas, bool wpl)
    {
        QuitarListasTemporales();
        string archivo = Path.Combine(temporal, "playlist", Nombres.Seguro(c.Nombre, 60) + (wpl ? ".wpl" : ".m3u8"));
        lock (escribiendoLista) ListaM3u.Guardar(archivo, wpl ? ListaM3u.Wpl(c.Nombre, entradas) : ListaM3u.Texto(entradas, null));
        return archivo;
    }

    /// <summary>El reproductor ya la ha leído al abrirla.</summary>
    public void QuitarListasTemporales() { try { Directory.Delete(Path.Combine(temporal, "playlist"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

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
