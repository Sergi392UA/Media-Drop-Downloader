using System.Collections.ObjectModel;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Un formato en la lista única del fragmento, que junta los de vídeo y los de solo audio.</summary>
public sealed record FormatoTrozo(TipoDescarga Tipo, object Valor, string Nombre) { public override string ToString() => Nombre; }

/// <summary>Un fragmento ya apuntado, a la espera de elegir otro.</summary>
public sealed class Trozo(double inicio, double fin, Action<Trozo> quitar) : Observable
{
    public double Inicio => inicio;
    public double Fin => fin;
    public string Texto => Tr("De {0} a {1}", Textos.HoraExacta(inicio), Textos.HoraExacta(fin));
    public Orden Quitar => new(() => quitar(this));
    public void Refrescar() => Avisar();
}

/// <summary>
/// La pantalla para elegir un fragmento viéndolo. Las horas son las mismas casillas de la ficha: si la vista previa falla,
/// se escriben a mano y todo lo demás sigue igual.
/// </summary>
public sealed class ModeloFragmento : Observable
{
    readonly Servicios servicios;
    readonly CancellationTokenSource fin = new();
    readonly Action<IReadOnlyList<(TimeSpan, TimeSpan)>> descargar;
    /// <summary>Las pruebas no hacen ruido.</summary>
    internal static bool ConSonido { get; set; } = true;
    Reproductor? reproductor;
    bool escribiendo;

    public ModeloFragmento(Servicios servicios, Ficha ficha, Action volver, Action<IReadOnlyList<(TimeSpan, TimeSpan)>> descargar, Action entero)
    {
        (this.servicios, F, this.descargar) = (servicios, ficha, descargar);
        Total = ficha.Busqueda!.Mejor.Segundos ?? 0;
        LeerCasillas();
        F.PropertyChanged += (_, e) => { if (!escribiendo && e.PropertyName is nameof(Ficha.Desde) or nameof(Ficha.Hasta)) { LeerCasillas(e.PropertyName); } if (e.PropertyName is "" or nameof(Ficha.FragmentoBien)) Avisar(nameof(SePuede)); };
        Volver = new(() => { Pausar(); volver(); });
        Entero = new(() => { Pausar(); entero(); });
        Tocar = new(() =>
        {
            if (reproductor is not { } r) return;
            if (r.Sonando) { r.Pausar(); return; }
            // Se para en el final del fragmento. Si ya estaba ahí, vuelve al principio; si se ha ido más allá, sigue hasta donde acabe.
            // La copia puede durar unas décimas menos de lo que dice la red.
            if (Math.Abs(Posicion - Math.Min(Fin, r.Dura)) < 0.15 || Posicion >= Math.Min(Total, r.Dura) - 0.15) r.Ir(Inicio);
            r.Tocar(r.Posicion < Fin ? Fin : Total);
        });
        InicioAqui = new(() => { double p = Redondo(Posicion); if (p > Fin - Minimo) Mover(Math.Min(p, Total - Minimo), Total); else Mover(p, Fin); });
        FinAqui = new(() => { double p = Redondo(Posicion); if (p < Inicio + Minimo) Mover(0, Math.Max(p, Minimo)); else Mover(Inicio, p); });
        Reintentar = new(() => _ = Preparar());
        Descargar = new(() =>
        {
            if (!SePuede) return;
            Pausar();
            var este = (Inicio, Fin);
            this.descargar([.. Otros.Select(t => (t.Inicio, t.Fin)).Append(este).Distinct().Select(x => (TimeSpan.FromSeconds(x.Item1), TimeSpan.FromSeconds(x.Item2)))]);
        });
        Otro = new(() =>
        {
            if (!SePuede) return;
            Pausar();
            if (!Otros.Any(t => t.Inicio == Inicio && t.Fin == Fin)) Otros.Add(new(Inicio, Fin, t => { Otros.Remove(t); Avisar(nameof(TextoDescargar)); Avisar(nameof(HayOtros)); }));
            // El siguiente empieza donde acaba este y dura lo mismo, si cabe.
            double largo = Fin - Inicio;
            if (Fin + Minimo > Total) Mover(0, Math.Min(largo, Total)); else Mover(Fin, Math.Min(Fin + largo, Total));
            Ir(Inicio);
            Avisar(nameof(TextoDescargar));
            Avisar(nameof(HayOtros));
        });
    }

    public Ficha F { get; }
    public Orden Volver { get; }
    public Orden Entero { get; }
    public Orden Tocar { get; }
    public Orden InicioAqui { get; }
    public Orden FinAqui { get; }
    public Orden Reintentar { get; }
    public Orden Descargar { get; }
    public Orden Otro { get; }

    public string Subtitulo => F.Autor.Length > 0 ? Tr("{0}, de {1}. Dura {2}", F.Titulo, F.Autor, Textos.Duracion(Total)) : Tr("{0}. Dura {1}", F.Titulo, Textos.Duracion(Total));
    public string TextoEntero => F.Busqueda!.Mejor.TieneVideo ? Tr("Descargar el vídeo entero") : Tr("Descargar el audio entero");
    public string Dura => Textos.Duracion(Total);
    public ObservableCollection<Trozo> Otros { get; } = [];
    public bool HayOtros => Otros.Count > 0;
    public string TextoDescargar => Otros.Count == 0 ? Tr("Descargar fragmento") : Cuantos(Otros.Count + (Otros.Any(t => t.Inicio == Inicio && t.Fin == Fin) ? 0 : 1), "Descargar {0} fragmento", "Descargar {0} fragmentos");
    public bool SePuede => F.FragmentoBien;

    // ---------- Las horas ----------
    const double Corto = 1;
    double Minimo => Math.Min(Corto, Total / 2);
    /// <summary>Lo que dura, en segundos. Es hasta donde llega la línea de tiempo.</summary>
    public double Total { get; }
    double inicio, final;
    public double Inicio { get => inicio; set => Llevar(Math.Clamp(Redondo(value), 0, final - Minimo), final, true); }
    public double Fin { get => final; set => Llevar(inicio, Math.Clamp(Redondo(value), inicio + Minimo, Total), false); }
    public double Posicion { get => reproductor?.Posicion ?? parada; set { if (Math.Abs(value - Posicion) > 0.001) Ir(Redondo(value)); } }
    double parada;

    public string TextoPosicion => Textos.Duracion(Math.Floor(Posicion));
    public string TextoFragmento => Tr("Fragmento de {0}", Textos.HoraExacta(Fin - Inicio));
    // Lo que oye quien usa un lector de pantalla: el número de segundos no dice nada.
    public string NombreInicio => Tr("Inicio del fragmento, {0}", Textos.HoraExacta(Inicio));
    public string NombreFin => Tr("Final del fragmento, {0}", Textos.HoraExacta(Fin));
    public string NombrePosicion => Tr("Posición, {0}", TextoPosicion);

    static double Redondo(double s) => Math.Round(s, 1);

    void Llevar(double i, double f, bool esInicio)
    {
        if (i == inicio && f == final) return;
        Mover(i, f);
        // Al llevar un tirador se ve por dónde se corta.
        Ir(esInicio ? i : f);
    }

    void Mover(double i, double f)
    {
        bool a = i != inicio, b = f != final;
        (inicio, final) = (i, f);
        escribiendo = true;
        if (a) F.Desde = Textos.HoraExacta(i);
        if (b) F.Hasta = Textos.HoraExacta(f);
        escribiendo = false;
        AvisarHoras();
    }

    /// <summary>Lo escrito a mano mueve los tiradores en cuanto tiene sentido.</summary>
    void LeerCasillas(string? cual = null)
    {
        if (Textos.LeerHora(F.Desde)?.TotalSeconds is not { } i || Textos.LeerHora(F.Hasta)?.TotalSeconds is not { } f || i >= f || f > Total + 1)
        {
            if (final == 0) (inicio, final) = (0, Total);
            return;
        }
        (inicio, final) = (i, Math.Min(f, Total));
        AvisarHoras();
        if (cual != null) Ir(cual == nameof(Ficha.Desde) ? inicio : final);
    }

    void AvisarHoras()
    {
        foreach (var n in new[] { nameof(Inicio), nameof(Fin), nameof(NombreInicio), nameof(NombreFin), nameof(TextoFragmento), nameof(TextoDescargar), nameof(SePuede) }) Avisar(n);
    }
    void AvisarPosicion() { Avisar(nameof(Posicion)); Avisar(nameof(TextoPosicion)); Avisar(nameof(NombrePosicion)); }

    void Ir(double s)
    {
        parada = Math.Clamp(s, 0, Total);
        if (reproductor is { } r) r.Ir(parada); else AvisarPosicion();
    }

    // ---------- Formato y calidad ----------
    public IReadOnlyList<FormatoTrozo> Formatos => formatos ??= Montar();
    IReadOnlyList<FormatoTrozo>? formatos;
    IReadOnlyList<FormatoTrozo> Montar()
    {
        bool video = F.Tipos.Any(t => t.Tipo == TipoDescarga.Video && t.Disponible), audio = F.Tipos.Any(t => t.Tipo == TipoDescarga.Audio && t.Disponible);
        return [.. video ? F.FormatosDe(TipoDescarga.Video).Select(f => new FormatoTrozo(TipoDescarga.Video, f.Valor, f.ToString())) : [],
            .. audio ? F.FormatosDe(TipoDescarga.Audio).Select(f => new FormatoTrozo(TipoDescarga.Audio, f.Valor, video ? Tr("Solo el audio, en {0}", f.Valor.ToString()!.ToUpperInvariant()) : f.ToString())) : []];
    }
    public FormatoTrozo? Formato
    {
        get => Formatos.FirstOrDefault(x => x.Tipo == F.Tipo?.Tipo && x.Valor.Equals(F.Formato?.Valor));
        set
        {
            if (value is null || value == Formato) return;
            F.Tipo = F.Tipos.First(t => t.Tipo == value.Tipo);
            F.Formato = F.Formatos.First(x => x.Valor.Equals(value.Valor));
            Avisar();
        }
    }

    /// <summary>Sin el tamaño, que es el del vídeo entero.</summary>
    public IReadOnlyList<string> Calidades => [.. F.Calidades.Select(c => c.Titulo)];
    public string? Calidad { get => F.Calidad?.Titulo; set { if (value != null && F.Calidades.FirstOrDefault(c => c.Titulo == value) is { } c) F.Calidad = c; } }

    // ---------- La vista previa ----------
    public bool Preparando { get; private set; }
    public bool Fallida { get; private set; }
    public bool Lista => reproductor != null;
    double? avance;
    public double Avance => avance ?? 0;
    public bool SinAvance => Preparando && avance is null;
    public string TextoAvance => avance is { } a ? Tr("Preparando la vista previa, {0:0} %", a * 100) : Tr("Preparando la vista previa");
    public bool Sonando => reproductor?.Sonando == true;
    public string TextoTocar => Sonando ? Tr("Pausar") : Tr("Reproducir");
    /// <summary>Sin vídeo se enseña su carátula, y debajo las ondas del sonido.</summary>
    public bool HayImagen => F.Busqueda!.Mejor.TieneVideo;
    public bool VerMiniatura => !HayImagen || !Lista;
    public ImageSource? Tira { get; private set; }
    public ImageSource? Ondas => HayImagen ? null : Tira;
    public ImageSource? Imagenes => HayImagen ? Tira : null;
    /// <summary>Una imagen de 640 × 360 en BGRA. Solo vale mientras dura la llamada.</summary>
    public event Action<byte[]>? AlPintar;

    public async Task Preparar()
    {
        if (Preparando || Lista || fin.IsCancellationRequested) return;
        (Preparando, Fallida, avance) = (true, false, null);
        Avisar();
        var b = F.Busqueda!;
        // Los avisos llegan desde otro hilo.
        var alLlegar = new Progress<double?>(x => { if (!Preparando || x is null) return; avance = x; Avisar(nameof(Avance)); Avisar(nameof(SinAvance)); Avisar(nameof(TextoAvance)); });
        VistaPrevia? v = null;
        try
        {
            (v, var fallo, string detalle) = await VistaPrevia.Preparar(servicios.Motores, b, servicios.Ajustes.LimiteMB * 1048576L, ((IProgress<double?>)alLlegar).Report, fin.Token);
            if (v is null) servicios.Registro.Anotar($"Vista previa de {b.Red.Nombre}: {fallo}", detalle);
        }
        catch (OperationCanceledException) { }
        Preparando = false;
        if (fin.IsCancellationRequested) { v?.Dispose(); return; }
        Fallida = v is null;
        if (v != null)
        {
            reproductor = new(v, ConSonido);
            reproductor.Cambio += () => { parada = reproductor.Posicion; AvisarPosicion(); if (sonaba != Sonando) { sonaba = Sonando; Avisar(nameof(Sonando)); Avisar(nameof(TextoTocar)); } };
            reproductor.AlPintar += x => AlPintar?.Invoke(x);
        }
        Avisar();
        if (v is null) return;
        Ir(parada > 0 ? parada : Inicio);
        try { if (await v.Tira(fin.Token) is { } t) { Tira = MediaDropDownloader.Imagenes.Leer(t, 1920); Avisar(nameof(Imagenes)); Avisar(nameof(Ondas)); } }
        catch (OperationCanceledException) { }
    }
    bool sonaba;

    public void Pausar() => reproductor?.Pausar();
    /// <summary>Otra ventana enseña esta pantalla: que vuelva a llegarle la imagen.</summary>
    public void Repintar() { if (Lista && !Sonando) Ir(Posicion); }
    public void CambiarIdioma() { formatos = null; foreach (var t in Otros) t.Refrescar(); Avisar(); }

    /// <summary>Para lo que esté en marcha y borra la copia.</summary>
    public Task Soltar()
    {
        fin.Cancel();
        reproductor?.Dispose();
        return reproductor?.Borrada ?? Task.CompletedTask;
    }
}
