using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Una publicación de la cuadrícula.</summary>
public sealed class Pieza(Elemento e, bool tengo, Action<Pieza> alElegir) : Observable
{
    public Elemento E => e;
    public string Titulo => e.Titulo?.ReplaceLineEndings(" ") ?? Tr("Sin título");
    /// <summary>Ya está en el historial y el archivo sigue en su sitio.</summary>
    public bool Tengo => tengo;
    /// <summary>Lleva a otra pantalla: otra lista, o un directo, que se graba aparte.</summary>
    public bool SeAbre => e.Clase == ClaseElemento.Lista || e.EnDirecto;
    public bool Puede => !tengo && !e.Programado;
    public string Dato => (e switch
    {
        { Programado: true } => Tr("Aún no ha empezado"),
        { EnDirecto: true } => Tr("En directo, abrir"),
        { Clase: ClaseElemento.Lista } => Tr("Otra lista, abrir"),
        { Clase: ClaseElemento.Carrusel } => Cuantos(e.Archivos, "Carrusel, {0} archivo", "Carrusel, {0} archivos"),
        { Clase: ClaseElemento.Foto } => Tr("Foto"),
        _ => Textos.Unir(e.Clase == ClaseElemento.Audio ? Tr("Audio") : Tr("Vídeo"), e.Segundos is { } s ? Textos.Duracion(s) : "")
    }) + (tengo ? ". " + Tr("Ya la tienes") : "");
    public string Fecha => e.Fecha is not { } f ? "" : f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) is var t && e.FechaAproximada ? Tr("hacia {0}", t) : t;

    bool elegida, visible = true;
    public bool Elegida
    {
        get => elegida;
        set
        {
            // Lo que se abre no se queda marcado.
            if (value && SeAbre) { Avisar(nameof(Elegida)); alElegir(this); return; }
            if (value && !Puede) return;
            if (Poner(ref elegida, value)) alElegir(this);
        }
    }
    public bool Visible { get => visible; set => Poner(ref visible, value); }
    ImageSource? imagen;
    public ImageSource? Imagen { get => imagen; set => Poner(ref imagen, value); }
    /// <summary>Para el historial. Si pesa mucho no se guarda en memoria: valdrá la primera foto descargada.</summary>
    public byte[]? Datos { get; set; }

    /// <summary>Lo que lee el lector de pantalla.</summary>
    public override string ToString() => Textos.Unir(Titulo, Dato, Fecha);
}

/// <summary>La pantalla de lista o perfil: qué hay, qué se elige y en qué formato.</summary>
public sealed class ModeloLista : Observable
{
    static readonly Eleccion<ClaseElemento?>[] TodosLosFiltros =
        [new(Frase("Todo"), null), new(Frase("Fotos"), ClaseElemento.Foto), new(Frase("Vídeos"), ClaseElemento.Video), new(Frase("Carruseles"), ClaseElemento.Carrusel), new(Frase("Audios"), ClaseElemento.Audio)];

    readonly Servicios servicios;
    readonly Action<Uri> abrir;
    readonly SemaphoreSlim turnoMiniaturas = new(4);
    CancellationTokenSource trabajo = new();
    IReadOnlySet<string> guardadas = new HashSet<string>();
    Busqueda b;

    /// <param name="descargar">Añade a la cola lo elegido, con la miniatura si ya se tiene.</param>
    /// <param name="abrir">Busca otro enlace, como si se hubiera pegado.</param>
    public ModeloLista(Servicios servicios, Busqueda b, Action volver, Action<IReadOnlyList<(Busqueda, Opciones, byte[]?)>> descargar, Action<Uri> abrir)
    {
        this.servicios = servicios;
        this.b = b;
        this.abrir = abrir;
        Volver = new(volver);
        // Suma lo que se ve; no quita lo que ya estaba elegido con otro filtro.
        Todas = new(() => Marcar(p => p.Visible || p.Elegida));
        Ninguna = new(() => Marcar(_ => false));
        CargarMas = new(() => _ = Cargar());
        Descargar = new(() => { var l = Pedidos(); if (l.Count > 0) { Marcar(_ => false); descargar(l); } });
        Secciones = b.Mejor.Secciones;
        seccion = Secciones.FirstOrDefault();
        int alto = servicios.Ajustes.UltimasOpciones.Alto ?? 0;
        calidad = Calidades.FirstOrDefault(c => (int)c.Valor <= alto && alto > 0) ?? Calidades[0];
        Poner(b.Mejor);
        formato = Formatos[Piezas.Count > 0 && Piezas.All(p => p.E.Clase == ClaseElemento.Audio) ? 2 : 0];
    }

    public Orden Volver { get; }
    public Orden Todas { get; }
    public Orden Ninguna { get; }
    public Orden CargarMas { get; }
    public Orden Descargar { get; }

    // ---------- Qué hay ----------
    Analisis A => b.Mejor;
    public string Titulo => A.Titulo?.ReplaceLineEndings(" ") ?? A.Autor ?? Tr("Lista de {0}", b.Red.Nombre);
    public string Subtitulo => $"{b.Red.Nombre}. " + Textos.Unir(A.Total > Piezas.Count ? Cuantos(Piezas.Count, "Se ha cargado {0} publicación de {1}", "Se han cargado {0} publicaciones de {1}", A.Total)
        : HayMas ? Cuantos(Piezas.Count, "Se ha cargado {0} publicación, y hay más", "Se han cargado {0} publicaciones, y hay más")
        : Cuantos(Piezas.Count, "Se ha cargado {0} publicación", "Se han cargado {0} publicaciones"), b.Sesion != null ? Tr("con tu sesión") : "");
    public ObservableCollection<Pieza> Piezas { get; } = [];
    public bool HayMas => A.HayMas && !Cargando;

    public IReadOnlyList<Seccion> Secciones { get; }
    public bool HaySecciones => Secciones.Count > 1;
    Seccion? seccion;
    public Seccion? Seccion { get => seccion; set { if (value != null && Poner(ref seccion, value)) _ = Cambiar(value); } }

    bool cargando;
    public bool Cargando { get => cargando; private set { if (Poner(ref cargando, value)) Avisar(nameof(HayMas)); } }
    string aviso = "";
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }

    void Poner(Analisis a)
    {
        b = b with { Mejor = a };
        Piezas.Clear();
        guardadas = servicios.Historial.Guardadas(b.Red.Nombre);
        Anadir(a.Contenido);
    }

    void Anadir(IReadOnlyList<Elemento> elementos)
    {
        foreach (var e in elementos)
        {
            bool tengo = e.Clave != null && guardadas.Contains(e.Clave) || e.Enlace != null && guardadas.Contains(Redes.Normalizar(e.Enlace));
            var p = new Pieza(e, tengo, AlElegir);
            Piezas.Add(p);
            _ = Miniatura(p, trabajo.Token);
        }
        // Si solo hay una clase de contenido, los filtros sobran.
        var hay = TodosLosFiltros.Where(f => f.Valor is null || Piezas.Any(p => p.E.Clase == f.Valor)).ToArray();
        Filtros = hay.Length > 2 ? hay : [];
        if (!Filtros.Contains(filtro)) filtro = TodosLosFiltros[0];
        Filtrar();
        Avisar();
    }

    async Task Miniatura(Pieza p, CancellationToken cancelar)
    {
        if (p.E.Miniatura is not { } m) return;
        try
        {
            await turnoMiniaturas.WaitAsync(cancelar);
            try
            {
                if (await servicios.Motores.Bajar(m, cancelar) is not { } datos) return;
                p.Imagen = Imagenes.Leer(datos, 260);
                if (datos.Length < 200_000) p.Datos = datos;
            }
            finally { turnoMiniaturas.Release(); }
        }
        catch (OperationCanceledException) { }
    }

    public async Task Cargar()
    {
        if (Cargando || !A.HayMas) return;
        var testigo = trabajo.Token;
        Cargando = true;
        Aviso = "";
        try
        {
            int desde = A.Contenido.Count == 0 ? 1 : A.Contenido[^1].Numero + 1;
            var a = await servicios.Motores.Pagina(b, desde, testigo);
            if (testigo.IsCancellationRequested) return;
            if (a.Fallo is Fallo.SinContenido || a is { Fallo: Fallo.Ninguno, Contenido.Count: 0 }) b = b with { Mejor = A with { HayMas = false } };
            else if (a.Fallo != Fallo.Ninguno) Fallar(a);
            else
            {
                b = b with { Mejor = A with { Contenido = [.. A.Contenido, .. a.Contenido], HayMas = a.HayMas } };
                Anadir(a.Contenido);
            }
        }
        catch (OperationCanceledException) { return; }
        finally { if (testigo == trabajo.Token) Cargando = false; }
        Avisar(nameof(Subtitulo));
        Avisar(nameof(HayMas));
    }

    async Task Cambiar(Seccion s)
    {
        Parar();
        var testigo = trabajo.Token;
        Piezas.Clear();
        Filtrar();
        Cargando = true;
        Aviso = "";
        try
        {
            var r = await servicios.Motores.Buscar(s.Enlace, testigo, b.Sesion);
            if (testigo.IsCancellationRequested) return;
            Cargando = false;
            var a = r.Mejor with { Titulo = A.Titulo, Autor = A.Autor, Fuente = s.Enlace, Secciones = Secciones };
            if (a.Fallo == Fallo.Ninguno) Poner(a); else { Poner(a with { Contenido = [], HayMas = false }); Fallar(a); }
        }
        catch (OperationCanceledException) { }
    }

    void Fallar(Analisis a)
    {
        var m = Fallos.Explicar(a.Fallo, b.Red.Nombre);
        Aviso = $"{m.QueHaPasado} {m.QueHacer}";
        servicios.Registro.Anotar($"Cargar más de {b.Red.Nombre}: {a.Fallo}", a.Detalle);
    }

    /// <summary>Deja de cargar páginas y miniaturas.</summary>
    public void Parar()
    {
        trabajo.Cancel();
        trabajo = new();
        Cargando = false;
    }

    // ---------- Filtros ----------
    public IReadOnlyList<Eleccion<ClaseElemento?>> Filtros { get; private set; } = [];
    public bool HayFiltros => Filtros.Count > 0;
    Eleccion<ClaseElemento?> filtro = TodosLosFiltros[0];
    public Eleccion<ClaseElemento?> Filtro { get => filtro; set { if (value != null && Poner(ref filtro, value)) Filtrar(); } }
    public bool HayFechas => Piezas.Any(p => p.E.Fecha != null);
    string desde = "";
    public string Desde { get => desde; set { if (Poner(ref desde, value)) Filtrar(); } }

    static DateOnly? LeerFecha(string t) => DateOnly.TryParseExact(t.Trim(), ["d/M/yyyy", "d/M/yy", "d-M-yyyy", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
    public string ErrorFecha => desde.Trim().Length > 0 && LeerFecha(desde) is null ? Tr("Escribe la fecha como 01/11/2026.") : "";

    void Filtrar()
    {
        var clase = filtro.Valor;
        var fecha = LeerFecha(desde);
        foreach (var p in Piezas) p.Visible = (clase is null || p.E.Clase == clase) && (fecha is null || p.E.Fecha >= fecha);
        Avisar(nameof(ErrorFecha));
        Avisar(nameof(NingunaVisible));
        AvisarSeleccion();
    }
    public bool NingunaVisible => !Cargando && Piezas.All(p => !p.Visible);

    // ---------- Selección ----------
    bool marcando;
    void Marcar(Func<Pieza, bool> cuales)
    {
        marcando = true;
        foreach (var p in Piezas.Where(p => !p.SeAbre)) p.Elegida = cuales(p);
        marcando = false;
        AvisarSeleccion();
    }

    void AlElegir(Pieza p)
    {
        if (p.SeAbre) { if (p.E.Enlace is { } u) abrir(u); }
        else if (!marcando) AvisarSeleccion();
    }

    void AvisarSeleccion() { Avisar(nameof(Resumen)); Avisar(nameof(Nota)); Avisar(nameof(HayElegidas)); }
    public bool HayElegidas => Piezas.Any(p => p.Elegida);
    public string Resumen => Cuantos(Piezas.Count(p => p.Elegida), "{0} publicación seleccionada", "{0} publicaciones seleccionadas");
    public string Nota => Piezas.Count(p => p.Elegida && !p.Visible) is > 0 and var n ? Cuantos(n, "{0} de ellas no se ve con este filtro", "{0} de ellas no se ven con este filtro")
        : Piezas.Any(p => p.Tengo) ? Tr("Las que ya tienes en el historial se saltan") : Tr("Se guarda en {0}", servicios.Leer(servicios.DestinoDe(b.Red.Nombre)));

    // ---------- Formato común ----------
    public IReadOnlyList<OpcionFormato> Formatos { get; } = [
        new(Frase("Vídeos en MP4, fotos en original"), new Opciones()),
        new(Frase("Vídeos en MP4, fotos en JPG"), new Opciones { Foto = FormatoFoto.Jpg }),
        new(Frase("Solo el audio, en MP3"), new Opciones { Tipo = TipoDescarga.Audio })];
    OpcionFormato formato;
    public OpcionFormato Formato { get => formato; set { if (value != null && Poner(ref formato, value)) Avisar(nameof(VerCalidades)); } }

    public IReadOnlyList<OpcionFormato> Calidades { get; } = [new(Frase("La mejor calidad"), int.MaxValue), new(Frase("Hasta 1080p"), 1080), new(Frase("Hasta 720p"), 720), new(Frase("Hasta 480p"), 480)];
    OpcionFormato calidad;
    public OpcionFormato Calidad { get => calidad; set { if (value != null) Poner(ref calidad, value); } }
    public bool VerCalidades => ((Opciones)formato.Valor).Tipo == TipoDescarga.Video && Piezas.Any(p => p.E.Clase is ClaseElemento.Video or ClaseElemento.Carrusel);

    List<(Busqueda, Opciones, byte[]?)> Pedidos()
    {
        var o = (Opciones)formato.Valor;
        if (o.Tipo == TipoDescarga.Video && (int)calidad.Valor is var alto and < int.MaxValue) o = o with { Alto = alto };
        var r = new List<(Busqueda, Opciones, byte[]?)>();
        var elegidas = Piezas.Where(p => p.Elegida).ToArray();
        foreach (var p in elegidas.Where(p => p.E.Enlace != null))
        {
            var (e, foto) = (p.E, p.E.Clase is ClaseElemento.Foto);
            r.Add((new(e.Enlace!, Redes.Identificar(e.Enlace!), new(A.Motor, Fallo.Ninguno, "")
            {
                SinAbrir = true, Titulo = e.Titulo, Autor = e.Autor ?? A.Autor, Clave = e.Clave, Publicado = e.Fecha, Segundos = e.Segundos, Elementos = e.Archivos,
                TieneVideo = e.Clase == ClaseElemento.Video, TieneAudio = e.Clase is ClaseElemento.Video or ClaseElemento.Audio, TieneImagenes = foto || e.Clase == ClaseElemento.Carrusel
            }, []) { Sesion = b.Sesion }, o, p.Datos));
        }
        // Lo que no tiene dirección propia se pide junto: así el álbum se recorre una sola vez.
        var sueltas = elegidas.Where(p => p.E.Enlace is null).ToArray();
        if (sueltas.Length > 0)
            r.Add((b with
            {
                Mejor = A with
                {
                    EsLista = false, Contenido = [], Secciones = [], Solo = string.Join(',', sueltas.Select(p => p.E.Numero)), Elementos = sueltas.Sum(p => p.E.Archivos),
                    TieneImagenes = sueltas.Any(p => p.E.Clase is ClaseElemento.Foto or ClaseElemento.Carrusel), TieneVideo = sueltas.Any(p => p.E.Clase == ClaseElemento.Video)
                }
            }, o with { Tipo = TipoDescarga.Imagen }, sueltas[0].Datos));
        return r;
    }
}
