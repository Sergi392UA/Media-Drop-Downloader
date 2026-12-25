namespace MediaDropDownloader.Core;

public enum EstadoCola { Esperando, Descargando, Pausada, Terminada, Fallida }

/// <summary>Una descarga de la cola. Avisa de cada cambio con <see cref="Cambio"/>, desde cualquier hilo.</summary>
public sealed class ElementoCola
{
    internal ElementoCola(Busqueda b, Opciones o, string destino) { Busqueda = b; Opciones = o; Destino = destino; }

    public Busqueda Busqueda { get; internal set; }
    public Opciones Opciones { get; internal set; }
    public string Destino { get; internal set; }
    public EstadoCola Estado { get; internal set; }
    public Avance? Avance { get; internal set; }
    public Descarga? Resultado { get; internal set; }
    public event Action? Cambio;

    /// <summary>Se está grabando un directo: no se pausa, se para y se guarda.</summary>
    public bool Grabando => Busqueda.Mejor.Directo && Estado == EstadoCola.Descargando;

    // El estado es lo que ha pedido el usuario; EnMarcha, si el motor sigue vivo. Al pausar tardan un
    // momento en coincidir, y no se puede volver a arrancar hasta que el anterior haya terminado.
    internal bool EnMarcha, Quitado;
    internal DescargaActiva? Descarga;
    internal Action<ElementoCola>? AlTerminar;
    internal CancellationTokenSource? Testigo;
    internal void Avisar() => Cambio?.Invoke();
}

/// <summary>Reparte las descargas: como mucho <c>aLaVez</c> al mismo tiempo y en orden de llegada.</summary>
public sealed class Cola(Motores motores, int aLaVez = 2)
{
    /// <summary>Se puede cambiar en marcha: al subirlo arrancan más; al bajarlo, las que hay terminan.</summary>
    public int ALaVez { get => aLaVez; set { aLaVez = Math.Clamp(value, 1, 4); Arrancar(); } }

    bool detenida;
    /// <summary>Mientras se actualizan los motores no arranca nada nuevo.</summary>
    public bool Detenida { get => detenida; set { detenida = value; if (!value) Arrancar(); } }
    public bool HayGrabaciones { get { lock (elementos) return elementos.Any(e => e.Grabando); } }
    public bool HayEnMarcha { get { lock (elementos) return elementos.Any(e => e.EnMarcha); } }

    readonly List<ElementoCola> elementos = [];

    /// <summary>Hay algo que se cortaría al cerrar. Lo que está en pausa sin haber empezado sigue igual la próxima vez.</summary>
    public bool SeCortaria { get { lock (elementos) return elementos.Any(e => e.EnMarcha || e.Estado == EstadoCola.Esperando || e.Estado == EstadoCola.Pausada && e.Descarga != null); } }

    public bool HayActivas { get { lock (elementos) return elementos.Any(e => e.EnMarcha || e.Estado is EstadoCola.Esperando or EstadoCola.Pausada); } }

    /// <param name="alTerminar">Se llama al acabar, bien o mal, mientras todavía cuenta como activa: cerrar la aplicación lo espera.</param>
    /// <param name="enPausa">No arranca hasta que se continúe.</param>
    public ElementoCola Anadir(Busqueda b, Opciones o, string destino, Action<ElementoCola>? alTerminar = null, bool enPausa = false)
    {
        var e = new ElementoCola(b, o, destino) { AlTerminar = alTerminar, Estado = enPausa ? EstadoCola.Pausada : EstadoCola.Esperando };
        lock (elementos) elementos.Add(e);
        return e;
    }

    /// <summary>Arranca lo que quepa. Se llama después de <see cref="Anadir"/>, cuando ya hay quien escuche los avisos.</summary>
    public void Arrancar()
    {
        List<ElementoCola> nuevos = [];
        if (detenida) return;
        lock (elementos)
        {
            int van = elementos.Count(x => x.EnMarcha && !x.Busqueda.Mejor.Directo);
            foreach (var e in elementos.Where(e => e.Estado == EstadoCola.Esperando && !e.EnMarcha).ToArray())
            {
                // Un directo puede durar horas: no ocupa sitio ni espera turno.
                if (!e.Busqueda.Mejor.Directo && van++ >= aLaVez) continue;
                e.EnMarcha = true;
                e.Estado = EstadoCola.Descargando;
                e.Resultado = null;
                e.Testigo = new();
                nuevos.Add(e);
            }
        }
        foreach (var e in nuevos) { e.Avisar(); _ = Task.Run(() => Ejecutar(e)); }
    }

    async Task Ejecutar(ElementoCola e)
    {
        Descarga? r = null;
        List<ElementoCola> paradas = [];
        try
        {
            if (e.Busqueda.Mejor.SinAbrir) r = await Abrir(e);
            // Se prepara dentro del cerrojo: podrían quitarla de la cola en este momento.
            lock (elementos) if (r is null && !e.Quitado) e.Descarga ??= motores.Preparar(e.Busqueda, e.Opciones, e.Destino);
            r ??= await (e.Descarga ?? throw new OperationCanceledException()).Continuar(v => { if (e.Estado == EstadoCola.Descargando) { e.Avance = v; e.Avisar(); } }, e.Testigo!.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception x) { r = new(Fallo.Desconocido, Fallos.Limpiar(x.Message), []); }
        if (r != null)
        {
            e.Resultado = r;
            // El archivo ya está guardado: que falle lo de después no convierte la descarga en un error.
            try { e.AlTerminar?.Invoke(e); } catch (Exception) { }
        }
        lock (elementos)
        {
            e.EnMarcha = false;
            e.Testigo!.Dispose();
            e.Testigo = null;
            if (r != null) e.Estado = r.Fallo == Fallo.Ninguno ? EstadoCola.Terminada : EstadoCola.Fallida;
            if (e.Quitado || e.Estado == EstadoCola.Terminada) Soltar(e);
            // La red ha pedido parar: lo que quede de ella se deja en pausa, en vez de ir fallando de una en una.
            if (r?.Fallo == Fallo.DemasiadasPeticiones)
                foreach (var x in elementos.Where(x => x.Estado == EstadoCola.Esperando && x.Busqueda.Red.Nombre == e.Busqueda.Red.Nombre)) { x.Estado = EstadoCola.Pausada; paradas.Add(x); }
        }
        e.Avisar();
        foreach (var x in paradas) x.Avisar();
        Arrancar();
    }

    /// <summary>Busca la publicación de una lista cuando le toca. Devuelve null si ya se puede descargar.</summary>
    async Task<Descarga?> Abrir(ElementoCola e)
    {
        var b = await motores.Abrir(e.Busqueda, e.Testigo!.Token);
        var a = b.Mejor;
        if (a.Fallo != Fallo.Ninguno || a.EsLista) return new(a.EsLista ? Fallo.EsLista : a.Fallo, a.Detalle, []);
        var o = e.Opciones;
        // El formato es común a toda la lista: a lo que no tiene vídeo se le da lo que tenga.
        if (o.Tipo == TipoDescarga.Video && !a.TieneVideo) o = o with { Tipo = a.TieneImagenes && !a.TieneAudio ? TipoDescarga.Imagen : TipoDescarga.Audio };
        else if (o.Tipo == TipoDescarga.Audio && !a.TieneAudio) return new(Fallo.SinContenido, "", []);
        if (o.Cancion is { } c) b = b with { Mejor = a with { Titulo = c.Titulo, Autor = c.Artista, Album = c.Album ?? a.Album, Pista = c.Pista ?? a.Pista } };
        lock (elementos) { e.Busqueda = b; e.Opciones = o; }
        e.Avisar();
        return null;
    }

    static void Soltar(ElementoCola e) { e.Descarga?.Dispose(); e.Descarga = null; }

    /// <summary>Termina de grabar un directo. Se guarda lo que lleva.</summary>
    public void Parar(ElementoCola e) { lock (elementos) if (e.EnMarcha) e.Descarga?.Parar(); }

    public void Pausar(ElementoCola e)
    {
        lock (elementos)
        {
            if (e.Grabando || e.Estado is not (EstadoCola.Esperando or EstadoCola.Descargando)) return;
            e.Estado = EstadoCola.Pausada;
            e.Testigo?.Cancel();
        }
        e.Avisar();
        Arrancar();
    }

    /// <summary>Continúa una descarga en pausa o reintenta una fallida, si hace falta con otras opciones o en otra carpeta.</summary>
    public void Continuar(ElementoCola e, Opciones? otras = null, string? otroDestino = null, Sesion? sesion = null)
    {
        lock (elementos)
        {
            if (e.Estado is not (EstadoCola.Pausada or EstadoCola.Fallida)) return;
            if (!e.EnMarcha && (otras != null || otroDestino != null || sesion != null))
            {
                Soltar(e); // Lo que haya a medias es de otro formato o está en otra carpeta.
                e.Opciones = otras ?? e.Opciones;
                if (sesion != null) e.Busqueda = e.Busqueda with { Sesion = sesion };
                e.Destino = otroDestino ?? e.Destino;
                e.Avance = null;
            }
            e.Estado = EstadoCola.Esperando;
        }
        e.Avisar();
        Arrancar();
    }

    /// <summary>La saca de la cola y borra lo que hubiera a medias. Los archivos ya terminados no se tocan.</summary>
    public void Quitar(ElementoCola e)
    {
        lock (elementos)
        {
            elementos.Remove(e);
            e.Quitado = true;
            if (e.EnMarcha) e.Testigo?.Cancel(); else Soltar(e);
        }
        Arrancar();
    }

    /// <summary>Para todo y espera a que se borren los restos, para cerrar la aplicación.</summary>
    public async Task Cerrar()
    {
        ElementoCola[] todos;
        lock (elementos) todos = [.. elementos];
        // Las grabaciones no se pueden repetir: se guardan antes de cerrar. Rehacer un vídeo largo lleva su tiempo.
        var directos = todos.Where(e => e.Grabando).ToArray();
        for (int i = 0; i < 6000 && directos.Any(e => e.EnMarcha); i++) { foreach (var e in directos) Parar(e); await Task.Delay(100); }
        foreach (var e in todos.Reverse()) Quitar(e); // Al revés, para que no arranquen las que esperan.
        // Con el cerrojo: una descarga deja de estar en marcha un momento antes de borrar su carpeta, y hay que esperar también a eso.
        bool Quedan() { lock (elementos) return todos.Any(e => e.EnMarcha); }
        for (int i = 0; i < 50 && Quedan(); i++) await Task.Delay(100);
    }
}
