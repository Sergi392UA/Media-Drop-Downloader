using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public enum EstadoVersion { AlDia, HayNueva, Actualizando, Actualizada, Fallo }

/// <summary>Un paso de la actualización, en la lista numerada.</summary>
public sealed class PasoVisible(int numero, string texto) : Observable
{
    double? avance; bool hecho;
    public int Numero => numero;
    public string Texto => Tr(texto);
    public bool Hecho => hecho;
    public bool EnCurso => avance != null && !hecho;
    public string Estado => hecho ? Tr("Hecho") : avance is not { } a ? "" : a > 0 ? Tr("{0:0} %", a * 100) : Tr("En curso");
    public void Poner(double? a, bool h) { (avance, hecho) = (a, h); Avisar(); }
}

/// <summary>La versión de la aplicación en Ajustes: avisa de las nuevas, las instala si se pide y trae los datos de otra carpeta.</summary>
public sealed class ModeloVersion : Observable
{
    readonly Servicios s;
    readonly Func<Cola> cola;
    readonly Func<bool> motoresOcupados;
    readonly ActualizadorApp a;
    CancellationTokenSource? corte;
    Task trabajo = Task.CompletedTask;
    Paquete? nueva;
    EstadoCambio? cambio;
    EstadoVersion estado;
    string motivo = "", mensaje = "";
    Func<string> datos = () => "";
    bool buscando, trayendo, cambiando;

    public ModeloVersion(Servicios s, Func<Cola> cola, Func<bool> motoresOcupados)
    {
        (this.s, this.cola, this.motoresOcupados, a) = (s, cola, motoresOcupados, s.Version);
        cambio = a.Cambio.Leer();
        nueva = a.Leer(s.Ajustes.VersionNueva);
        if (cambio is { Paso: PasoCambio.Fallida }) motivo = Contar(cambio);
        else if (cambio is { Paso: PasoCambio.Vuelta } v)
        {
            // Quien ha vuelto atrás no quiere que le ofrezcan otra vez lo mismo.
            s.Cambiar(x => x with { VersionSaltada = v.A });
            mensaje = Tr("Has vuelto a la {0}. De la {1} ya no se avisará.", Corta(a.Version), Corta(v.A));
            a.Cambio.Olvidar();
            cambio = null;
        }
        Colocar();
        Buscar = new(() => _ = Comprobar());
        Actualizar = new(() => _ = Lanzar());
        Cancelar = new(() => corte?.Cancel());
        Saltar = new(() => { s.Cambiar(x => x with { VersionSaltada = nueva?.Version }); Mensaje = Tr("De la {0} ya no se avisará.", Corta(nueva!.Version)); Colocar(); });
        VerNovedades = new(() => Carpetas.AbrirEnlace(nueva is null ? ActualizadorApp.Pagina : $"{ActualizadorApp.Pagina}/tag/v{nueva.Version}"));
        CerrarFallo = new(() => { motivo = ""; if (cambio is { Paso: PasoCambio.Fallida }) { a.Cambio.Olvidar(); cambio = null; } Colocar(); });
        Volver = new(() => _ = VolverAtras());
        BorrarCopia = new(() =>
        {
            if (!Confirmar(Tr("¿Borrar la copia de la {0}?", Corta(cambio!.De)), Tr("Ya no podrás volver a ella desde aquí. También se borra la copia del historial y los ajustes que se guardó al actualizar. Los que usas ahora no se tocan."), Tr("Borrar"))) return;
            a.Cambio.Olvidar();
            cambio = null;
            Colocar();
        });
        Traer = new(() => { if (!trayendo && ElegirCarpeta() is { } c) _ = TraerDe(c); });
    }

    public Orden Buscar { get; }
    public Orden Actualizar { get; }
    public Orden Cancelar { get; }
    public Orden Saltar { get; }
    public Orden VerNovedades { get; }
    public Orden CerrarFallo { get; }
    public Orden Volver { get; }
    public Orden BorrarCopia { get; }
    public Orden Traer { get; }

    // Las pone la ventana.
    public Func<string?> ElegirCarpeta { get; set; } = () => null;
    public Func<string, string, string, bool> Confirmar { get; set; } = (_, _, _) => false;
    /// <summary>Cierra la aplicación sin preguntar por las descargas: ya están en pausa y apuntadas.</summary>
    public Action Cerrar { get; set; } = () => { };
    public Func<Action> PausarDescargas { get; set; } = () => () => { };
    public Action AlTraer { get; set; } = () => { };
    public Action AlTraerHistorial { get; set; } = () => { };

    /// <summary>«1.4.0» se lee mejor como «1.4».</summary>
    static string Corta(string v) => v.EndsWith(".0") && v.Count(c => c == '.') == 2 ? v[..^2] : v;

    // ---------- Lo que se ve ----------
    public EstadoVersion Estado { get => estado; private set { estado = value; Avisar(); } }
    void Colocar() => Estado = motivo.Length > 0 ? EstadoVersion.Fallo : nueva != null && nueva.Version != s.Ajustes.VersionSaltada ? EstadoVersion.HayNueva
        : cambio is { Paso: PasoCambio.Hecha } ? EstadoVersion.Actualizada : EstadoVersion.AlDia;

    public bool AlDia => Estado == EstadoVersion.AlDia;
    public bool HayNueva => Estado == EstadoVersion.HayNueva;
    public bool Actualizando => Estado == EstadoVersion.Actualizando;
    public bool Actualizada => Estado == EstadoVersion.Actualizada;
    public bool Fallo => Estado == EstadoVersion.Fallo;
    public bool Ocupada => Actualizando;
    public bool VerIntacto => HayNueva || Actualizando;
    public bool Libre => !buscando;

    public string Arriba => Estado switch
    {
        EstadoVersion.HayNueva => Tr("Tienes la {0}", Corta(a.Version)),
        EstadoVersion.Actualizando => Tr("De la {0} a la {1}", Corta(a.Version), Corta(nueva!.Version)),
        EstadoVersion.Actualizada => Tr("Actualizada"),
        EstadoVersion.Fallo => Tr("Sigues con la {0}", Corta(a.Version)),
        _ => ""
    };
    public string Titulo => Estado switch
    {
        EstadoVersion.HayNueva => Tr("La versión {0} está lista", Corta(nueva!.Version)),
        EstadoVersion.Actualizando => Tr("Actualizando"),
        EstadoVersion.Actualizada => Tr("Ya tienes la {0}", Corta(a.Version)),
        EstadoVersion.Fallo => Tr("No se ha podido actualizar"),
        _ => Tr("Versión {0}", Corta(a.Version))
    };
    public string Texto => Estado switch
    {
        EstadoVersion.Actualizada => Tr("Tus descargas, colecciones y ajustes siguen igual. La {0} se guarda por si algo no va bien.", Corta(cambio!.De)),
        EstadoVersion.Fallo => motivo + " " + Tr("No has perdido nada."),
        EstadoVersion.AlDia => buscando ? Tr("Buscando") : s.Ajustes.VersionComprobada?.ToLocalTime() is { } f ? Tr("Comprobado {0}, {1}", Textos.EnFrase(Textos.Dia(f, DateTime.Now)), Textos.Hora(f)) : Tr("Sin comprobar"),
        _ => ""
    };
    public IReadOnlyList<string> Novedades => HayNueva ? nueva!.NovedadesEn(Actual.Codigo) : [];
    /// <summary>Mientras se cambian los archivos ya no se puede cancelar.</summary>
    public bool SePuedeCancelar => Actualizando && !cambiando;
    public string TextoVolver => cambio is { } c ? Tr("Volver a la {0}", Corta(c.De)) : "";
    public string TextoBorrar => cambio is { } c ? Tr("Borrar la copia de la {0}", Corta(c.De)) : "";
    public string Mensaje { get => mensaje; private set => Poner(ref mensaje, value); }
    /// <summary>Se vuelve a escribir si, al traer los ajustes, cambia el idioma.</summary>
    public string MensajeDatos => datos();
    void DecirDeDatos(Func<string> que) { datos = que; Avisar(nameof(MensajeDatos)); }

    public IReadOnlyList<PasoVisible> Pasos { get; } = [new(1, Frase("Descargar la versión nueva")), new(2, Frase("Comprobar que es la oficial y está entera")), new(3, Frase("Guardar una copia de tus datos y de la versión actual")), new(4, Frase("Cambiar los archivos y volver a abrir"))];

    /// <summary>Abajo a la izquierda. Vacío si no hay nada que decir.</summary>
    public string EstadoCorto => Actualizando ? Tr("Actualizando") : Fallo ? Tr("No se ha podido actualizar") : HayNueva && Avisa ? Tr("Versión {0} disponible", Corta(nueva!.Version)) : recien ? Titulo : "";
    /// <summary>La que se acaba de poner: se dice hasta que se cierre, porque al volver a abrir no se está en Ajustes.</summary>
    bool recien;

    public bool Avisa { get => s.Ajustes.AvisarVersion; set { s.Cambiar(x => x with { AvisarVersion = value }); Avisar(); if (value) _ = ComprobarSiToca(); } }

    public void CambiarIdioma() { mensaje = ""; if (cambio is { Paso: PasoCambio.Fallida }) motivo = Contar(cambio); Avisar(); foreach (var p in Pasos) p.Poner(null, false); }

    static string Contar(EstadoCambio c) => c.Motivo switch
    {
        MotivoFallo.NoArranca => Tr("La versión {0} no llegó a abrirse en este equipo. La aplicación ha vuelto sola a la que tenías, con tus datos como estaban.", Corta(c.A)),
        MotivoFallo.NoCoincide => Tr("Los archivos descargados cambiaron antes de instalarse, así que no se han usado."),
        MotivoFallo.SeCorto => Tr("La actualización se cortó a mitad, y la aplicación ha vuelto sola a la versión que tenías."),
        _ => Tr("Windows no dejó cambiar los archivos. Puede que fuera el antivirus. Se ha quedado todo como estaba.")
    };

    /// <summary>Para enseñar cada tarjeta en las pruebas sin descargar nada.</summary>
    internal void Ensenar(Paquete? nueva, EstadoCambio? cambio, bool actualizando = false)
    {
        (this.nueva, this.cambio, motivo) = (nueva, cambio, cambio is { Paso: PasoCambio.Fallida } ? Contar(cambio) : "");
        if (!actualizando) { Colocar(); return; }
        for (int i = 0; i < Pasos.Count; i++) Pasos[i].Poner(i == 1 ? .4 : null, i < 1);
        Estado = EstadoVersion.Actualizando;
    }

    // ---------- Buscar ----------

    /// <summary>La versión recién puesta ha enseñado su ventana: ya se puede fiar de ella.</summary>
    public void YaFunciona()
    {
        if (a.Cambio.Leer() is not { Paso: PasoCambio.Probando }) return;
        try { a.Cambio.Confirmar(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s.Registro.Anotar("Confirmar la versión nueva", e.Message); return; }
        cambio = a.Cambio.Leer();
        s.Cambiar(x => x with { VersionNueva = null, VersionSaltada = null });
        (nueva, recien) = (null, true);
        Colocar();
    }

    public Task ComprobarSiToca() => !Avisa || s.Ajustes.VersionComprobada > DateTime.UtcNow.AddDays(-1) ? Task.CompletedTask : Comprobar(callada: true);

    public async Task Comprobar(bool callada = false)
    {
        if (buscando || Actualizando) return;
        buscando = true;
        Mensaje = "";
        Avisar();
        string fin = "";
        try
        {
            string? firmado = await a.Buscar();
            nueva = a.Leer(firmado);
            s.Cambiar(x => x with { VersionNueva = firmado, VersionComprobada = DateTime.UtcNow, VersionSaltada = callada ? x.VersionSaltada : null });
            if (nueva is null) fin = Tr("Tienes la última versión.");
        }
        catch (ErrorActualizacion e) { fin = e.Message; if (callada) s.Registro.Anotar("Buscar versión nueva", e.Message); }
        buscando = false;
        if (!callada) Mensaje = fin;
        Colocar();
    }

    // ---------- Actualizar ----------

    public Task Lanzar() => trabajo = Hacer();

    async Task Hacer()
    {
        if (Actualizando || nueva is null || buscando) return;
        if (motoresOcupados()) { Mensaje = Tr("Se está actualizando un motor. Espera a que termine."); return; }
        if (cola().HayGrabaciones) { Mensaje = Tr("Se está grabando un directo. Actualiza cuando termine."); return; }
        Action seguir = () => { };
        if (cola().HayEnMarcha)
        {
            if (!Confirmar(Tr("Hay descargas en marcha"), Tr("Para actualizar hay que ponerlas en pausa. Al volver a abrir podrás seguir con ellas; lo que esté a medias empezará de nuevo."), Tr("Pausar y actualizar"))) return;
            seguir = PausarDescargas();
        }
        motivo = "";
        Mensaje = "";
        cola().Detenida = true;
        cambiando = false;
        foreach (var p in Pasos) p.Poner(null, false);
        using var c = corte = new();
        Estado = EstadoVersion.Actualizando;
        try
        {
            for (int i = 0; i < 150 && cola().HayEnMarcha; i++) await Task.Delay(100, c.Token);
            var ventana = SynchronizationContext.Current;
            void Paso(PasoActualizar cual, double x)
            {
                void Poner() { for (int i = 0; i < Pasos.Count; i++) Pasos[i].Poner(i == (int)cual ? x : null, i < (int)cual); }
                if (ventana is null) Poner(); else ventana.Post(_ => Poner(), null);
            }
            await Task.Run(() => a.Preparar(s.Ajustes.VersionNueva!, s.Sitio.Datos, s.Historial.Copiar, s.Argumentos, Paso, c.Token), c.Token);
            cambiando = true;
            Paso(PasoActualizar.Cambiar, 0);
            Avisar();
            if (await a.Relevar(Relevo.Aplicar)) { Cerrar(); return; }
            motivo = Tr("Windows no ha dejado abrir el programa que cambia los archivos. Puede que sea el antivirus.");
        }
        catch (OperationCanceledException) { Mensaje = Tr("Actualización cancelada. Sigues con la {0}.", Corta(a.Version)); }
        catch (ErrorActualizacion e) { motivo = e.Message; }
        corte = null;
        if (motivo.Length > 0) s.Registro.Anotar("Actualizar la aplicación", motivo);
        cambio = a.Cambio.Leer() is { Paso: PasoCambio.Hecha } h ? h : null; // La copia de la vez anterior, si ha quedado.
        cola().Detenida = false;
        seguir();
        Colocar();
    }

    /// <summary>Corta la descarga, si la hay, y espera a que suelte los archivos.</summary>
    public async Task Parar() { try { corte?.Cancel(); } catch (ObjectDisposedException) { } if (!cambiando) await Task.WhenAny(trabajo, Task.Delay(TimeSpan.FromSeconds(15))); }

    async Task VolverAtras()
    {
        if (cambio is not { } c || cambiando) return;
        if (cola().HayGrabaciones) { Mensaje = Tr("Se está grabando un directo. Espera a que termine."); return; }
        if (!Confirmar(Tr("¿Volver a la {0}?", Corta(c.De)), Tr("La aplicación se cierra y se abre con la versión anterior. Tus descargas, colecciones y ajustes se quedan como están ahora."), Tr("Volver"))) return;
        cambiando = true;
        if (await a.Relevar(Relevo.Volver)) { Cerrar(); return; }
        cambiando = false;
        Mensaje = Tr("La copia de la {0} no está entera, así que no se puede volver a ella. Puedes descargarla de GitHub.", Corta(c.De));
    }

    // ---------- Traer mis datos ----------

    public async Task TraerDe(string carpeta)
    {
        trayendo = true;
        DecirDeDatos(() => Tr("Leyendo la otra carpeta"));
        try
        {
            Ajustes? otros = null;
            var d = await Task.Run(() => TraerDatos.Traer(carpeta, s.Sitio, s.Historial, x => otros = x));
            // Lo que es de cada copia no se trae: qué motores hay y de qué versión se ha avisado.
            if (otros is { } o) s.Cambiar(x => o with { MotoresComprobados = x.MotoresComprobados, MotoresNuevos = x.MotoresNuevos, VersionComprobada = x.VersionComprobada, VersionNueva = x.VersionNueva, VersionSaltada = x.VersionSaltada });
            string Descargas() => Cuantos(d.Descargas, "{0} descarga", "{0} descargas");
            string Colecciones() => Cuantos(d.Colecciones, "{0} colección", "{0} colecciones");
            DecirDeDatos(() => ((d.Descargas, d.Colecciones) switch { (0, 0) => Tr("El historial ya lo tenías todo."), (_, 0) => Tr("Añadido: {0}.", Descargas()), (0, _) => Tr("Añadido: {0}.", Colecciones()), _ => Tr("Añadido: {0} y {1}.", Descargas(), Colecciones()) })
                + (d.Ajustes ? " " + Tr("Los ajustes son ahora los de la otra carpeta.") : "")
                + (d.EnLaAntigua > 0 ? "\n" + Cuantos(d.EnLaAntigua, "No borres la carpeta antigua: dentro sigue {0} archivo descargado.", "No borres la carpeta antigua: dentro siguen {0} archivos descargados.") : ""));
            AlTraerHistorial();
            AlTraer();
        }
        catch (ErrorActualizacion e) { DecirDeDatos(() => e.Message); }
        trayendo = false;
    }
}
