using System.Collections.ObjectModel;
using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>La pantalla Descargar: la caja de enlaces, la ficha y la cola. No sabe nada de ventanas, para poder probarla.</summary>
public sealed class ModeloDescargar : Observable
{
    readonly Servicios servicios;
    readonly Func<string?> leerPortapapeles;
    CancellationTokenSource? busqueda;
    string buscado = "";
    readonly SynchronizationContext? pantalla = SynchronizationContext.Current;

    public ModeloDescargar(Servicios servicios, Func<string?> leerPortapapeles)
    {
        this.servicios = servicios;
        this.leerPortapapeles = leerPortapapeles;
        Cola = new(servicios.Motores, servicios.Ajustes.ALaVez);
        servicios.CambioAjustes += () =>
        {
            if (Cola.ALaVez != servicios.Ajustes.ALaVez) Cola.ALaVez = servicios.Ajustes.ALaVez;
            Avisar(nameof(SeGuardaEn));
        };
        Buscar = new(() => _ = Lanzar());
        AbrirLista = new(() => { if (Actual is { EsLista: true } f) Abrir(f); });
        Cancelar = new(() => { busqueda?.Cancel(); Olvidar(); Fichas = []; Indice = 0; buscado = ""; Avisar(); });
        Reintentar = new(() => { if (Actual is { } f) _ = BuscarFicha(f, busqueda!.Token); });
        UsarSesion = new(() =>
        {
            if (Actual is not { SeOfreceSesion: true } f) return;
            if (f.Siempre) servicios.PonerSiempre(f.Red, true);
            _ = BuscarFicha(f, busqueda!.Token, conSesion: true);
        });
        ElegirFragmento = new(() => { if (Actual is { VerFragmento: true } f) AbrirFragmento(f); });
        CopiarDetalle = new(() => Carpetas.Copiar(Actual?.Detalle ?? ""));
        Anterior = new(() => Indice = Math.Max(0, Indice - 1));
        Siguiente = new(() => Indice = Math.Min(Fichas.Count - 1, Indice + 1));
        Descargar = new(() => { if (Actual is { } f) Anadir([f]); });
        DescargarTodas = new(() =>
        {
            if (Actual is not { SePuede: true } f) return;
            var o = f.Preferencias();
            foreach (var x in Fichas) if (x != f) x.Aplicar(o);
            Anadir(Fichas);
        });
        PausarTodo = new(() =>
        {
            bool pausar = HayParaPausar;
            // Primero las que esperan: si no, irían arrancando según se paran las otras.
            foreach (var t in Tarjetas.OrderBy(t => t.E.Estado != EstadoCola.Esperando).ToArray()) if (pausar) Cola.Pausar(t.E); else if (t.EnPausa) Cola.Continuar(t.E);
        });
        QuitarTerminadas = new(() => Sacar([.. Filas.Where(f => f.Terminada).SelectMany(f => f is TarjetaLista l ? l.Piezas : [(TarjetaCola)f])]));
        ContinuarRecuperadas = new(() => { foreach (var f in PorDecidir()) f.Continuar.Execute(null); DejarDePreguntar(); });
        PausarRecuperadas = new(DejarDePreguntar);
        // Lo que falta de una colección se sigue recordando en ella: descartar solo vacía la cola.
        DescartarRecuperadas = new(() => { Sacar([.. PorDecidir().SelectMany(f => f is TarjetaLista l ? l.Piezas : [(TarjetaCola)f])], olvidar: false); DejarDePreguntar(); });
    }

    public Cola Cola { get; }
    /// <summary>Se ha apuntado una descarga en el historial.</summary>
    public event Action? AlGuardar;
    /// <summary>Ya no queda nada en marcha ni esperando: cuántas han ido bien y cuántas han fallado.</summary>
    public event Action<int, int>? AlTerminarCola;
    /// <summary>La pone la ventana: abre el cuadro para elegir carpeta.</summary>
    public Func<string?> ElegirCarpeta { get; set; } = () => null;
    /// <summary>La pone la ventana: pregunta antes de hacer algo que no se puede deshacer.</summary>
    public Func<string, string, string, bool> Confirmar { get; set; } = (_, _, _) => false;
    /// <summary>La pone la ventana principal: abre una colección en el historial.</summary>
    public Action<long> VerColeccion { get; set; } = _ => { };

    public Orden Buscar { get; }
    public Orden Cancelar { get; }
    public Orden Reintentar { get; }
    public Orden UsarSesion { get; }
    public Orden AbrirLista { get; }
    public Orden ElegirFragmento { get; }
    public Orden CopiarDetalle { get; }
    /// <summary>La pone la ventana principal.</summary>
    public Orden? IrAAjustes { get; set; }
    public Orden Anterior { get; }
    public Orden Siguiente { get; }
    public Orden Descargar { get; }
    public Orden DescargarTodas { get; }
    public Orden PausarTodo { get; }
    public Orden QuitarTerminadas { get; }
    public Orden ContinuarRecuperadas { get; }
    public Orden PausarRecuperadas { get; }
    public Orden DescartarRecuperadas { get; }

    // ---------- Búsqueda ----------
    string texto = "";
    public string Texto { get => texto; set { if (Poner(ref texto, value)) { Aviso = ""; Avisar(nameof(TextoBuscar)); } } }
    /// <summary>Si el usuario ha escrito algo nuevo se busca eso; si no, lo que haya en el portapapeles.</summary>
    bool HayEscrito => texto.Trim().Length > 0 && texto.Trim() != buscado;
    public string TextoBuscar => HayEscrito ? Tr("Buscar") : Tr("Pegar y buscar");
    string aviso = "";
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }

    public IReadOnlyList<Ficha> Fichas { get; private set; } = [];
    int indice;
    public int Indice { get => indice; private set { indice = value; Avisar(); } }
    public Ficha? Actual => indice < Fichas.Count ? Fichas[indice] : null;
    public bool Vacia => Fichas.Count == 0;
    public bool Varias => Fichas.Count > 1;
    public string Posicion => Tr("Enlace {0} de {1}", indice + 1, Fichas.Count);
    public string TextoDescargarTodas => Tr("Descargar los {0}", Fichas.Count(f => f.SePuede));
    public bool SePuedenTodas => Fichas.Count(f => f.SePuede) > 1 && Actual?.SePuede == true;
    public string TextoDescargar => Actual?.EnDirecto == true ? Tr("Grabar") : Tr("Descargar");
    ModeloLista? lista;
    /// <summary>La lista o el perfil que se está viendo en lugar de la ficha, o null.</summary>
    public ModeloLista? ListaAbierta { get => lista; private set { if (Poner(ref lista, value)) Avisar(nameof(HayAbierta)); } }
    /// <summary>Se está viendo una lista, y no la caja de enlaces y la cola.</summary>
    public bool HayAbierta => lista != null || canciones != null || fragmento != null;

    ModeloSpotify? canciones;
    /// <summary>Lo mismo con una lista de Spotify.</summary>
    public ModeloSpotify? CancionesAbiertas { get => canciones; private set { if (Poner(ref canciones, value)) Avisar(nameof(HayAbierta)); } }

    ModeloFragmento? fragmento;
    /// <summary>Se está eligiendo un fragmento viéndolo.</summary>
    public ModeloFragmento? FragmentoAbierto { get => fragmento; private set { if (Poner(ref fragmento, value)) Avisar(nameof(HayAbierta)); } }

    void AbrirFragmento(Ficha f)
    {
        f.SoloFragmento = true;
        f.Trozo ??= new(servicios, f, () => FragmentoAbierto = null,
            trozos => { Anadir([f], trozos); SoltarFragmento(f); },
            () => { f.SoloFragmento = false; Anadir([f]); SoltarFragmento(f); });
        FragmentoAbierto = f.Trozo;
        _ = f.Trozo.Preparar();
    }

    /// <summary>La copia pequeña ya no hace falta: se borra.</summary>
    void SoltarFragmento(Ficha f)
    {
        if (f.Trozo is not { } t) return;
        f.Trozo = null;
        if (FragmentoAbierto == t) FragmentoAbierto = null;
        VistasBorradas = Task.WhenAll(VistasBorradas, t.Soltar());
    }
    internal Task VistasBorradas { get; private set; } = Task.CompletedTask;

    void Abrir(Ficha f)
    {
        if (f.DeSpotify is not { } l) { AbrirDeRed(f); return; }
        bool nueva = f.Canciones is null;
        f.Canciones ??= new(servicios, l, () => CancionesAbiertas = null, pedidos => { EncolarLista(pedidos); if (pedidos.Pedidos.Count > 0) CancionesAbiertas = null; });
        if (nueva) _ = f.Canciones.Buscar(); else f.Canciones.PonerAlDia();
        CancionesAbiertas = f.Canciones;
    }

    void AbrirDeRed(Ficha f) => ListaAbierta = f.Contenido ??= new(servicios, f.Busqueda!, () => ListaAbierta = null,
        pedidos => { ListaAbierta = null; EncolarLista(pedidos); }, u => _ = BuscarEnlace(u.OriginalString));

    void Repetida(Ficha f) =>
        f.Repetida = f.SePuede && servicios.Ajustes.AvisarRepetidos && servicios.Historial.Ultima(f.Busqueda!.Clave) is { } antes
            ? Tr("Ya lo descargaste: {0} a las {1}, en {2}. Si lo descargas otra vez, no se sobrescribe.", Textos.EnFrase(Textos.Dia(antes.Fecha, DateTime.Now)), Textos.Hora(antes.Fecha), antes.Formato) : "";

    void Olvidar() { ListaAbierta = null; CancionesAbiertas = null; foreach (var f in Fichas) { f.Contenido?.Parar(); f.Canciones?.Detener(); SoltarFragmento(f); } }

    public string SeGuardaEn => Actual is null ? "" : Tr("Se guarda en {0}", servicios.Leer(servicios.DestinoDe(Actual.Red)));

    public async Task Lanzar()
    {
        string de = HayEscrito ? texto : leerPortapapeles() ?? "";
        var enlaces = Redes.LeerEnlaces(de);
        if (enlaces.Count == 0)
        {
            // No se enseña lo que hubiera en el portapapeles: puede ser algo privado.
            Aviso = HayEscrito ? Tr("Eso no parece un enlace. Cópialo entero desde el navegador o la aplicación.") : Tr("No hay ningún enlace copiado. Copia uno y vuelve a pulsar, o escríbelo aquí.");
            return;
        }
        busqueda?.Cancel();
        busqueda = new();
        Olvidar();
        var testigo = busqueda.Token;
        Poner(ref texto, string.Join("\r\n", enlaces.Select(u => u.OriginalString)), nameof(Texto));
        buscado = texto.Trim();
        Aviso = "";
        Fichas = [.. enlaces.Select(u => new Ficha(u, servicios))];
        Indice = 0;
        using var turno = new SemaphoreSlim(2);
        await Task.WhenAll(Fichas.Select(async f =>
        {
            try { await turno.WaitAsync(testigo); } catch (OperationCanceledException) { return; }
            try { await BuscarFicha(f, testigo); } finally { turno.Release(); }
        }));
    }

    /// <summary>Desde el historial: descargar otra vez, quizá en otro formato.</summary>
    public Task BuscarEnlace(string enlace)
    {
        buscado = "";
        Texto = enlace;
        return Lanzar();
    }

    /// <summary>Desde una colección: abre su lista con lo nuevo ya marcado.</summary>
    public async Task BuscarNuevas(string enlace)
    {
        await BuscarEnlace(enlace);
        if (ListaAbierta is { } l) await l.BuscarNuevas();
    }

    async Task BuscarFicha(Ficha f, CancellationToken testigo, bool conSesion = false)
    {
        try { await f.Buscar(testigo, conSesion); } catch (OperationCanceledException) { return; }
        Repetida(f);
        f.Contenido?.Parar();
        f.Contenido = null;
        f.Canciones?.Detener();
        f.Canciones = null;
        SoltarFragmento(f);
        // Con un solo enlace, la lista se abre sola.
        if (f.EsLista && Fichas.Count == 1) Abrir(f);
        if (!f.Lista) servicios.Registro.Anotar($"Buscar en {f.Red}: {f.Busqueda!.Mejor.Fallo}", f.Detalle);
        Avisar();
    }

    /// <summary>Lo que ya está escrito en la ficha se vuelve a escribir en el idioma nuevo.</summary>
    public void CambiarIdioma() { foreach (var f in Fichas) { f.CambiarIdioma(); f.Canciones?.CambiarIdioma(); f.Trozo?.CambiarIdioma(); if (f.Lista) Repetida(f); } resumen = ""; Aviso = ""; Confirmacion = ""; }

    // ---------- Cola ----------
    public ObservableCollection<TarjetaCola> Tarjetas { get; } = [];
    /// <summary>Lo que se ve: las descargas sueltas y, juntas en una sola tarjeta, las de cada lista.</summary>
    public ObservableCollection<IFilaCola> Filas { get; } = [];

    /// <summary>Lo que quedó a medias la última vez y sigue sin decidir. Está en la cola, en pausa.</summary>
    public ObservableCollection<IFilaCola> Recuperadas { get; } = [];
    /// <summary>Se pregunta en el sitio de la ficha. Si se busca un enlace manda él, y lo pendiente se queda en pausa.</summary>
    public bool Preguntando => Recuperadas.Count > 0 && Vacia;
    public bool SinNada => Vacia && !Preguntando;
    // En la aplicación todo esto pasa en el hilo de la ventana; en las pruebas no hay ventana y los avisos llegan desde varios.
    readonly Lock listas = new();
    IFilaCola[] PorDecidir() { lock (listas) return [.. Recuperadas]; }
    void DejarDePreguntar() { lock (listas) Recuperadas.Clear(); Avisar(nameof(Preguntando)); Avisar(nameof(SinNada)); }

    /// <summary>Al abrir la aplicación: pone en la cola, en pausa, lo que quedó sin terminar, y limpia lo que dejó un cierre brusco.</summary>
    public void Recuperar()
    {
        var h = servicios.Historial;
        IReadOnlyList<Pendiente> todo;
        try
        {
            todo = h.RecogerPendientes();
            h.LimpiarMiniaturasPendientes();
            foreach (var p in todo.Where(p => p.Enlace is null)) h.QuitarPendiente(p.Id, p.Coleccion);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { servicios.Registro.Anotar("No se ha podido leer lo que quedó en la cola", e.Message); return; }
        // Las carpetas temporales van dentro del destino. Puede ser un disco lento o que ya no está.
        var carpetas = todo.Select(p => servicios.Resolver(p.Destino)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        LimpiezaDeRestos = Task.Run(() => { foreach (var c in carpetas) try { CarpetaTemporal.LimpiarRestos(c); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });

        var pendientes = todo.Where(p => p.Enlace != null).ToArray();
        // Si han deshecho la colección, lo suyo sigue como descargas sueltas.
        var colecciones = pendientes.Select(p => p.Coleccion).Where(id => id != 0).Distinct().ToDictionary(id => id, id => h.Coleccion(id));
        foreach (var g in pendientes.GroupBy(p => colecciones.GetValueOrDefault(p.Coleccion) is null ? -p.Id : p.Coleccion))
        {
            var faltan = g.Where(p => !p.Hecho).ToArray();
            if (faltan.Length == 0) { foreach (var p in g) h.QuitarPendiente(p.Id, p.Coleccion); continue; }
            var c = colecciones.GetValueOrDefault(faltan[0].Coleccion);
            var pedidos = faltan.Select(p => new Pedido(p.Busqueda, p.ConTodo, Leer(h.MiniaturaPendiente(p.Id)), p.Piezas) { Guardado = p }).ToArray();
            Encolar(pedidos, c is null ? null : c with { Total = Math.Max(c.Total, g.SelectMany(p => p.Piezas).Max(x => (int?)x.Numero) ?? 0) }, hechas: [.. g.Where(p => p.Hecho)]);
        }
        lock (listas) foreach (var f in Filas) Recuperadas.Add(f);
        Avisar(nameof(Preguntando));
        Avisar(nameof(SinNada));

        static byte[]? Leer(string f) { try { return File.Exists(f) ? File.ReadAllBytes(f) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    }
    internal Task LimpiezaDeRestos { get; private set; } = Task.CompletedTask;

    readonly Dictionary<TarjetaCola, (EnDisco Disco, Pedido P, Coleccion? C)> detalles = [];

    /// <summary>Saca de la cola y borra lo que hubiera a medias. Los archivos ya terminados no se tocan.</summary>
    /// <param name="olvidar">Lo que no se ha llegado a intentar tampoco se recuerda como que falta en su colección.</param>
    void Sacar(IReadOnlyList<TarjetaCola> estas, bool olvidar = true)
    {
        if (estas.Count == 0) return;
        var datos = estas.Select(t => (T: t, D: detalles[t])).ToArray();
        // Primero las que esperan: si no, irían arrancando según se quitan las otras. Y antes de tocar el disco, para no cruzarse con una que esté acabando.
        foreach (var (t, d) in datos.OrderBy(x => x.T.E.Estado == EstadoCola.Descargando)) { d.Disco.Soltar(); Cola.Quitar(t.E); }
        try
        {
            servicios.Historial.Junto(() =>
            {
                foreach (var (t, (disco, p, c)) in datos)
                {
                    disco.Borrar();
                    // Quitarla antes de intentarlo es decir que no se quiere. Lo que ya ha fallado sigue faltando.
                    if (c != null) foreach (var x in p.Elementos) { servicios.EnCola.TryRemove((c.Id, x.Id), out _); fallidas.TryRemove(new((c.Id, x.Id), t.E)); if (olvidar) servicios.Historial.QuitarFalta(c.Id, x.Id, sinIntentar: true); }
                }
            });
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { servicios.Registro.Anotar("No se ha podido apuntar la cola", x.Message); }
        lock (listas)
        {
            foreach (var l in Filas.OfType<TarjetaLista>().ToArray())
                if (estas.Where(l.Piezas.Contains).ToArray() is { Length: > 0 } suyas) { l.Sacar(suyas); if (l.Piezas.Count == 0) Filas.Remove(l); }
            foreach (var t in estas) { Tarjetas.Remove(t); Filas.Remove(t); detalles.Remove(t); }
        }
        AvisarCola();
    }
    public bool ColaVacia => Tarjetas.Count == 0;
    /// <summary>Pausa lo que haya en marcha. Con lo que devuelve se vuelve a poner en marcha lo mismo.</summary>
    public Action PausarParaActualizar()
    {
        var estas = Tarjetas.Where(t => t.SePuedePausar).OrderBy(t => t.E.Estado != EstadoCola.Esperando).ToArray();
        foreach (var t in estas) Cola.Pausar(t.E);
        return () => { foreach (var t in estas) if (t.EnPausa) Cola.Continuar(t.E); };
    }

    bool HayParaPausar => Tarjetas.Any(t => t.SePuedePausar);
    public string TextoPausarTodo => HayParaPausar ? Tr("Pausar todo") : Tarjetas.Any(t => t.EnPausa) ? Tr("Continuar todo") : "";
    public bool HayTerminadas => Filas.Any(t => t.Terminada);
    string confirmacion = "";
    /// <summary>Lo que lee el lector de pantalla al añadir algo a la cola.</summary>
    public string Confirmacion { get => confirmacion; private set => Poner(ref confirmacion, value); }

    /// <param name="trozos">Varios fragmentos de lo mismo: cada uno es una descarga.</param>
    void Anadir(IEnumerable<Ficha> fichas, IReadOnlyList<(TimeSpan, TimeSpan)>? trozos = null)
    {
        var pedidos = new List<Pedido>();
        Opciones? preferidas = null;
        foreach (var f in fichas.Where(f => f.SePuede && f.ErrorFragmento.Length == 0))
        {
            preferidas = f.Preferencias();
            if (trozos is null) pedidos.Add(new(f.Busqueda!, f.Opciones(), f.DatosMiniatura, []));
            else pedidos.AddRange(trozos.Select(t => new Pedido(f.Busqueda!, f.Opciones() with { Fragmento = t }, f.DatosMiniatura, [])));
        }
        if (pedidos.Count == 0) return;
        servicios.Cambiar(a => a with { UltimasOpciones = preferidas! });
        Encolar(pedidos);
    }

    /// <summary>Lo elegido de una lista va a su colección. Una sola publicación no hace colección, salvo que ya la hubiera.</summary>
    void EncolarLista(PedidoLista p)
    {
        var h = servicios.Historial;
        if (!(p.EnColeccion ?? (h.DeOrigen(p.Origen) != null || p.Pedidos.Sum(x => x.Elementos.Count) >= 2))) { Encolar(p.Pedidos, destino: servicios.DestinoDe(p.Origen.Red)); return; }
        var c = h.Abrir(p.Origen);
        h.Ordenar(c.Id, p.Sitios);
        foreach (var (id, sitio, clave) in p.YaEstan) { h.Meter(c.Id, id, sitio, clave); h.QuitarFalta(c.Id, clave); }
        if (p.ConLista is { } conLista) h.PonerConLista(c.Id, conLista);
        string carpeta = servicios.CarpetaDe(p.Origen, c);
        h.PonerCarpeta(c.Id, carpeta);
        Encolar(p.Pedidos, c with { Carpeta = carpeta, Total = Math.Max(p.Origen.Total, p.Sitios.Count == 0 ? 0 : p.Sitios.Values.Max()) });
        servicios.PonerListaAlDia(c.Id);
    }

    /// <summary>Lo de una colección que ha fallado y sigue teniendo su tarjeta en la cola.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<(long, string), ElementoCola> fallidas = new();

    /// <summary>Vuelve a pedir lo que falta de una colección, como se pidió la primera vez.</summary>
    public void PedirLoQueFalta(Coleccion c)
    {
        var faltan = servicios.Historial.Faltas(c.Id).Where(f => !servicios.EnCola.ContainsKey((c.Id, f.Clave)) && Redes.LeerEnlace(f.Enlace) != null).ToArray();
        // Lo que todavía tiene su tarjeta se reintenta en ella, sin poner otra igual.
        var conTarjeta = faltan.Where(f => fallidas.TryGetValue((c.Id, f.Clave), out var e) && e.Estado == EstadoCola.Fallida).ToArray();
        foreach (var e in conTarjeta.Select(f => fallidas[(c.Id, f.Clave)]).Distinct().ToArray()) Cola.Continuar(e);
        faltan = [.. faltan.Except(conTarjeta)];
        var pedidos = new List<Pedido>();
        foreach (var f in faltan.Where(f => !SinEnlace(f)))
        {
            var u = Redes.LeerEnlace(f.Enlace)!;
            pedidos.Add(new(new(u, Redes.Identificar(u), new(Argumentos.YtDlp, Fallo.Ninguno, "") { SinAbrir = true, Titulo = f.Titulo, Autor = f.Autor, Clave = f.Clave }, []), f.Opciones ?? new(), null, [Elemento(f) with { Enlace = u }]));
        }
        // Lo que no tiene enlace propio se pide a su álbum, por el sitio que ocupa.
        foreach (var g in faltan.Where(SinEnlace).GroupBy(f => (f.Enlace, PorArchivos: f.Clave.StartsWith(Core.Elemento.PorArchivo))))
        {
            var u = Redes.LeerEnlace(g.Key.Enlace)!;
            pedidos.Add(new(new(u, Redes.Identificar(u), new(Argumentos.GalleryDl, Fallo.Ninguno, "")
            {
                Titulo = c.Nombre, Autor = c.Autor, Elementos = g.Count(), TieneImagenes = true, PorArchivos = g.Key.PorArchivos, Solo = string.Join(',', g.Select(f => f.Posicion).Order())
            }, []), g.First().Opciones ?? new() { Tipo = TipoDescarga.Imagen }, null, [.. g.OrderBy(f => f.Posicion).Select(Elemento)]));
        }
        if (pedidos.Count > 0) Encolar(pedidos, c with { Carpeta = c.Carpeta ?? servicios.DestinoDe(c.Red) });

        static bool SinEnlace(Falta f) => f.Clave.StartsWith(Core.Elemento.PorArchivo) || f.Clave.StartsWith(Core.Elemento.PorSitio);
        static Elemento Elemento(Falta f) => new(f.Posicion, ClaseElemento.Video) { Titulo = f.Titulo, Autor = f.Autor, Clave = f.Clave };
    }

    /// <param name="c">La colección a la que va, o null si es algo suelto.</param>
    /// <param name="destino">Dónde se guarda lo que no va a una colección. Sin él, en la carpeta de su red.</param>
    /// <param name="hechas">Al recuperar la cola, lo que ya se había descargado de esta lista. Entonces entra en pausa.</param>
    void Encolar(IReadOnlyList<Pedido> pedidos, Coleccion? c = null, string? destino = null, IReadOnlyList<Pendiente>? hechas = null)
    {
        if (pedidos.Count == 0) return;
        int n = pedidos.Count;
        var nuevas = new List<TarjetaCola>();
        foreach (var p in pedidos)
        {
            var o = p.Opciones with { Nombre = servicios.Ajustes.Nombre, BytesPorSegundo = servicios.Ajustes.LimiteMB * 1048576L };
            if (c != null && p.Elementos.Count > 0)
            {
                o = o with { Sitio = new(c.Nombre, p.Elementos.Count == 1 ? p.Elementos[0].Numero : 0, c.Total, o.Tipo == TipoDescarga.Audio && c.Tipo is TipoColeccion.Lista or TipoColeccion.Album) { Album = c.Tipo == TipoColeccion.Album ? c.Nombre : "" } };
                // Se apunta ya: si se cierra la aplicación a medias, la colección sabrá lo que faltaba.
                foreach (var x in p.Elementos) servicios.EnCola[(c.Id, x.Id)] = 0;
            }
            EnDisco? disco = null;
            var e = Cola.Anadir(p.Busqueda, o, (p.Guardado is { } g ? servicios.Resolver(g.Destino) : null) ?? c?.Carpeta ?? destino ?? servicios.DestinoDe(p.Busqueda.Red.Nombre),
                x => { Apuntar(x, p, c); disco!.Acabar(x.Resultado!.Fallo); }, enPausa: hechas != null);
            disco = new(servicios, e, p, c?.Id ?? 0);
            e.Cambio += disco.AlDia;
            // Una fallida que se reintenta desde su tarjeta vuelve a estar de camino.
            if (c != null) e.Cambio += () => { if (e.Estado == EstadoCola.Esperando) foreach (var x in p.Elementos) servicios.EnCola[(c.Id, x.Id)] = 0; };
            e.Cambio += AlCambiarCola;
            nuevas.Add(new(Cola, e, servicios, t => Sacar([t]), () => ElegirCarpeta())
            {
                Numero = p.Elementos.Count == 1 ? p.Elementos[0].Numero : 0, Piezas = Math.Max(1, p.Elementos.Count), Empezado = p.Guardado?.Empezado == true,
                Imagen = p.Miniatura is { } m && (c is null || nuevas.Count == 0) ? Imagenes.Leer(m, 92) : null
            });
            detalles[nuevas[^1]] = (disco, p, c);
            lock (listas) Tarjetas.Add(nuevas[^1]);
        }
        try
        {
            servicios.Historial.Junto(() =>
            {
                foreach (var t in nuevas)
                {
                    detalles[t].Disco.Empezar(imagen: c is null || t == nuevas[0]);
                    // Se apunta ya: si se cierra la aplicación a medias, la colección sabrá lo que faltaba.
                    if (c != null) foreach (var x in detalles[t].P.Elementos) servicios.Historial.AnotarFalta(c.Id, Falta(detalles[t].P, x, ""));
                }
            });
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { servicios.Registro.Anotar("No se ha podido apuntar la cola", x.Message); }

        // Una lista ocupa una sola tarjeta. Si ya tenía la suya, lo nuevo va con lo demás.
        lock (listas)
        {
            var suya = c is null ? null : Filas.OfType<TarjetaLista>().FirstOrDefault(l => l.C.Id == c.Id);
            if (c != null && suya is null && (n > 1 || hechas?.Count > 0))
                Filas.Add(suya = new(Cola, servicios, c, nuevas.Count(t => t.E.Opciones.Tipo == TipoDescarga.Audio) * 2 > n, hechas ?? [], t => Sacar(t), (a, b, d) => Confirmar(a, b, d), () => ElegirCarpeta(), id => VerColeccion(id)));
            if (suya != null) suya.Anadir(nuevas); else foreach (var t in nuevas) Filas.Add(t);
        }
        avisada = false;
        Cola.Arrancar();
        AvisarCola();
        if (hechas != null) return;
        Confirmacion = "";
        Confirmacion = Cuantos(n, "Añadido a la cola", "{0} añadidos a la cola");
    }

    static Falta Falta(Pedido p, Elemento e, string motivo) => new(e.Id, e.Numero, e.Titulo?.ReplaceLineEndings(" ") ?? "", e.Autor ?? "", Redes.SePuedeGuardar(e.Enlace ?? p.Busqueda.Enlace) ? (e.Enlace ?? p.Busqueda.Enlace).OriginalString : "", motivo) { Opciones = p.Opciones };

    void Apuntar(ElementoCola e, Pedido p, Coleccion? c)
    {
        var h = servicios.Historial;
        var r = e.Resultado!;
        var b = e.Busqueda;
        try
        {
            if (r.Fallo != Fallo.Ninguno)
            {
                servicios.Registro.Anotar($"Descargar de {b.Red.Nombre}: {r.Fallo}", r.Detalle);
                if (c != null) foreach (var x in p.Elementos) { h.AnotarFalta(c.Id, Falta(p, x, r.Fallo.ToString())); fallidas[(c.Id, x.Id)] = e; }
            }
            // Lo elegido de un álbum de fotos se baja junto, pero cada una es una descarga. Si no ha venido el mismo número, no se sabe cuál es cuál.
            else if (c != null && p.Elementos.Count > 1 && p.Elementos.Count == r.Archivos.Count)
                foreach (var (x, f) in p.Elementos.Zip(r.Archivos)) Apuntar(e, [f], null, c, x);
            else if (c != null && p.Elementos.Count > 1)
            {
                Apuntar(e, r.Archivos, p.Miniatura, c, p.Elementos[0]);
                foreach (var x in p.Elementos) h.QuitarFalta(c.Id, x.Id);
            }
            else Apuntar(e, r.Archivos, p.Miniatura, c, p.Elementos.FirstOrDefault());
            if (c != null) servicios.PonerListaAlDia(c.Id);
        }
        // El archivo ya está bien guardado: que falle el historial no convierte la descarga en un error.
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or OperationCanceledException) { servicios.Registro.Anotar("No se ha podido apuntar en el historial", x.Message); }
        // Después de apuntarlo: si no, por un momento parecería que falta y que nadie lo está bajando.
        finally { if (c != null) foreach (var x in p.Elementos) servicios.EnCola.TryRemove((c.Id, x.Id), out _); }
        if (pantalla is null) AlGuardar?.Invoke(); else pantalla.Post(_ => AlGuardar?.Invoke(), null);
    }

    void Apuntar(ElementoCola e, IReadOnlyList<string> archivos, byte[]? miniatura, Coleccion? c, Elemento? cual)
    {
        var (b, a) = (e.Busqueda, e.Busqueda.Mejor);
        bool suelta = cual is { Enlace: null };
        var (formato, detalle) = Ficha.Resumir(suelta && archivos.Count == 1 ? b with { Mejor = a with { Elementos = 1, TieneVideo = Clases.De(archivos[0]) == Clase.Video } } : b, e.Opciones, archivos);
        var x = servicios.Historial.Anadir(new()
        {
            Fecha = DateTime.Now, Red = b.Red.Nombre, Titulo = (suelta ? cual!.Titulo ?? a.Titulo : a.Titulo)?.ReplaceLineEndings(" ") ?? Tr("Sin título"), Autor = a.Autor ?? "",
            Enlace = b.Enlace.OriginalString, Clave = suelta && cual!.Clave is { } k ? k : b.Clave, Formato = formato, Detalle = detalle,
            Bytes = archivos.Sum(f => new FileInfo(f).Length), Archivos = archivos, Album = a.Album ?? e.Opciones.Sitio?.Album ?? "",
            Segundos = (int)Math.Round(e.Opciones.Fragmento is { } g ? (g.Fin - g.Inicio).TotalSeconds : a.Segundos ?? 0), Origen = c?.Id ?? 0
        });
        if (c != null && cual != null) { servicios.Historial.Meter(c.Id, x.Id, cual.Numero, cual.Clave ?? ""); servicios.Historial.QuitarFalta(c.Id, cual.Id); }
        if (c is { Tipo: TipoColeccion.Album } && a.Autor is { Length: > 0 } autor) servicios.Historial.PonerAutor(c.Id, autor);
        // Sin miniatura de la red vale la primera foto descargada, o un fotograma del vídeo.
        var datos = miniatura;
        if (datos is null && archivos.FirstOrDefault(f => Path.GetExtension(f) is ".jpg" or ".png") is { } foto) datos = File.ReadAllBytes(foto);
        if (datos is null && archivos.FirstOrDefault(f => Path.GetExtension(f) is ".mp4" or ".mkv" or ".webm" or ".mov") is { } video)
            datos = servicios.Motores.Fotograma(video).GetAwaiter().GetResult();
        // Una canción de una lista que no traía las carátulas: ahora ya se sabe cuál es la suya.
        if (datos is null && a.Miniatura is { } suya) datos = servicios.Motores.Bajar(suya, CancellationToken.None).GetAwaiter().GetResult();
        if (datos != null) Imagenes.GuardarPequena(datos, servicios.Historial.Miniatura(x.Id));
    }

    bool avisada = true;
    string resumen = "";
    int avisando;
    void AvisarCola() { lock (listas) PonerColaAlDia(); }
    /// <summary>Cada repaso mira la cola entera: los avisos que llegan seguidos, como al continuar mil a la vez, dan uno solo.</summary>
    void AlCambiarCola()
    {
        if (pantalla is null) AvisarCola();
        else if (Interlocked.Exchange(ref avisando, 1) == 0) pantalla.Post(_ => { avisando = 0; AvisarCola(); }, null);
    }
    void PonerColaAlDia()
    {
        // Lo terminado baja al final, para que siempre se vea lo que está en marcha.
        Bajar(Tarjetas);
        Bajar(Filas);
        static void Bajar<T>(ObservableCollection<T> cuales) where T : IFilaCola
        {
            for (int i = 0, fin = cuales.Count; i < fin;)
                if (cuales[i].Terminada && cuales.Skip(i).Any(t => !t.Terminada)) { cuales.Move(i, cuales.Count - 1); fin--; }
                else i++;
        }
        // Si se decide desde su tarjeta, ya no hay que preguntar por ella.
        int antes = Recuperadas.Count;
        foreach (var f in Recuperadas.Where(f => !f.TodoEnPausa || !Filas.Contains(f)).ToArray()) Recuperadas.Remove(f);
        if (antes > 0 && Recuperadas.Count == 0) DejarDePreguntar();
        if (!avisada && Tarjetas.Count > 0 && Tarjetas.All(t => t.Terminada || t.Fallida))
        {
            avisada = true;
            AlTerminarCola?.Invoke(Tarjetas.Count(t => t.Terminada), Tarjetas.Count(t => t.Fallida));
        }
        // El avance llega varias veces por segundo; la cabecera solo cambia cuando cambia algún estado.
        string r = $"{ColaVacia}{TextoPausarTodo}{HayTerminadas}";
        if (r == resumen) return;
        resumen = r;
        Avisar(nameof(ColaVacia));
        Avisar(nameof(TextoPausarTodo));
        Avisar(nameof(HayTerminadas));
    }
}
