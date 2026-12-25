using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public enum EstadoCancion { SinBuscar, Segura, Dudosa, NoEncontrada, SinDescargar, EnCola, Tengo }

/// <summary>De dónde se puede bajar una canción: un resultado de la búsqueda o un enlace que ha pegado el usuario.</summary>
public sealed class Opcion(CancionPedida c, Uri enlace, string titulo, string canal, double? segundos, string? clave)
{
    public Opcion(CancionPedida c, Valorada v) : this(c, v.Candidata.Enlace, v.Candidata.Titulo, v.Candidata.Canal, v.Candidata.Segundos, "Youtube:" + v.Candidata.Id)
    {
        Id = v.Candidata.Id;
        Disco = v.Candidata.Album;
        // Con dos motivos basta para decidir; el resto solo estorba.
        var porque = v.Reparos.OrderBy(r => r is Reparo.Titulo or Reparo.Canal).Take(2).Select(r => Decir(r, v.Candidata)).ToArray();
        Nota = porque.Length > 0 ? string.Join(". ", porque) : v.Candidata.Album is { Length: > 0 } a ? Tr("Del disco {0}", a) : "";
    }

    public Uri Enlace => enlace;
    /// <summary>Con la que queda apuntada en el historial.</summary>
    public string? Clave => clave;
    /// <summary>El vídeo de YouTube, para enseñar su carátula. Null si el enlace es del usuario.</summary>
    public string? Id { get; }
    public string? Disco { get; }
    public string Titulo => titulo;
    // YouTube llama «Artista - Topic» al canal que hace él solo con los discos.
    public string Quien => Textos.Unir(canal.EndsWith(" - Topic") ? canal[..^8] : canal, segundos is > 0 and { } s ? Textos.Duracion(s) : "");
    public string Nota { get; } = "";
    public string Detalle => Nota.Length > 0 ? $"{Quien}. {Nota}" : Quien;
    public override string ToString() => Textos.Unir(Titulo, Detalle);

    string Decir(Reparo r, Candidata k)
    {
        // El reparo vale en los dos sentidos: sobra el directo, o se pide un directo y no lo es.
        if (r is >= Reparo.Directo and <= Reparo.Acelerada && Parecido.Pide(c, r)) return Tr("No es la versión de tu lista");
        return r switch
        {
            Reparo.Duracion when k.Segundos is { } s => Tr(s > c.Segundos ? Frase("Dura {0} más") : Frase("Dura {0} menos"), Tiempo(Math.Abs(s - c.Segundos))),
            Reparo.Duracion => Tr("No se sabe cuánto dura"),
            Reparo.Directo => Tr("Es un directo"),
            Reparo.Remix => Tr("Es un remix"),
            Reparo.Karaoke => Tr("Es un karaoke"),
            Reparo.Instrumental => Tr("Es instrumental"),
            Reparo.Acelerada => Tr("Está acelerada o ralentizada"),
            Reparo.Version => Tr("Es otra versión"),
            Reparo.Artista => Tr("Es de otro artista"),
            Reparo.Canal => Tr("No es su canal oficial"),
            _ => Tr("El título es distinto")
        };
    }
    static string Tiempo(double s) => s < 59.5 ? Tr("{0:0} s", s) : Textos.Duracion(s);
}

/// <summary>Una canción de la lista y lo que se ha encontrado de ella.</summary>
public sealed class FilaCancion(CancionPedida c) : Observable
{
    public CancionPedida C => c;
    public void Refrescar() => Avisar();
    public string Titulo => c.Titulo;
    public string Quien => Textos.Unir(c.Artista, c.Segundos > 0 ? Textos.Duracion(c.Segundos) : "");

    EstadoCancion estado;
    public EstadoCancion Estado { get => estado; set { if (Poner(ref estado, value)) Avisar(); } }
    bool buscando;
    /// <summary>Le va a llegar el turno. Si la búsqueda se para, deja de ser verdad.</summary>
    public bool Buscando { get => buscando; set { if (Poner(ref buscando, value)) Avisar(); } }
    /// <summary>Hubo que mirarla. Sigue en «Por revisar» después de elegir, para poder cambiar de idea.</summary>
    public bool ParaRevisar { get; set; }
    public bool Pendiente => estado is EstadoCancion.Dudosa or EstadoCancion.NoEncontrada;

    public IReadOnlyList<Opcion> Opciones { get; private set; } = [];
    /// <summary>La que se va a descargar. Null mientras no se sepa.</summary>
    public Opcion? Elegida { get; set; }
    /// <summary>La señalada en el panel. No se usa hasta que se confirma.</summary>
    Opcion? marcada;
    public Opcion? Marcada { get => marcada; set { if (value != null || Opciones.Count == 0) Poner(ref marcada, value); } }
    /// <summary>Su número en el historial, si ya se tiene.</summary>
    public long? Guardada { get; set; }

    Encontrada? encontrada;
    public void Poner(Encontrada e)
    {
        encontrada = e;
        Rehacer();
        ParaRevisar = e.Estado != Coincidencia.Segura;
        Elegida = ParaRevisar ? null : Opciones[0];
        buscando = false;
        estado = e.Estado switch { Coincidencia.Segura => EstadoCancion.Segura, Coincidencia.Dudosa => EstadoCancion.Dudosa, _ => EstadoCancion.NoEncontrada };
    }

    /// <summary>Vuelve a escribir los motivos, que dependen del idioma, sin perder lo elegido.</summary>
    public void Rehacer()
    {
        if (encontrada is null) return;
        var (m, l) = (marcada?.Enlace, Elegida?.Enlace);
        Opciones = [.. encontrada.Candidatas.Select(v => new Opcion(c, v))];
        marcada = Opciones.FirstOrDefault(o => o.Enlace == m) ?? Opciones.FirstOrDefault();
        if (l != null) Elegida = Opciones.FirstOrDefault(o => o.Enlace == l) ?? Elegida;
    }

    Opcion? Ensenada => Elegida ?? (estado == EstadoCancion.Dudosa ? Opciones.FirstOrDefault() : null);
    public string Hallada => Ensenada?.Titulo ?? (estado switch { EstadoCancion.NoEncontrada => Tr("Nada parecido"), _ => "" });
    public string QuienHallada => Ensenada is { } o ? Elegida is { Id: null } ? Tr("Enlace tuyo") : o.Quien : "";
    public string Etiqueta => estado switch
    {
        EstadoCancion.Segura => Tr("Segura"),
        EstadoCancion.Dudosa => Tr("Dudosa"),
        EstadoCancion.NoEncontrada => Tr("No encontrada"),
        EstadoCancion.SinDescargar => Tr("Sin descargar"),
        EstadoCancion.EnCola => Tr("En la cola"),
        EstadoCancion.Tengo => Tr("Ya la tienes"),
        _ => buscando ? Tr("Buscando") : Tr("Sin buscar")
    };
    bool visible = true;
    public bool Visible { get => visible; set => Poner(ref visible, value); }
    /// <summary>Lo que dice el lector de pantalla.</summary>
    public string Leida => Textos.Unir(Titulo, Quien, Etiqueta, Hallada, QuienHallada);
    public override string ToString() => Leida;
}

public enum QueCanciones { PorRevisar, Seguras, LasTengo, Todas }
public sealed class FiltroCanciones(QueCanciones cual) : Observable
{
    public QueCanciones Cual => cual;
    public void Refrescar() => Avisar();
    int n;
    public int Cuantas { get => n; set { if (Poner(ref n, value)) Avisar(nameof(Texto)); } }
    public string Texto => cual switch
    {
        QueCanciones.PorRevisar => Tr("Por revisar, {0}", n),
        QueCanciones.Seguras => Tr("Seguras, {0}", n),
        QueCanciones.LasTengo => Tr("Ya las tienes, {0}", n),
        _ => Tr("Todas, {0}", n)
    };
    public override string ToString() => Texto;
}

/// <summary>La pantalla de una lista, un álbum o una canción de Spotify: de allí salen los títulos y aquí se decide de dónde baja cada uno.</summary>
public sealed class ModeloSpotify : Observable
{
    readonly Servicios servicios;
    readonly ListaSpotify l;
    readonly Action<PedidoLista> descargar;
    readonly BuscadorMusica buscador;
    readonly SynchronizationContext? pantalla = SynchronizationContext.Current;
    readonly Lock cerrojo = new();
    CancellationTokenSource? busqueda;
    IReadOnlyDictionary<string, long> guardadas = new Dictionary<string, long>();
    Coleccion? coleccion;

    public ModeloSpotify(Servicios servicios, ListaSpotify l, Action volver, Action<PedidoLista> descargar)
    {
        this.servicios = servicios;
        this.l = l;
        this.descargar = descargar;
        buscador = new(servicios.Motores);
        Volver = new(volver);
        VerOriginal = new(() => Carpetas.AbrirEnlace(l.Enlace.AbsoluteUri));
        Parar = new(Detener);
        Seguir = new(() => _ = Buscar());
        Usar = new(() => _ = Confirmar());
        Escuchar = new(() => { if (Escuchable is { } u) Reproducir(u); });
        Saltar = new(() => { if (fila is { } f) { f.Elegida = null; f.Guardada = null; f.Estado = EstadoCancion.SinDescargar; Avanzar(); } });
        Descargar = new(Pedir);
        Filas = [.. l.Canciones.Select(c => new FilaCancion(c))];
        filtro = Filtros[^1];
        formato = Formatos.FirstOrDefault(f => ((Opciones)f.Valor).Audio == servicios.Ajustes.UltimasOpciones.Audio) ?? Formatos[0];
        PonerAlDia();
        crearLista = coleccion?.ConLista ?? true;
        fila = Filas.FirstOrDefault();
    }

    public Orden Volver { get; }
    public Orden VerOriginal { get; }
    public Orden Parar { get; }
    public Orden Seguir { get; }
    public Orden Usar { get; }
    public Orden Escuchar { get; }
    public Orden Saltar { get; }
    public Orden Descargar { get; }
    /// <summary>Abre una dirección en el navegador. Las pruebas ponen otra cosa.</summary>
    public Action<Uri> Reproducir { get; set; } = u => Carpetas.AbrirEnlace(u.AbsoluteUri);

    // ---------- Cabecera ----------
    bool Suelta => l.Tipo == TipoSpotify.Cancion;
    public string Titulo => l.Titulo.ReplaceLineEndings(" ");
    public string Subtitulo => (Suelta ? Tr("Canción de {0}", l.Canciones[0].Artista)
        : Textos.Unir(l.Tipo == TipoSpotify.Album && l.Autor is { Length: > 0 } a ? Tr("Álbum de {0}", a) : Tr("Lista de {0}", LectorSpotify.Red), Textos.Piezas(Clase.Musica, Filas.Count)))
        + ". " + Tr("De Spotify solo se leen los títulos; el audio se busca en YouTube Music.");
    public string TextoOriginal => l.Tipo switch { TipoSpotify.Lista => Tr("Ver la lista en Spotify"), TipoSpotify.Album => Tr("Ver el álbum en Spotify"), _ => Tr("Ver la canción en Spotify") };
    public string AvisoTope => l.PuedeHaberMas ? Tr("Spotify solo enseña las primeras {0} canciones. Si la lista tiene más, repártelas en listas de {0} como mucho.", LectorSpotify.Tope) : "";

    /// <summary>Como en las colecciones: una carátula o cuatro. Son de YouTube Music, porque de Spotify solo se leen los títulos.</summary>
    public IReadOnlyList<ImageSource> Imagenes { get; private set; } = [];
    public ImageSource? Una => Imagenes.Count is > 0 and < 4 ? Imagenes[0] : null;
    public bool Mosaico => Imagenes.Count >= 4;
    public bool SinPortada => Imagenes.Count == 0;
    bool pidiendoPortada;

    async Task Portada(CancellationToken cancelar)
    {
        int quiero = l.Tipo == TipoSpotify.Lista ? 4 : 1;
        if (pidiendoPortada || Imagenes.Count >= quiero) return;
        // De discos distintos: cuatro veces la misma no dice nada.
        var ids = Filas.Where(f => f.Estado == EstadoCancion.Segura).Select(f => f.Elegida).OfType<Opcion>().Where(o => o.Id != null).DistinctBy(o => o.Disco ?? o.Id).Take(quiero).Select(o => o.Id!).ToArray();
        if (ids.Length == 0 || ids.Length < quiero && Buscando) return;
        pidiendoPortada = true;
        try
        {
            var hay = new List<ImageSource>();
            foreach (var id in ids)
                if (await servicios.Motores.Bajar(new($"https://i.ytimg.com/vi/{id}/mqdefault.jpg"), cancelar) is { } d && MediaDropDownloader.Imagenes.Leer(d, 240) is { } i) hay.Add(i);
            if (hay.Count > 0) Imagenes = hay;
            AvisarPortada();
        }
        catch (OperationCanceledException) { }
        finally { pidiendoPortada = false; }
    }
    void AvisarPortada() { Avisar(nameof(Imagenes)); Avisar(nameof(Una)); Avisar(nameof(Mosaico)); Avisar(nameof(SinPortada)); }

    // ---------- Búsqueda ----------
    public IReadOnlyList<FilaCancion> Filas { get; }
    public bool Buscando => busqueda != null;
    string aviso = "";
    /// <summary>Por qué se ha parado, o qué ha pasado con lo último que se ha pedido.</summary>
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }
    int Quedan => Filas.Count(f => f.Estado == EstadoCancion.SinBuscar);
    public bool SePuedeSeguir => !Buscando && Quedan > 0;
    DateTime empezo;
    int hechas, pedidas;
    public double Porcentaje => pedidas == 0 ? 0 : 100.0 * hechas / pedidas;
    public string Progreso
    {
        get
        {
            if (!Buscando) return Quedan > 0 ? Cuantos(Quedan, "Queda {0} canción sin buscar", "Quedan {0} canciones sin buscar") : "";
            string t = Tr("Buscando las canciones, {0} de {1}", hechas, pedidas);
            // Con las primeras no se puede saber el ritmo.
            return hechas < 5 ? t : Tr("{0}. Quedan unos {1}", t, Textos.Queda((DateTime.Now - empezo) / hechas * (pedidas - hechas)));
        }
    }

    void EnPantalla(Action hacer) { if (pantalla is null) lock (cerrojo) hacer(); else pantalla.Post(_ => hacer(), null); }

    /// <summary>Busca las que falten por buscar.</summary>
    public async Task Buscar()
    {
        if (Buscando) return;
        // La misma canción puede estar dos veces en una lista.
        var grupos = Filas.Where(f => f.Estado == EstadoCancion.SinBuscar).GroupBy(f => f.C.Clave.Length > 0 ? f.C.Clave : f.C.Posicion.ToString()).ToArray();
        if (grupos.Length == 0) { AlAcabar(Fallo.Ninguno); return; }
        var esta = busqueda = new();
        foreach (var g in grupos) foreach (var f in g) f.Buscando = true;
        var filas = grupos.ToDictionary(g => g.First().C, g => g.ToArray());
        (hechas, pedidas, empezo, Aviso) = (0, grupos.Length, DateTime.Now, "");
        AvisarBusqueda();
        var motivo = Fallo.Ninguno;
        try
        {
            motivo = await Task.Run(() => buscador.Buscar(filas.Keys, e => EnPantalla(() =>
            {
                if (busqueda != esta) return;
                foreach (var f in filas[e.Pedida]) { f.Poner(e); MirarGuardada(f); f.Refrescar(); }
                hechas++;
                Filtrar();
                AvisarBusqueda();
                if (fila != null && filas[e.Pedida].Contains(fila)) AvisarPanel();
                _ = Portada(esta.Token);
            }), esta.Token), esta.Token);
        }
        catch (OperationCanceledException) { }
        // Detrás de los avisos que aún estén de camino.
        EnPantalla(() => { if (busqueda == esta) { busqueda = null; AlAcabar(motivo); } });
    }

    void AlAcabar(Fallo motivo)
    {
        foreach (var f in Filas) f.Buscando = false;
        if (motivo != Fallo.Ninguno)
        {
            var m = Fallos.Explicar(motivo, "YouTube");
            Aviso = $"{m.QueHaPasado} {m.QueHacer}";
            servicios.Registro.Anotar($"Buscar canciones en YouTube Music: {motivo}", "");
        }
        Filtrar();
        // Se empieza por lo que hay que revisar, si quien mira no ha tocado nada todavía.
        if (!tocado && Quedan == 0 && Filas.Any(f => f.Pendiente)) { Filtro = Filtros[0]; tocado = false; Fila = Filas.First(f => f.Pendiente); tocado = false; }
        AvisarBusqueda();
        AvisarPanel();
        _ = Portada(CancellationToken.None);
    }

    /// <summary>Deja de buscar. Lo encontrado se queda.</summary>
    public void Detener() { if (busqueda is { } b) { busqueda = null; b.Cancel(); AlAcabar(Fallo.Ninguno); } comprobacion?.Cancel(); }

    void AvisarBusqueda()
    {
        Avisar(nameof(Buscando)); Avisar(nameof(SePuedeSeguir)); Avisar(nameof(Progreso)); Avisar(nameof(Porcentaje));
        AvisarDescarga();
    }

    /// <summary>Al entrar: qué se ha descargado desde la última vez.</summary>
    public void PonerAlDia()
    {
        coleccion = Suelta ? null : servicios.Historial.DeOrigen(Origen);
        guardadas = servicios.Historial.Guardadas("YouTube", true);
        // Las de su colección se reconocen sin buscarlas otra vez.
        var suyas = coleccion is null ? new Dictionary<string, long>() : servicios.Historial.ClavesDe(coleccion.Id);
        foreach (var f in Filas)
        {
            if (coleccion != null && servicios.EnCola.ContainsKey((coleccion.Id, f.C.Clave))) { f.Estado = EstadoCancion.EnCola; continue; }
            if (f.Estado is EstadoCancion.EnCola or EstadoCancion.Tengo) f.Estado = f.Elegida is null ? EstadoCancion.SinBuscar : EstadoCancion.Segura;
            if (f.C.Clave.Length > 0 && suyas.TryGetValue(f.C.Clave, out long id)) { f.Guardada = id; f.Estado = EstadoCancion.Tengo; }
            else MirarGuardada(f);
        }
        Filtrar();
        AvisarBusqueda();
        AvisarPanel();
    }

    void MirarGuardada(FilaCancion f)
    {
        if (f.Estado != EstadoCancion.Segura || f.Elegida is not { } o) return;
        f.Guardada = o.Clave != null && guardadas.TryGetValue(o.Clave, out long id) || guardadas.TryGetValue(Redes.Normalizar(o.Enlace), out id) ? id : null;
        if (f.Guardada != null) f.Estado = EstadoCancion.Tengo;
    }

    // ---------- Filtros ----------
    /// <summary>Ha elegido un filtro o una canción: ya no se le cambia lo que está viendo.</summary>
    bool tocado;
    public IReadOnlyList<FiltroCanciones> Filtros { get; } = [new(QueCanciones.PorRevisar), new(QueCanciones.Seguras), new(QueCanciones.LasTengo), new(QueCanciones.Todas)];
    public IReadOnlyList<FiltroCanciones> FiltrosVisibles => [.. Filtros.Where(f => f.Cual != QueCanciones.LasTengo || f.Cuantas > 0 || f == filtro)];
    public bool HayFiltros => Filas.Count > 1;
    FiltroCanciones filtro;
    public FiltroCanciones Filtro { get => filtro; set { if (value != null && Poner(ref filtro, value)) { tocado = true; Filtrar(); } } }

    int filtrosAntes;
    void Filtrar()
    {
        foreach (var f in Filas)
            f.Visible = filtro.Cual switch
            {
                QueCanciones.PorRevisar => f.ParaRevisar,
                QueCanciones.Seguras => f.Estado is EstadoCancion.Segura or EstadoCancion.EnCola,
                QueCanciones.LasTengo => f.Estado == EstadoCancion.Tengo,
                _ => true
            };
        Filtros[0].Cuantas = Filas.Count(f => f.Pendiente);
        Filtros[1].Cuantas = Filas.Count(f => f.Estado is EstadoCancion.Segura or EstadoCancion.EnCola);
        Filtros[2].Cuantas = Filas.Count(f => f.Estado == EstadoCancion.Tengo);
        Filtros[3].Cuantas = Filas.Count;
        if (FiltrosVisibles.Count is var n && n != filtrosAntes) { filtrosAntes = n; Avisar(nameof(FiltrosVisibles)); Avisar(nameof(Filtro)); }
        Avisar(nameof(Pie));
        AvisarDescarga();
    }

    public string Pie => filtro.Cual switch
    {
        _ when Filas.Any(f => f.Visible) => Filas.Any(f => f.Pendiente) ? Tr("Las dudosas no se descargan hasta que elijas una.")
            : filtro.Cual == QueCanciones.PorRevisar && Quedan == 0 ? Tr("Todo revisado. Ya puedes descargar.") : "",
        QueCanciones.PorRevisar => Buscando ? Tr("Aquí saldrán las que haya que revisar.") : Quedan == 0 ? Tr("No hay nada que revisar.") : "",
        _ => Tr("No hay nada que enseñar aquí.")
    };

    // ---------- Panel ----------
    FilaCancion? fila;
    public FilaCancion? Fila
    {
        get => fila;
        // La lista de la pantalla quita la elección al cambiar de filtro: el panel se queda con la que tenía.
        set { if (value != null && Poner(ref fila, value)) { tocado = true; comprobacion?.Cancel(); enlace = ""; ErrorEnlace = ""; AvisarPanel(); } }
    }
    void AvisarPanel() { foreach (var p in new[] { nameof(Fila), nameof(Pregunta), nameof(Enlace), nameof(SePuedeUsar), nameof(SePuedeEscuchar), nameof(SePuedeSaltar), nameof(HayOpciones), nameof(SeElige), nameof(Comprobando) }) Avisar(p); }

    public bool HayOpciones => fila is { Opciones.Count: > 0 } && SeElige;
    /// <summary>Lo que ya está hecho o en marcha no se cambia aquí.</summary>
    public bool SeElige => fila is { Estado: not (EstadoCancion.Tengo or EstadoCancion.EnCola), Buscando: false };
    public string Pregunta => fila is null ? "" : $"{fila.Quien}. " + (fila.Estado switch
    {
        EstadoCancion.Dudosa => Tr("¿Cuál es?"),
        EstadoCancion.NoEncontrada => Tr("No se ha encontrado en YouTube Music."),
        EstadoCancion.Segura when fila.Elegida is { Id: null } => Tr("Se descargará de tu enlace."),
        EstadoCancion.Segura => Tr("Es la que se va a descargar. Puedes elegir otra."),
        EstadoCancion.SinDescargar => Tr("No se va a descargar."),
        EstadoCancion.EnCola => Tr("Está en la cola de descargas."),
        EstadoCancion.Tengo => Tr("Ya la tienes descargada."),
        _ => fila.Buscando ? Tr("Todavía no se ha buscado.") : Tr("No se ha buscado. Puedes seguir buscando o pegar su enlace.")
    });

    string enlace = "", errorEnlace = "";
    public string Enlace { get => enlace; set { if (Poner(ref enlace, value)) { ErrorEnlace = ""; Avisar(nameof(SePuedeUsar)); Avisar(nameof(SePuedeEscuchar)); } } }
    public string ErrorEnlace { get => errorEnlace; private set => Poner(ref errorEnlace, value); }
    CancellationTokenSource? comprobacion;
    public bool Comprobando => comprobacion != null;
    Uri? Escuchable => enlace.Trim().Length > 0 ? Redes.LeerEnlace(enlace.Trim()) : fila?.Marcada?.Enlace;
    public bool SePuedeEscuchar => Escuchable != null;
    public bool SePuedeUsar => SeElige && !Comprobando && (enlace.Trim().Length > 0 || fila?.Marcada != null);
    public bool SePuedeSaltar => SeElige && fila!.Estado != EstadoCancion.SinDescargar;

    async Task Confirmar()
    {
        if (!SePuedeUsar || fila is not { } f) return;
        var o = f.Marcada;
        if (enlace.Trim().Length > 0 && (o = await Comprobar(f)) is null) return;
        f.Elegida = o;
        f.Estado = EstadoCancion.Segura;
        MirarGuardada(f);
        if (fila == f) Avanzar(); else { Filtrar(); AvisarPanel(); }
    }

    /// <summary>Un enlace del usuario se busca antes de aceptarlo: así se sabe que existe, que es una sola cosa y que suena.</summary>
    async Task<Opcion?> Comprobar(FilaCancion f)
    {
        ErrorEnlace = "";
        if (Redes.LeerEnlace(enlace.Trim()) is not { } u) { ErrorEnlace = Tr("Eso no parece un enlace. Cópialo entero desde el navegador o la aplicación."); return null; }
        if (LectorSpotify.EsSuyo(u)) { ErrorEnlace = Tr("De Spotify no se puede descargar. Pega un enlace de YouTube Music o de otra web."); return null; }
        var esta = comprobacion = new();
        AvisarPanel();
        try
        {
            var b = await servicios.Motores.Buscar(u, esta.Token);
            if (esta.IsCancellationRequested) return null;
            var a = b.Mejor;
            if (a.Fallo != Fallo.Ninguno) ErrorEnlace = Fallos.Explicar(a.Fallo, b.Red.Nombre).QueHaPasado;
            else if (a.EsLista || a.Elementos > 1) ErrorEnlace = Tr("Ese enlace lleva a varias publicaciones. Copia el de la canción.");
            else if (!a.TieneAudio || a.Directo) ErrorEnlace = Tr("Ahí no hay una canción que se pueda descargar.");
            else { enlace = ""; return new(f.C, u, a.Titulo ?? Tr("Sin título"), a.Autor ?? "", a.Segundos, b.Clave); }
            return null;
        }
        catch (OperationCanceledException) { return null; }
        finally { if (comprobacion == esta) comprobacion = null; AvisarPanel(); }
    }

    /// <summary>A la siguiente que haya que revisar, o se queda donde está.</summary>
    void Avanzar()
    {
        int i = fila is null ? 0 : Array.IndexOf([.. Filas], fila);
        var otra = Filas.Skip(i + 1).Concat(Filas.Take(i)).FirstOrDefault(f => f.Pendiente);
        Filtrar();
        if (otra != null) Fila = otra;
        AvisarPanel();
    }

    // ---------- Descarga ----------
    public IReadOnlyList<OpcionFormato> Formatos { get; } = [
        new("MP3, 320 kbps", new Opciones { Tipo = TipoDescarga.Audio, Kbps = 320 }),
        new("M4A", new Opciones { Tipo = TipoDescarga.Audio, Audio = FormatoAudio.M4a }),
        new(Frase("OPUS, original"), new Opciones { Tipo = TipoDescarga.Audio, Audio = FormatoAudio.Opus })];
    OpcionFormato formato;
    public OpcionFormato Formato { get => formato; set { if (value != null) Poner(ref formato, value); } }
    bool crearLista;
    public bool CrearLista { get => crearLista; set => Poner(ref crearLista, value); }
    public bool VerCrearLista => !Suelta;

    IEnumerable<FilaCancion> Listas => Filas.Where(f => f.Estado == EstadoCancion.Segura && f.Elegida != null).DistinctBy(f => f.Elegida!.Clave ?? f.Elegida.Enlace.AbsoluteUri);
    /// <summary>Ya descargadas por otro lado: solo falta meterlas en la colección de esta lista.</summary>
    IReadOnlyList<FilaCancion> PorJuntar
    {
        get
        {
            if (Suelta) return [];
            var dentro = coleccion is null ? new HashSet<long>() : [.. servicios.Historial.DeColeccion(coleccion.Id).Select(e => e.Id)];
            return [.. Filas.Where(f => f.Estado == EstadoCancion.Tengo && !dentro.Contains(f.Guardada!.Value))];
        }
    }

    int listas, porJuntar;
    void AvisarDescarga()
    {
        (listas, porJuntar) = (Listas.Count(), Buscando ? 0 : PorJuntar.Count);
        foreach (var p in new[] { nameof(TextoDescargar), nameof(SePuedeDescargar), nameof(Nota) }) Avisar(p);
    }
    /// <summary>Mientras se busca, no: la cola y la búsqueda se quitarían el turno la una a la otra. Se puede parar.</summary>
    public bool SePuedeDescargar => !Buscando && listas + porJuntar > 0;
    public string TextoDescargar => listas == 0 && porJuntar > 0 ? Tr("Juntar en su colección") : Cuantos(listas, "Descargar {0} canción", "Descargar {0} canciones");
    public string Nota => Suelta ? Tr("Se guarda en {0}", servicios.Leer(servicios.DestinoDe(LectorSpotify.Red)))
        : Tr("Se guardan en la colección «{0}», numeradas y en su carpeta.", coleccion?.Nombre ?? Titulo);

    OrigenColeccion Origen => new(l.Tipo == TipoSpotify.Album ? TipoColeccion.Album : TipoColeccion.Lista, Titulo, l.Enlace, LectorSpotify.Red) { Autor = l.Autor ?? "", Total = Filas.Count };

    void Pedir()
    {
        if (!SePuedeDescargar) return;
        bool album = l.Tipo == TipoSpotify.Album;
        var pedidos = Listas.Select(f =>
        {
            var (c, o) = (f.C, f.Elegida!);
            var suya = Redes.Identificar(o.Enlace);
            return new Pedido(new(o.Enlace, suya, new(Argumentos.YtDlp, Fallo.Ninguno, "") { SinAbrir = true, Titulo = c.Titulo, Autor = c.Artista, Clave = o.Clave, Segundos = c.Segundos, TieneAudio = true }, []),
                (Opciones)formato.Valor with { Cancion = new(c.Titulo, c.Artista) { Album = album ? l.Titulo : null, AutorAlbum = album ? l.Autor : null, Pista = album ? c.Posicion : null } }, null,
                [new(c.Posicion, ClaseElemento.Audio) { Enlace = o.Enlace, Titulo = c.Titulo, Autor = c.Artista, Clave = c.Clave.Length > 0 ? c.Clave : null, Segundos = c.Segundos }]);
        }).ToArray();
        var sitios = new Dictionary<string, int>();
        foreach (var f in Filas) if (f.C.Clave.Length > 0) sitios.TryAdd(f.C.Clave, f.C.Posicion);
        var estan = Suelta ? [] : Filas.Where(f => f.Estado == EstadoCancion.Tengo).Select(f => (f.Guardada!.Value, f.C.Posicion, f.C.Clave)).DistinctBy(x => x.Value).ToArray();
        descargar(new(Origen, pedidos, sitios, estan) { EnColeccion = !Suelta, ConLista = Suelta ? null : crearLista });
        PonerAlDia();
        if (pedidos.Length == 0) Aviso = Tr("Ya están en la colección «{0}».", coleccion?.Nombre ?? Titulo);
    }

    /// <summary>Los motivos se escriben al encontrarlos: hay que rehacerlos en el idioma nuevo.</summary>
    public void CambiarIdioma() { Aviso = ""; ErrorEnlace = ""; foreach (var f in Filas) { f.Rehacer(); f.Refrescar(); } foreach (var f in Filtros) f.Refrescar(); Avisar(); }
}
