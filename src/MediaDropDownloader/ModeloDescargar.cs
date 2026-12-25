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
        QuitarTerminadas = new(() => { foreach (var t in Tarjetas.Where(t => t.Terminada).ToArray()) t.Quitar.Execute(null); });
    }

    public Cola Cola { get; }
    /// <summary>Se ha apuntado una descarga en el historial.</summary>
    public event Action? AlGuardar;
    /// <summary>Ya no queda nada en marcha ni esperando: cuántas han ido bien y cuántas han fallado.</summary>
    public event Action<int, int>? AlTerminarCola;
    /// <summary>La pone la ventana: abre el cuadro para elegir carpeta.</summary>
    public Func<string?> ElegirCarpeta { get; set; } = () => null;

    public Orden Buscar { get; }
    public Orden Cancelar { get; }
    public Orden Reintentar { get; }
    public Orden UsarSesion { get; }
    public Orden AbrirLista { get; }
    public Orden CopiarDetalle { get; }
    /// <summary>La pone la ventana principal.</summary>
    public Orden? IrAAjustes { get; set; }
    public Orden Anterior { get; }
    public Orden Siguiente { get; }
    public Orden Descargar { get; }
    public Orden DescargarTodas { get; }
    public Orden PausarTodo { get; }
    public Orden QuitarTerminadas { get; }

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
    public ModeloLista? ListaAbierta { get => lista; private set => Poner(ref lista, value); }

    void Abrir(Ficha f) => ListaAbierta = f.Contenido ??= new(servicios, f.Busqueda!, () => ListaAbierta = null,
        pedidos => { ListaAbierta = null; Encolar(pedidos); }, u => _ = BuscarEnlace(u.OriginalString));

    void Repetida(Ficha f) =>
        f.Repetida = f.SePuede && servicios.Ajustes.AvisarRepetidos && servicios.Historial.Ultima(f.Busqueda!.Clave) is { } antes
            ? Tr("Ya lo descargaste: {0} a las {1}, en {2}. Si lo descargas otra vez, no se sobrescribe.", Textos.EnFrase(Textos.Dia(antes.Fecha, DateTime.Now)), Textos.Hora(antes.Fecha), antes.Formato) : "";

    void Olvidar() { ListaAbierta = null; foreach (var f in Fichas) f.Contenido?.Parar(); }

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

    async Task BuscarFicha(Ficha f, CancellationToken testigo, bool conSesion = false)
    {
        try { await f.Buscar(testigo, conSesion); } catch (OperationCanceledException) { return; }
        Repetida(f);
        f.Contenido?.Parar();
        f.Contenido = null;
        // Con un solo enlace, la lista se abre sola.
        if (f.EsLista && Fichas.Count == 1) Abrir(f);
        if (!f.Lista) servicios.Registro.Anotar($"Buscar en {f.Red}: {f.Busqueda!.Mejor.Fallo}", f.Detalle);
        Avisar();
    }

    /// <summary>Lo que ya está escrito en la ficha se vuelve a escribir en el idioma nuevo.</summary>
    public void CambiarIdioma() { foreach (var f in Fichas) { f.CambiarIdioma(); if (f.Lista) Repetida(f); } resumen = ""; Aviso = ""; Confirmacion = ""; }

    // ---------- Cola ----------
    public ObservableCollection<TarjetaCola> Tarjetas { get; } = [];
    public bool ColaVacia => Tarjetas.Count == 0;
    bool HayParaPausar => Tarjetas.Any(t => t.SePuedePausar);
    public string TextoPausarTodo => HayParaPausar ? Tr("Pausar todo") : Tarjetas.Any(t => t.EnPausa) ? Tr("Continuar todo") : "";
    public bool HayTerminadas => Tarjetas.Any(t => t.Terminada);
    string confirmacion = "";
    /// <summary>Lo que lee el lector de pantalla al añadir algo a la cola.</summary>
    public string Confirmacion { get => confirmacion; private set => Poner(ref confirmacion, value); }

    void Anadir(IEnumerable<Ficha> fichas)
    {
        var pedidos = new List<(Busqueda, Opciones, byte[]?)>();
        Opciones? preferidas = null;
        foreach (var f in fichas.Where(f => f.SePuede && f.ErrorFragmento.Length == 0))
        {
            preferidas = f.Preferencias();
            pedidos.Add((f.Busqueda!, f.Opciones(), f.DatosMiniatura));
        }
        if (pedidos.Count == 0) return;
        servicios.Cambiar(a => a with { UltimasOpciones = preferidas! });
        Encolar(pedidos);
    }

    void Encolar(IReadOnlyList<(Busqueda, Opciones, byte[]?)> pedidos)
    {
        int n = pedidos.Count;
        foreach (var (b, opciones, miniatura) in pedidos)
        {
            var o = opciones with { Nombre = servicios.Ajustes.Nombre, BytesPorSegundo = servicios.Ajustes.LimiteMB * 1048576L };
            var e = Cola.Anadir(b, o, servicios.DestinoDe(b.Red.Nombre), x => Apuntar(x, miniatura));
            e.Cambio += () => { if (pantalla is null) AvisarCola(); else pantalla.Post(_ => AvisarCola(), null); };
            Tarjetas.Add(new TarjetaCola(Cola, e, servicios, t => { Tarjetas.Remove(t); AvisarCola(); }, () => ElegirCarpeta()));
        }
        avisada = false;
        Cola.Arrancar();
        AvisarCola();
        Confirmacion = "";
        Confirmacion = Cuantos(n, "Añadido a la cola", "{0} añadidos a la cola");
    }

    void Apuntar(ElementoCola e, byte[]? miniatura)
    {
        var r = e.Resultado!;
        var (b, a) = (e.Busqueda, e.Busqueda.Mejor);
        if (r.Fallo != Fallo.Ninguno) { servicios.Registro.Anotar($"Descargar de {b.Red.Nombre}: {r.Fallo}", r.Detalle); return; }
        try
        {
            var (formato, detalle) = Ficha.Resumir(b, e.Opciones, r.Archivos);
            var x = servicios.Historial.Anadir(new()
            {
                Fecha = DateTime.Now, Red = b.Red.Nombre, Titulo = a.Titulo?.ReplaceLineEndings(" ") ?? Tr("Sin título"), Autor = a.Autor ?? "",
                Enlace = b.Enlace.OriginalString, Clave = b.Clave, Formato = formato, Detalle = detalle,
                Bytes = r.Archivos.Sum(f => new FileInfo(f).Length), Archivos = r.Archivos
            });
            // Sin miniatura de la red vale la primera foto descargada, o un fotograma del vídeo.
            var datos = miniatura;
            if (datos is null && r.Archivos.FirstOrDefault(f => Path.GetExtension(f) is ".jpg" or ".png") is { } foto) datos = File.ReadAllBytes(foto);
            if (datos is null && r.Archivos.FirstOrDefault(f => Path.GetExtension(f) is ".mp4" or ".mkv" or ".webm" or ".mov") is { } video)
                datos = servicios.Motores.Fotograma(video).GetAwaiter().GetResult();
            if (datos != null) Imagenes.GuardarPequena(datos, servicios.Historial.Miniatura(x.Id));
        }
        // El archivo ya está bien guardado: que falle el historial no convierte la descarga en un error.
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or OperationCanceledException) { servicios.Registro.Anotar("No se ha podido apuntar en el historial", x.Message); }
        if (pantalla is null) AlGuardar?.Invoke(); else pantalla.Post(_ => AlGuardar?.Invoke(), null);
    }

    bool avisada = true;
    string resumen = "";
    void AvisarCola()
    {
        // Lo terminado baja al final, para que siempre se vea lo que está en marcha.
        for (int i = 0, fin = Tarjetas.Count; i < fin;)
            if (Tarjetas[i].Terminada && Tarjetas.Skip(i).Any(t => !t.Terminada)) { Tarjetas.Move(i, Tarjetas.Count - 1); fin--; }
            else i++;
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
