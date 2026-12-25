using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Una opción de un desplegable. El texto se guarda en español y se traduce al enseñarlo.</summary>
public sealed record Eleccion<T>(string Texto, T Valor) { public override string ToString() => Tr(Texto); }

/// <summary>Un motor en la lista de Ajustes.</summary>
public sealed class FilaMotor : Observable
{
    public FilaMotor(MotorExterno m, Action<FilaMotor> actualizar, Action<FilaMotor> restaurar)
    {
        Motor = m;
        Actualizar = new(() => actualizar(this));
        Restaurar = new(() => restaurar(this));
    }
    public MotorExterno Motor { get; }
    public Orden Actualizar { get; }
    public Orden Restaurar { get; }
    public string? Version, Nueva, Anterior;
    public Publicacion? Publicacion;
    public double? Avance;
    public bool Leida;

    public string Nombre => Motor.Nombre;
    public string Para => Tr(Motor.Para);
    public string Estado => Avance is { } a ? a < 1 ? Tr("Descargando, {0:0} %", a * 100) : Tr("Comprobando") : Version ?? (Leida ? Tr("No funciona o falta") : "");
    public string TextoActualizar => Avance is null && Nueva != null ? Version is null ? Tr("Instalar {0}", Nueva) : Tr("Actualizar a {0}", Nueva) : "";
    public string TextoRestaurar => Avance is null && Anterior != null && (Version is null || Actualizador.EsPosterior(Version, Anterior)) ? Tr("Volver a {0}", Anterior) : "";
    public void Refrescar() => Avisar();
}

/// <summary>Una red en la tarjeta de la sesión.</summary>
public sealed class FilaSesion : Observable
{
    public FilaSesion(Red red, Action<FilaSesion> olvidar) { Red = red; Olvidar = new(() => olvidar(this)); }
    public Red Red { get; }
    public string Nombre => Red.Nombre;
    public Orden Olvidar { get; }
    public EstadoSesion Sesion;
    public bool Siempre { get; set; }
    public bool Encontrada => Sesion == EstadoSesion.Disponible;
    public string Estado => Sesion == EstadoSesion.SinMirar ? "" : Encontrada ? Tr("Sesión encontrada")
        : Sesion switch
        {
            EstadoSesion.Posible => Tr("Hay cookies de esta web"),
            EstadoSesion.Protegida => Tr("Protegida por el navegador"),
            EstadoSesion.EnUso => Tr("Sin mirar: navegador abierto"),
            _ => Tr("Solo contenido público")
        };
    public string TextoOlvidar => Tr("Se usa sin preguntar. Volver a preguntar en {0}", Nombre);
    public void Refrescar() => Avisar();
}

public sealed class ModeloAjustes : Observable
{
    readonly Servicios s;
    readonly Func<Cola> cola;
    bool ocupado;

    public ModeloAjustes(Servicios s, Func<Cola> cola)
    {
        this.s = s;
        this.cola = cola;
        Version = new(s, cola, () => ocupado) { AlTraer = () => Avisar() };
        Motores = [.. Actualizador.Todos.Select(m => new FilaMotor(m, f => _ = Actualizar(f), f => _ = Restaurar(f)))];
        foreach (var f in Motores) f.Nueva = s.Ajustes.MotoresNuevos.GetValueOrDefault(f.Nombre);
        Sesiones = Filas();
        ElegirCookies = new(() =>
        {
            if (ElegirArchivo() is not { } f) return;
            ErrorCookies = s.PonerArchivoCookies(f) ? "" : Tr("Ese archivo no es un cookies.txt con el formato de Netscape, el que exportan los navegadores.");
            _ = LeerSesiones();
        });
        QuitarCookies = new(() => { s.PonerArchivoCookies(null); ErrorCookies = ""; _ = LeerSesiones(); });
        BuscarActualizaciones = new(() => _ = Comprobar());
        CambiarCarpeta = new(() => { if (ElegirCarpeta() is { } c) PonerCarpeta(c); });
        CarpetaNormal = new(() => PonerCarpeta(null));
        CarpetaWindows = new(() => PonerCarpeta(s.DescargasDeWindows));
    }

    public ModeloVersion Version { get; }
    public Orden BuscarActualizaciones { get; }
    public Orden CambiarCarpeta { get; }
    public Orden CarpetaNormal { get; }
    public Orden CarpetaWindows { get; }
    /// <summary>La pone la ventana.</summary>
    public Func<string?> ElegirCarpeta { get; set; } = () => null;

    // ---------- Sesión ----------
    static readonly string[] Primero = ["Instagram", "Facebook", "TikTok", "X", "YouTube", "Reddit"];
    IReadOnlyList<FilaSesion> sesiones = [];
    public IReadOnlyList<FilaSesion> Sesiones { get => sesiones; private set => Poner(ref sesiones, value); }

    /// <summary>Las redes conocidas y, detrás, cualquier otra web en la que se eligió «siempre», para poder deshacerlo.</summary>
    IReadOnlyList<FilaSesion> Filas()
    {
        var conocidas = Redes.ConSesion.OrderBy(r => Array.IndexOf(Primero, r.Nombre) is >= 0 and var i ? i : 9).ToArray();
        var otras = s.Ajustes.RedesConSesion.Where(n => conocidas.All(r => r.Nombre != n)).Select(Redes.DeNombre);
        return [.. conocidas.Concat(otras).Select(r => new FilaSesion(r, f => { s.PonerSiempre(f.Nombre, false); _ = LeerSesiones(); }))];
    }
    public Orden ElegirCookies { get; }
    public Orden QuitarCookies { get; }
    /// <summary>La pone la ventana.</summary>
    public Func<string?> ElegirArchivo { get; set; } = () => null;
    public bool SesionNavegador { get => s.Ajustes.SesionNavegador; set { s.Cambiar(a => a with { SesionNavegador = value }); _ = LeerSesiones(); } }
    public bool VerSesiones => SesionNavegador || s.UsaArchivo;
    IReadOnlyList<Navegador> navegadores = [];
    /// <summary>Los que hay instalados. Se elige solo si hay más de uno.</summary>
    public IReadOnlyList<Navegador> Navegadores { get => navegadores; private set => Poner(ref navegadores, value); }
    public bool VerNavegadores => SesionNavegador && !s.UsaArchivo && Navegadores.Count > 1;
    Navegador? navegador;
    public Navegador? Navegador
    {
        get => navegador;
        set { if (value is null || value.Id == navegador?.Id) return; navegador = value; s.Cambiar(a => a with { Navegador = value.Id }); _ = LeerSesiones(); }
    }
    /// <summary>Por qué no se puede usar el navegador elegido, y qué hacer.</summary>
    public string NotaNavegador => !SesionNavegador || s.UsaArchivo ? "" : Navegador is not { } n ? Tr("No se ha encontrado ningún navegador compatible en este equipo.")
        : Sesiones.Any(f => f.Sesion == EstadoSesion.EnUso) ? Tr("{0} no deja mirar sus sesiones mientras está abierto. Ciérralo del todo y vuelve a entrar en Ajustes.", n)
        : Sesiones.Any(f => f.Sesion == EstadoSesion.Protegida) ? Tr("{0} cifra sus sesiones para que ningún otro programa las lea, y esta aplicación no se salta esa protección. Puedes usar Firefox, que sí lo permite, o exportar desde {0} un archivo de cookies y elegirlo aquí.", n)
        : "";
    public string ArchivoCookies => s.Ajustes.ArchivoCookies is { } f ? Tr("Se usa «{0}» en lugar del navegador.", System.IO.Path.GetFileName(f.Completa)) : "";
    public string TextoElegirCookies => s.UsaArchivo ? Tr("Elegir otro archivo") : Tr("Usar un archivo de cookies");
    string errorCookies = "";
    public string ErrorCookies { get => errorCookies; private set => Poner(ref errorCookies, value); }

    int lectura;
    public async Task LeerSesiones()
    {
        int esta = ++lectura;
        // Apagada, ni siquiera se mira qué navegadores hay.
        IReadOnlyList<Navegador> hay = SesionNavegador ? await Task.Run(s.Sesiones.Instalados) : [];
        if (esta != lectura) return;
        if (!hay.Select(n => n.Id).SequenceEqual(Navegadores.Select(n => n.Id))) Navegadores = hay;
        navegador = Navegadores.FirstOrDefault(n => n.Id == s.Ajustes.Navegador) ?? Navegadores.FirstOrDefault();
        foreach (var p in new[] { nameof(SesionNavegador), nameof(VerSesiones), nameof(VerNavegadores), nameof(Navegador), nameof(ArchivoCookies), nameof(TextoElegirCookies) }) Avisar(p);
        var filas = Filas();
        if (!filas.Select(f => f.Nombre).SequenceEqual(Sesiones.Select(f => f.Nombre))) Sesiones = filas;
        var ajustes = s.Ajustes;
        var estados = await Task.Run(() => s.Sesiones.Estados(ajustes, [.. Sesiones.Select(f => f.Red)]));
        if (esta != lectura) return; // Se ha cambiado algo mientras tanto.
        for (int i = 0; i < Sesiones.Count; i++)
        {
            Sesiones[i].Sesion = estados[i];
            Sesiones[i].Siempre = s.SiempreConSesion(Sesiones[i].Nombre);
            Sesiones[i].Refrescar();
        }
        Avisar(nameof(NotaNavegador));
    }

    // ---------- Dónde y cómo se guarda ----------
    public string Carpeta => Textos.Ruta(s.Destino, "\\");
    string errorCarpeta = "";
    public string ErrorCarpeta { get => errorCarpeta; private set => Poner(ref errorCarpeta, value); }
    void PonerCarpeta(string? c)
    {
        ErrorCarpeta = s.CambiarDestino(c) ? "" : Tr("En esa carpeta no se puede escribir. Se queda la que había.");
        Avisar(nameof(Carpeta));
    }

    // Los modelos son un punto de partida; el nombre se termina de montar a mano.
    public IReadOnlyList<Eleccion<string?>> Modelos { get; } = [new(Frase("Autor - Título"), Plantilla.PorDefecto), new(Frase("Solo el título"), "{título}"),
        new(Frase("Fecha - Autor - Título"), "{fecha} - {autor} - {título}"), new(Frase("Red - Título (calidad)"), "{red} - {título} ({calidad})"), new(Frase("A medida"), null)];
    public Eleccion<string?> Modelo { get => Modelos.FirstOrDefault(m => m.Valor == Plantilla.Canonica(PlantillaNombre)) ?? Modelos[^1]; set { if (value?.Valor is { } v) PlantillaNombre = Plantilla.EnPantalla(v); } }
    public IReadOnlyList<DatoNombre> DatosNombre => Plantilla.Datos;
    string? plantilla;
    /// <summary>Se guarda según se escribe, salvo que esté a medias o mal.</summary>
    public string PlantillaNombre
    {
        get => plantilla ?? Plantilla.EnPantalla(s.Ajustes.Nombre);
        set
        {
            plantilla = value;
            if (ErrorNombre.Length == 0) s.Cambiar(a => a with { Nombre = Plantilla.Canonica(value.Trim()) });
            foreach (var p in new[] { nameof(PlantillaNombre), nameof(Modelo), nameof(ErrorNombre), nameof(EjemploNombre) }) Avisar(p);
        }
    }
    public string ErrorNombre => string.IsNullOrWhiteSpace(PlantillaNombre) ? Tr("Escribe algo o pulsa un dato. Mientras tanto se usa el último nombre que valía.")
        : Plantilla.Desconocido(PlantillaNombre) is { } d ? Tr("No existe el dato {0}. Usa los botones de abajo para no equivocarte.", d) : "";
    public string EjemploNombre => ErrorNombre.Length > 0 ? "" : Tr("Quedará así: {0}", Plantilla.Nombre(PlantillaNombre,
        new("Horno Claudia", Tr("Pan de masa madre"), new(2026, 12, 20), "YouTube", "1080p", "dQw4w9WgXcQ", DateTime.Now)) + ".mp4");

    public IReadOnlyList<Paleta> Temas => MediaDropDownloader.Tema.Todos;
    public Paleta Tema { get => MediaDropDownloader.Tema.De(s.Ajustes.Tema); set { if (value != null && value.Nombre != s.Ajustes.Tema) { s.Cambiar(a => a with { Tema = value.Nombre }); Avisar(); } } }
    public IReadOnlyList<Eleccion<int>> Cantidades { get; } = [.. Enumerable.Range(1, 4).Select(n => new Eleccion<int>(n.ToString(), n))];
    public IReadOnlyList<Eleccion<int?>> Limites { get; } = [new(Frase("Sin límite"), null), .. new int?[] { 10, 5, 2, 1 }.Select(n => new Eleccion<int?>($"{n} MB/s", n))];
    public IReadOnlyList<Eleccion<Aspecto>> Aspectos { get; } = [new(Frase("Oscuro"), Core.Aspecto.Oscuro), new(Frase("Claro"), Core.Aspecto.Claro), new(Frase("Como Windows"), Core.Aspecto.Windows)];

    // ---------- Idioma ----------
    public IReadOnlyList<Eleccion<string?>> IdiomasPosibles { get; } = [new(Frase("Como Windows"), null), .. Idiomas.Todos.Select(i => new Eleccion<string?>(i.Nombre, i.Codigo))];
    /// <summary>La ventana se vuelve a crear en el idioma nuevo (ver App).</summary>
    public Eleccion<string?> Idioma { get => De(IdiomasPosibles, s.Ajustes.Idioma); set { if (value != null && value.Valor != s.Ajustes.Idioma) s.Cambiar(a => a with { Idioma = value.Valor }); } }
    /// <summary>También en inglés, para que lo encuentre quien no entienda el idioma que hay puesto.</summary>
    public string TituloIdioma => Actual.Codigo == "en" ? "Language" : Tr("Idioma") + " (Language)";
    public void CambiarIdioma() { plantilla = null; Mensaje = ErrorCookies = ErrorCarpeta = ""; Version.CambiarIdioma(); Avisar(); }

    static Eleccion<T> De<T>(IReadOnlyList<Eleccion<T>> l, T v) => l.FirstOrDefault(x => Equals(x.Valor, v)) ?? l[0];
    public Eleccion<int> ALaVez { get => De(Cantidades, s.Ajustes.ALaVez); set { if (value != null) s.Cambiar(a => a with { ALaVez = value.Valor }); } }
    public Eleccion<int?> Limite { get => De(Limites, s.Ajustes.LimiteMB); set { if (value != null) s.Cambiar(a => a with { LimiteMB = value.Valor }); } }
    public Eleccion<Aspecto> Aspecto { get => De(Aspectos, s.Ajustes.Aspecto); set { if (value != null) s.Cambiar(a => a with { Aspecto = value.Valor }); } }
    public bool Subcarpeta { get => s.Ajustes.SubcarpetaPorRed; set => s.Cambiar(a => a with { SubcarpetaPorRed = value }); }
    public bool Repetidos { get => s.Ajustes.AvisarRepetidos; set => s.Cambiar(a => a with { AvisarRepetidos = value }); }
    public bool AvisarAlTerminar { get => s.Ajustes.AvisarAlTerminar; set => s.Cambiar(a => a with { AvisarAlTerminar = value }); }

    // ---------- Motores ----------
    public IReadOnlyList<FilaMotor> Motores { get; }
    string mensaje = "";
    public string Mensaje { get => mensaje; private set => Poner(ref mensaje, value); }
    public bool Libre => !ocupado;
    void Ocupar(bool si) { ocupado = si; Avisar(nameof(Libre)); }

    public string EstadoCorto => ocupado ? Tr("Comprobando motores") : Motores.Where(f => f.Nueva != null).Select(f => f.Nombre).ToArray() switch
    {
        [] => s.Ajustes.MotoresComprobados is null ? Tr("Motores sin comprobar") : Tr("Motores al día"),
        [var uno] => Tr("Versión nueva de {0}", uno),
        var varios => Cuantos(varios.Length, "{0} motor por actualizar", "{0} motores por actualizar")
    };
    public string Comprobado => s.Ajustes.MotoresComprobados?.ToLocalTime() is { } f ? Tr("Comprobado {0}, {1}", Textos.EnFrase(Textos.Dia(f, DateTime.Now)), Textos.Hora(f)) : "";

    public async Task LeerVersiones()
    {
        await Task.WhenAll(Motores.Select(async f =>
        {
            (f.Version, f.Anterior) = await Task.Run(async () => (await s.Actualizador.Instalada(f.Motor), await s.Actualizador.Guardada(f.Motor)));
            f.Leida = true;
            if (f.Nueva != null && !Actualizador.EsPosterior(f.Nueva, f.Version)) f.Nueva = null;
            f.Refrescar();
        }));
    }

    /// <summary>Una vez al día, al abrir: pregunta si hay versiones nuevas. No instala nada.</summary>
    public Task ComprobarSiToca() => s.Ajustes.MotoresComprobados > DateTime.UtcNow.AddDays(-1) ? Task.CompletedTask : Comprobar(callada: true);

    public async Task Comprobar(bool callada = false)
    {
        if (ocupado) return;
        Ocupar(true);
        Mensaje = "";
        var fallos = new List<string>();
        await LeerVersiones();
        await Task.WhenAll(Motores.Select(async f =>
        {
            try
            {
                f.Publicacion = await s.Actualizador.Ultima(f.Motor);
                f.Nueva = Actualizador.EsPosterior(f.Publicacion.Version, f.Version) ? f.Publicacion.Version : null;
            }
            catch (ErrorActualizacion e) { lock (fallos) fallos.Add(e.Message); }
            f.Refrescar();
        }));
        s.Cambiar(a => a with
        {
            MotoresComprobados = fallos.Count == 0 ? DateTime.UtcNow : a.MotoresComprobados,
            MotoresNuevos = Motores.Where(f => f.Nueva != null).ToDictionary(f => f.Nombre, f => f.Nueva!)
        });
        Ocupar(false);
        if (!callada) Mensaje = fallos.Count > 0 ? string.Join("\n", fallos) : Motores.Any(f => f.Nueva != null) ? Tr("Hay versiones nuevas.") : Tr("Todo está al día.");
    }

    readonly CancellationTokenSource cierre = new();
    Task trabajo = Task.CompletedTask;
    /// <summary>Corta la descarga de un motor; si ya se estaba cambiando el archivo, espera a que acabe.</summary>
    public async Task Cerrar() { cierre.Cancel(); await Version.Parar(); await Task.WhenAny(trabajo, Task.Delay(TimeSpan.FromSeconds(15))); }

    public Task Actualizar(FilaMotor f) => trabajo = Cambiar(f, async () =>
    {
        f.Publicacion ??= await s.Actualizador.Ultima(f.Motor);
        await s.Actualizador.Instalar(f.Motor, f.Publicacion, a => { f.Avance = a; f.Refrescar(); }, cierre.Token);
        return Tr("{0} {1} instalado. Se guarda la versión anterior por si la necesitas.", f.Nombre, f.Publicacion.Version);
    });

    public Task Restaurar(FilaMotor f) => trabajo = Cambiar(f, async () => { await s.Actualizador.Restaurar(f.Motor); return Tr("{0} ha vuelto a la versión {1}.", f.Nombre, f.Anterior); });

    async Task Cambiar(FilaMotor f, Func<Task<string>> hacer)
    {
        if (ocupado || Version.Ocupada) return;
        if (cola().HayEnMarcha) { Mensaje = Tr("Espera a que terminen las descargas, o ponlas en pausa, y vuelve a intentarlo."); return; }
        Ocupar(true);
        cola().Detenida = true;
        Mensaje = "";
        f.Avance = 0;
        f.Refrescar();
        string fin;
        try { fin = await Task.Run(hacer); }
        catch (OperationCanceledException) { return; } // Se está cerrando la aplicación.
        catch (ErrorActualizacion e) { fin = e.Message; s.Registro.Anotar("Actualizar " + f.Nombre, e.Message); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException)
        { fin = Tr("No se ha podido cambiar {0}. Se queda la versión que había.", f.Nombre); s.Registro.Anotar("Actualizar " + f.Nombre, e.Message); }
        f.Avance = null;
        f.Nueva = f.Publicacion?.Version ?? f.Nueva ?? f.Version; // Tras volver atrás, la que había vuelve a ser la nueva.
        cola().Detenida = false;
        await LeerVersiones();
        s.Cambiar(a => a with { MotoresNuevos = Motores.Where(x => x.Nueva != null).ToDictionary(x => x.Nombre, x => x.Nueva!) });
        Ocupar(false);
        Mensaje = fin;
    }
}
