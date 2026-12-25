using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Una descarga del historial. En la vista por días también puede ser un montón: lo que se bajó junto de una lista.</summary>
public sealed class TarjetaHistorial(Entrada e, string miniatura, Func<string, string>? leer = null, Coleccion? monton = null, int cuantas = 1) : Observable
{
    public Entrada E => e;
    /// <summary>La colección que abre, si es un montón.</summary>
    public Coleccion? Monton => monton;
    public bool EsMonton => monton != null;
    /// <summary>En la tabla el autor va debajo: si la red lo pone también en el título, ahí sobra.</summary>
    public string Titulo => monton?.Nombre ?? (EnTabla && e.Autor.Length > 0 && e.Titulo.Length > e.Autor.Length + 3 && e.Titulo.StartsWith(e.Autor + " - ", StringComparison.OrdinalIgnoreCase) ? e.Titulo[(e.Autor.Length + 3)..] : e.Titulo);
    public string Dia => Textos.Dia(e.Fecha, DateTime.Now);
    /// <summary>Dentro de una colección manda su orden y no se separa por días.</summary>
    public string Grupo => SinDias ? "" : Dia;
    public bool SinDias { get; init; }
    public string Dato => monton != null ? Textos.Unir(e.Red, Textos.Piezas(e.Clase, cuantas)) : Textos.Unir(e.Red, e.Formato, Textos.Tamano(e.Bytes));
    public string Autor => e.Autor.Length > 0 ? Tr("{0} en {1}", e.Autor, e.Red) : e.Red;
    public string Datos => string.Join("\n", new[] { e.Album.Length > 0 ? Tr("Álbum: {0}", e.Album) : "", e.Detalle, Textos.Unir(e.Formato, Textos.Tamano(e.Bytes)),
        Tr("Descargado: {0}, a las {1}", Textos.EnFrase(Dia), Textos.Hora(e.Fecha)),
        e.Archivos.Count > 0 ? (leer ?? (r => Textos.Ruta(r)))(Path.GetDirectoryName(e.Archivos[0])!) : "" }.Where(t => t.Length > 0));

    // Para la tabla de una colección de música.
    public string Numero => e.Posicion > 0 ? e.Posicion.ToString() : "";
    public string Interprete => Falta ? Tr("El archivo ya no está") : e.Autor;
    public string Album => e.Album;
    /// <summary>Sitio para el borde de los montones, en la vista en la que puede haberlos.</summary>
    public double Encima { get; init; }
    public string Dura => e.Segundos > 0 ? Textos.Duracion(e.Segundos) : "";
    public bool EnTabla { get; init; }
    public override string ToString() => EnTabla ? Textos.Unir(Numero, Titulo, Interprete, Album, Dura) : $"{Titulo}. {Dato}" + (Falta ? ". " + Tr("El archivo ya no está") : "");

    ImageSource? imagen;
    /// <summary>Al ponerla a null se vuelve a leer del disco la próxima vez.</summary>
    public ImageSource? Imagen { get => imagen; set => Poner(ref imagen, value); }
    bool falta;
    public bool Falta { get => falta; private set { if (Poner(ref falta, value)) Avisar(); } }
    public string? Primero => e.Archivos.FirstOrDefault(File.Exists);

    /// <summary>Mira el disco sin parar la pantalla: el destino puede ser una unidad lenta o desconectada.</summary>
    public async Task Cargar()
    {
        var (i, f) = await Task.Run(() => (imagen ?? Imagenes.LeerArchivo(miniatura, 480), Primero is null));
        Imagen = i;
        Falta = f && !EsMonton;
    }
}

/// <summary>Una colección en la cuadrícula.</summary>
/// <param name="faltan">Sin contar lo que está ahora en la cola.</param>
public sealed class TarjetaColeccion(Coleccion c, int faltan) : Observable
{
    public Coleccion C => c;
    public string Titulo => c.Nombre;
    public string Dato => Textos.Unir(Textos.Origen(c), Textos.Contar(c, faltan));
    public string Falta => Textos.Faltan(c, faltan);
    public override string ToString() => Textos.Unir(Titulo, Dato, Falta);

    public IReadOnlyList<ImageSource> Imagenes { get; private set; } = [];
    public ImageSource? Una => Imagenes.Count == 1 ? Imagenes[0] : null;
    public bool Mosaico => Imagenes.Count > 1;
    public bool SinPortada => Imagenes.Count == 0;

    public void Heredar(TarjetaColeccion? antes) { if (antes != null) Imagenes = antes.Imagenes; }
    public async Task Cargar(Historial h)
    {
        var hay = await Task.Run(() => h.Portada(c) is var p ? p.Select(f => MediaDropDownloader.Imagenes.LeerArchivo(f, p.Count > 1 ? 240 : 480)).OfType<ImageSource>().ToArray() : []);
        Imagenes = hay.Length is > 1 and < 4 ? hay[..1] : hay;
        Avisar();
    }
}

public sealed class ModeloHistorial : Observable
{
    const int Pagina = 60;
    static string Todas => Tr("Todas las redes");
    readonly Servicios servicios;
    int vuelta;

    public ModeloHistorial(Servicios s, Action<string> buscarEnlace)
    {
        servicios = s;
        vista = Vistas.First(v => v.Valor == s.Ajustes.Vista);
        filtro = Filtros[0];
        Etiquetas = new(s, OlvidarImagenes);
        Mas = new(() => Traer(Entradas.Count));
        Abrir = new(() => { if (Elegida is { EsMonton: true } m) AbrirColeccion(m.Monton!.Id); else if (Elegida is { } t) { if (t.Primero is { } f) Carpetas.Abrir(f); else buscarEnlace(t.E.Enlace); } });
        Ensenar = new(() => { if (Elegida is { } t) Carpetas.Ensenar(t.Primero ?? t.E.Archivos.FirstOrDefault() ?? ""); });
        OtroFormato = new(() => { if (Elegida is { } t) buscarEnlace(t.E.Enlace); });
        CopiarEnlace = new(() => { if (Elegida is { } t) Carpetas.Copiar(t.E.Enlace); });
        AbrirOriginal = new(() => { if (Elegida is { } t) Carpetas.AbrirEnlace(t.E.Enlace); });
        CopiarArchivo = new(() => { if (Elegidas.SelectMany(t => t.E.Archivos).Where(File.Exists).ToArray() is { Length: > 0 } f) Carpetas.CopiarArchivos(f); });
        Quitar = new(() => Retirar(Elegidas));
        Borrar = new(BorrarElegidas);
        QuitarEleccion = new(() => { if (SoloEtiquetas) { SoloEtiquetas = false; return; } varias = []; Elegida = null; Marcar([]); });
        NuevaColeccion = new(() => { if (PedirNombre(Tr("Nueva colección"), "") is { } n) { servicios.Historial.CrearColeccion(n); Refrescar(); } });
        VerColeccion = new(c => { if (c is TarjetaColeccion t) AbrirColeccion(t.C.Id); });
        VerSueltas = new(c => { enSueltas = true; buscandoSueltas = Texto.Trim().Length > 0; Entrar(null, (c as TarjetaHistorial)?.E.Id); });
        Volver = new(Salir);
        Escuchar = new(() => { if (abierta != null) EscucharTodo(abierta); });
        BuscarLoNuevo = new(() => { if (abierta is { Enlace.Length: > 0 }) BuscarNuevas(abierta.Enlace); });
        VerCarpeta = new(() => { if (abierta != null) AbrirCarpeta(abierta); });
        Reintentar = new(() => { if (abierta is { } c) { PedirLoQueFalta(c); Refrescar(); } });
        VerFaltas = new(() => { todasLasFaltas = !todasLasFaltas; Avisar(nameof(TextoVerFaltas)); Avisar(nameof(CualesFaltan)); });
        OlvidarFaltas = new(() =>
        {
            if (abierta is not { } c || !Confirmar(Tr("¿Olvidar lo que falta?"), Tr("La colección dejará de avisar. Si más adelante lo quieres, búscalo otra vez en su lista."), Tr("Olvidar"))) return;
            foreach (var f in faltas) servicios.Historial.QuitarFalta(c.Id, f.Clave);
            Refrescar();
        });
    }

    public ModeloEtiquetas Etiquetas { get; }
    /// <summary>En una colección de música, el panel de las etiquetas está siempre; en lo demás sale el detalle de lo elegido.</summary>
    public bool EnEtiquetas => EnTabla && Entradas.Count > 0 && !VariasElegidas;
    public bool EnDetalle => !EnTabla && !VariasElegidas;
    public bool HayPanel => HayElegida || VariasElegidas || EnEtiquetas;
    bool soloEtiquetas;
    /// <summary>En una ventana mínima no caben la tabla y el panel: se ve uno de los dos.</summary>
    public bool SoloEtiquetas { get => soloEtiquetas; set => Poner(ref soloEtiquetas, value); }

    void OlvidarImagenes(bool conCaratula)
    {
        if (conCaratula)
        {
            foreach (var t in Entradas.Concat(Sueltas)) t.Imagen = null;
            (PortadaAbierta, Tarjetas) = (null, []);
        }
        Refrescar();
    }

    public Orden Mas { get; }
    public Orden Abrir { get; }
    public Orden Ensenar { get; }
    public Orden OtroFormato { get; }
    public Orden CopiarEnlace { get; }
    public Orden CopiarArchivo { get; }
    public Orden AbrirOriginal { get; }
    /// <summary>Solo quita la anotación.</summary>
    public Orden Quitar { get; }
    /// <summary>Manda los archivos a la Papelera y quita la anotación.</summary>
    public Orden Borrar { get; }
    /// <summary>Cierra el detalle.</summary>
    public Orden QuitarEleccion { get; }
    public Orden NuevaColeccion { get; }
    public Orden VerColeccion { get; }
    /// <summary>Todo lo que no está en ninguna colección o, si se está buscando, todo lo encontrado.</summary>
    public Orden VerSueltas { get; }
    public Orden Volver { get; }
    public Orden Escuchar { get; }
    public Orden BuscarLoNuevo { get; }
    public Orden VerCarpeta { get; }
    public Orden Reintentar { get; }
    public Orden OlvidarFaltas { get; }
    public Orden VerFaltas { get; }

    // Las pone la ventana. Sin ella no se borra ni se crea nada.
    public Func<string, string, string, bool> Confirmar { get; set; } = (_, _, _) => false;
    public Func<string, string, string?> PedirNombre { get; set; } = (_, _) => null;
    public Action<IReadOnlyList<string>> ALaPapelera { get; set; } = _ => { };
    // Y estas, el modelo principal: son cosas de la pantalla Descargar.
    public Action<string> BuscarNuevas { get; set; } = _ => { };
    public Action<Coleccion> PedirLoQueFalta { get; set; } = _ => { };
    /// <summary>Abre una lista de reproducción o un archivo con el programa de Windows.</summary>
    public Action<string> Reproducir { get; set; } = Carpetas.AbrirLista;
    public Func<string, bool> HayPrograma { get; set; } = Carpetas.HayPrograma;

    string aviso = "";
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }

    // ---------- Cómo se ve ----------
    public IReadOnlyList<Eleccion<VistaHistorial>> Vistas { get; } = [new(Frase("Colecciones"), VistaHistorial.Colecciones), new(Frase("Por día"), VistaHistorial.PorDia)];
    Eleccion<VistaHistorial> vista;
    public Eleccion<VistaHistorial> Vista
    {
        get => vista;
        set
        {
            if (value == null || !Poner(ref vista, value)) return;
            servicios.Cambiar(a => a with { Vista = value.Valor });
            Elegida = null;
            Leer();
        }
    }
    public IReadOnlyList<Eleccion<Clase?>> Filtros { get; } = [new(Frase("Todas"), null), new(Frase("Música"), Clase.Musica), new(Frase("Vídeos"), Clase.Video), new(Frase("Fotos"), Clase.Foto)];
    Eleccion<Clase?> filtro;
    public Eleccion<Clase?> Filtro { get => filtro; set { if (value != null && Poner(ref filtro, value)) Leer(); } }

    /// <summary>La colección que se está viendo por dentro, o null.</summary>
    Coleccion? abierta;
    bool enSueltas, buscandoSueltas;
    string textoAntes = "";
    public Coleccion? Abierta => abierta;
    public bool EnAbierta => abierta != null || enSueltas;
    public bool EnColeccion => abierta != null;
    public bool Fuera => !EnAbierta;
    public bool VerColecciones => Fuera && vista.Valor == VistaHistorial.Colecciones;
    public bool VerLista => !VerColecciones;
    /// <summary>Una colección de música se ve como tabla; lo demás, como galería.</summary>
    public bool EnTabla => abierta is { EsMusica: true };
    public long UltimaAbierta { get; private set; }

    public void AbrirColeccion(long id)
    {
        if (servicios.Historial.Coleccion(id) is not { } c) { Refrescar(); return; }
        enSueltas = false;
        Entrar(c);
    }

    void Entrar(Coleccion? c, long? elegir = null)
    {
        abierta = c;
        UltimaAbierta = c?.Id ?? 0;
        todasLasFaltas = false;
        textoAntes = texto;
        // Lo que se buscaba era la colección: dentro se enseña entera.
        if (!buscandoSueltas) Poner(ref texto, "", nameof(Texto));
        Elegida = null;
        Aviso = "";
        Leer();
        if (elegir is { } id) Elegida = Entradas.FirstOrDefault(t => t.E.Id == id);
        // En la tabla se empieza por la primera, para que el panel no salga vacío.
        else if (EnTabla && Entradas.Count > 0) Elegida = Entradas[0];
        else Etiquetas.Ver(null, null);
    }

    void Salir()
    {
        abierta = null;
        SoloEtiquetas = false;
        enSueltas = buscandoSueltas = false;
        Poner(ref texto, textoAntes, nameof(Texto));
        Elegida = null;
        Aviso = "";
        Leer();
    }

    // ---------- La colección abierta ----------
    IReadOnlyList<Falta> faltas = [];
    int enCola;
    public string NombreAbierta => abierta?.Nombre ?? (buscandoSueltas ? Tr("Descargas encontradas") : Tr("Sin colección"));
    public string DatosAbierta => abierta is not { } c ? "" : Textos.Origen(c) + ". " + Textos.Unir(Textos.Contar(c, faltas.Count), c.Segundos >= 60 ? Textos.Queda(TimeSpan.FromSeconds(c.Segundos)) : "", c.Bytes > 0 ? Textos.Tamano(c.Bytes) : "")
        + (c.Total > c.Cuantas + faltas.Count + enCola ? ". " + Tr("La lista original tiene {0}", c.Total) : "")
        + (enCola > 0 ? ". " + Tr("{0} más en la cola", enCola) : "");
    public string TextoFaltan => abierta is { } c ? Textos.Faltan(c, faltas.Count) : "";
    int FaltasALaVista => apretado ? 0 : 2;
    bool todasLasFaltas;
    public string TextoVerFaltas => faltas.Count <= FaltasALaVista ? "" : todasLasFaltas ? Tr("Ver menos") : Cuantos(faltas.Count, "Ver {0}", "Ver las {0}");
    /// <summary>Las primeras o todas, con el motivo.</summary>
    public string CualesFaltan => abierta is not { } c ? "" : string.Join("\n", faltas.Take(todasLasFaltas ? int.MaxValue : FaltasALaVista).Select(f => $"{(f.Titulo.Length > 0 ? f.Titulo : Tr("Sin título"))}: {Motivo(f, c)}"));
    static string Motivo(Falta f, Coleccion c) => Enum.TryParse<Fallo>(f.Motivo, out var m) && m != Fallo.Ninguno ? Fallos.Explicar(m, c.Red).QueHaPasado : Tr("Se quedó sin descargar.");
    public bool SeOye => abierta is { } c && c.Musica + c.Videos > 0;
    public string TextoEscuchar => EnTabla ? Tr("Escuchar en orden") : Tr("Ver en orden");
    int sitio = 2;
    /// <summary>Cuántos botones caben junto a «Escuchar en orden». Los demás van en «Más opciones».</summary>
    public int Sitio { get => sitio; set { if (Poner(ref sitio, value)) { Avisar(nameof(ConBuscarNuevo)); Avisar(nameof(ConVerCarpeta)); } } }
    public bool ConBuscarNuevo => abierta is { Enlace.Length: > 0 } && sitio > 0;
    public bool ConVerCarpeta => EnColeccion && (sitio > 1 || sitio == 1 && !ConBuscarNuevo);
    bool apretado;
    /// <summary>En una ventana baja, los motivos de lo que falta solo salen al pedirlos.</summary>
    public bool Apretado { get => apretado; set { if (Poner(ref apretado, value)) { Avisar(nameof(TextoVerFaltas)); Avisar(nameof(CualesFaltan)); } } }
    public string TextoBuscarNuevo => EnTabla ? Tr("Buscar canciones nuevas") : Tr("Buscar lo nuevo");
    public TarjetaColeccion? PortadaAbierta { get; private set; }

    /// <summary>Abre en el reproductor de Windows todo lo que se conserva, en el orden de la colección.</summary>
    public void EscucharTodo(Coleccion c)
    {
        Aviso = "";
        var hay = servicios.Historial.DeColeccion(c.Id).Where(e => e.Archivos.Any(f => ListaM3u.SeOye(f) && File.Exists(f))).ToArray();
        if (hay.Length == 0) { Aviso = Tr("Los archivos de esta colección ya no están en su sitio."); return; }
        try
        {
            if (HayPrograma(".m3u8")) Reproducir(servicios.ListaTemporal(c, hay, wpl: false));
            else if (HayPrograma(".wpl")) Reproducir(servicios.ListaTemporal(c, hay, wpl: true));
            else { Carpetas.Abrir(hay[0].Archivos.First(ListaM3u.SeOye)); Aviso = Tr("Windows no tiene ningún programa para listas de reproducción. Se ha abierto lo primero."); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Aviso = Tr("No se ha podido abrir el reproductor."); servicios.Registro.Anotar("Escuchar una colección", e.Message); }
    }

    public void AbrirCarpeta(Coleccion c)
    {
        if (c.Carpeta is { } suya && Directory.Exists(suya)) { Carpetas.AbrirCarpeta(suya); return; }
        if (servicios.Historial.DeColeccion(c.Id).SelectMany(e => e.Archivos).FirstOrDefault(File.Exists) is { } f) Carpetas.Ensenar(f);
        else Aviso = Tr("Los archivos de esta colección ya no están en su sitio.");
    }

    public void CambiarNombre(Coleccion c)
    {
        if (PedirNombre(Tr("Cambiar el nombre"), c.Nombre) is not { } n) return;
        bool bien = servicios.Historial.RenombrarColeccion(c.Id, n);
        Refrescar();
        Aviso = bien ? "" : Tr("Ya hay otra colección con ese nombre.");
    }

    public void Deshacer(Coleccion c)
    {
        if (!Confirmar(Tr("¿Deshacer la colección «{0}»?", c.Nombre), Tr("Sus descargas siguen en el historial y los archivos no se borran."), Tr("Deshacer"))) return;
        servicios.Historial.BorrarColeccion(c.Id);
        if (abierta?.Id == c.Id) Salir();
        Refrescar();
    }

    /// <summary>Crea la lista de reproducción junto a los archivos y la mantiene al día, o deja de hacerlo sin borrarla.</summary>
    public void AlternarLista(Coleccion c)
    {
        string donde = "";
        try { if (!c.ConLista) donde = servicios.EscribirLista(c); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Aviso = Tr("En esa carpeta no se puede escribir."); return; }
        servicios.Historial.PonerConLista(c.Id, !c.ConLista);
        Refrescar();
        Aviso = donde.Length > 0 ? Tr("Lista de reproducción creada en {0}. Se pondrá al día sola.", servicios.Leer(donde)) : Tr("La lista de reproducción se queda como está y ya no se pondrá al día.");
    }

    // ---------- Una o varias a la vez ----------
    IReadOnlyList<TarjetaHistorial> varias = [];
    /// <summary>Sobre lo que actúan el menú y los botones. Un montón solo se abre.</summary>
    public IReadOnlyList<TarjetaHistorial> Elegidas => varias.Count > 1 ? varias : Elegida is { EsMonton: false } t ? [t] : [];
    /// <summary>La lista avisa de todo lo que hay marcado.</summary>
    public void Marcar(IEnumerable<TarjetaHistorial> cuales) { varias = [.. cuales.Where(t => !t.EsMonton)]; foreach (var p in new[] { nameof(VariasElegidas), nameof(TextoVarias), nameof(EnEtiquetas), nameof(EnDetalle), nameof(HayPanel) }) Avisar(p); }
    public bool VariasElegidas => varias.Count > 1;
    public string TextoVarias => VariasElegidas ? Cuantos(varias.Count, "{0} descarga elegida", "{0} descargas elegidas") : "";

    void Retirar(IReadOnlyList<TarjetaHistorial> cuales)
    {
        if (cuales.Count == 0) return;
        int i = Entradas.IndexOf(cuales[0]);
        var de = cuales.SelectMany(t => servicios.Historial.ColeccionesDe(t.E.Id)).ToHashSet();
        foreach (var t in cuales.ToArray()) { servicios.Historial.Quitar(t.E.Id); Entradas.Remove(t); }
        foreach (long c in de) servicios.PonerListaAlDia(c);
        varias = [];
        Elegida = Entradas.Count == 0 ? null : Entradas[Math.Clamp(i, 0, Entradas.Count - 1)];
        LeerColecciones();
        Resumir();
    }

    void BorrarElegidas()
    {
        Aviso = "";
        var cuales = Elegidas;
        if (cuales.Count == 0) return;
        var archivos = cuales.SelectMany(t => t.E.Archivos).Where(File.Exists).ToArray();
        string titulo = cuales.Count == 1 ? Tr("¿Borrar «{0}»?", cuales[0].Titulo) : Cuantos(cuales.Count, "¿Borrar {0} descarga?", "¿Borrar {0} descargas?");
        string texto = archivos.Length == 0 ? Tr("Los archivos ya no están en su sitio. Solo se quita del historial.")
            : Cuantos(archivos.Length, "Se manda a la Papelera un archivo ({1}) y se quita del historial.", "Se mandan a la Papelera {0} archivos ({1}) y se quitan del historial.", Textos.Tamano(archivos.Sum(f => (double)new FileInfo(f).Length)));
        if (!Confirmar(titulo, texto, Tr("Borrar"))) return;
        ALaPapelera(archivos);
        // Lo que Windows no haya podido borrar sigue apuntado, para no perderle la pista.
        var fuera = cuales.Where(t => !t.E.Archivos.Any(File.Exists)).ToArray();
        Retirar(fuera);
        if (fuera.Length < cuales.Count) Aviso = Tr("No se ha borrado todo. Puede que algún archivo esté abierto en otro programa: ciérralo y vuelve a intentarlo.");
    }

    // ---------- Colecciones ----------
    /// <summary>Todas, para el menú de añadir.</summary>
    public IReadOnlyList<Coleccion> Colecciones { get; private set; } = [];
    /// <summary>Las que se ven con el filtro y la búsqueda.</summary>
    public IReadOnlyList<TarjetaColeccion> Tarjetas { get; private set; } = [];
    public bool HayColecciones => Colecciones.Count > 0;
    /// <summary>Lo suelto que se enseña debajo de las colecciones, o lo que se ha encontrado.</summary>
    public IReadOnlyList<TarjetaHistorial> Sueltas { get; private set; } = [];
    public bool HaySueltas => Sueltas.Count > 0;
    int cuantasSueltas;
    public string TituloSueltas => texto.Trim().Length > 0 ? Tr("Descargas encontradas") : Tr("Sin colección");
    public string TextoVerSueltas => cuantasSueltas > Sueltas.Count ? Cuantos(cuantasSueltas, "Ver {0}", "Ver las {0}") : "";
    /// <summary>A quien viene de la 1.2 no le sale ninguna: se le cuenta qué son.</summary>
    public bool ExplicarColecciones => !HayColecciones && HaySueltas && texto.Trim().Length == 0;

    int Faltan(Coleccion c) => c.Faltan == 0 ? 0 : Math.Max(0, c.Faltan - servicios.EnCola.Keys.Count(k => k.Coleccion == c.Id));

    void LeerColecciones()
    {
        var h = servicios.Historial;
        Colecciones = h.Colecciones();
        if (abierta != null)
        {
            abierta = Colecciones.FirstOrDefault(c => c.Id == abierta.Id) is { } c ? c : null;
            if (abierta is null) { Salir(); return; }
            var todas = h.Faltas(abierta.Id);
            faltas = [.. todas.Where(f => !servicios.EnCola.ContainsKey((abierta.Id, f.Clave)))];
            enCola = todas.Count - faltas.Count;
            var p = new TarjetaColeccion(abierta, faltas.Count);
            Portada(p, PortadaAbierta?.C.Id == abierta.Id ? PortadaAbierta : Tarjetas.FirstOrDefault(t => t.C.Id == abierta.Id));
            PortadaAbierta = p;
        }
        if (VerColecciones)
        {
            var antes = Tarjetas.ToDictionary(t => t.C.Id);
            string? de = red.Length == 0 ? null : red;
            Tarjetas = [.. (texto.Trim().Length == 0 && de is null && filtro.Valor is null ? Colecciones : h.Colecciones(texto, de, filtro.Valor)).Select(c => new TarjetaColeccion(c, Faltan(c)))];
            foreach (var t in Tarjetas) Portada(t, antes.GetValueOrDefault(t.C.Id));
            bool sueltas = texto.Trim().Length == 0;
            cuantasSueltas = h.Contar(texto, de, filtro.Valor, sueltas);
            var viejas = Sueltas.ToDictionary(t => t.E.Id);
            Sueltas = [.. h.Buscar(texto, de, Tarjetas.Count > 0 && sueltas ? 3 : 12, 0, filtro.Valor, sueltas).Select(e => Tarjeta(e, viejas.GetValueOrDefault(e.Id)))];
        }
        Avisar();
    }

    /// <summary>Si no ha cambiado lo que hay dentro, vale la que ya se había leído.</summary>
    void Portada(TarjetaColeccion t, TarjetaColeccion? antes)
    {
        t.Heredar(antes);
        if (antes is null || antes.SinPortada || antes.C.Cuantas != t.C.Cuantas) _ = t.Cargar(servicios.Historial);
    }

    TarjetaHistorial Tarjeta(Entrada e, TarjetaHistorial? antes, Coleccion? monton = null, int cuantas = 1)
    {
        var h = servicios.Historial;
        var t = new TarjetaHistorial(e, monton != null && File.Exists(h.Caratula(monton.Id)) ? h.Caratula(monton.Id) : h.Miniatura(e.Id), servicios.Leer, monton, cuantas) { EnTabla = EnTabla, SinDias = EnColeccion, Encima = EnAbierta ? 0 : 11, Imagen = antes?.Imagen };
        _ = t.Cargar();
        return t;
    }

    /// <summary>«En las colecciones Recetas y Viajes», de la descarga elegida.</summary>
    public string DondeEsta => Elegida is not { } t || servicios.Historial.ColeccionesDe(t.E.Id) is not { Count: > 0 } en ? ""
        : Cuantos(en.Count, "En la colección {1}", "En las colecciones {1}", Textos.Unir(Colecciones.Where(c => en.Contains(c.Id)).Select(c => c.Nombre)));

    /// <summary>Si todas las elegidas están ya en esa colección.</summary>
    public bool Estan(long id) => Elegidas.Count > 0 && Elegidas.All(t => servicios.Historial.ColeccionesDe(t.E.Id).Contains(id));

    /// <summary>Mete las elegidas en una colección o, si ya están todas, las saca.</summary>
    public void Alternar(long id)
    {
        bool sacar = Estan(id);
        foreach (var t in Elegidas) if (sacar) servicios.Historial.Sacar(id, t.E.Id); else servicios.Historial.Meter(id, t.E.Id);
        servicios.PonerListaAlDia(id);
        Refrescar();
    }

    public void MeterEnNueva()
    {
        var cuales = Elegidas;
        if (cuales.Count == 0 || PedirNombre(Tr("Nueva colección"), "") is not { } n || servicios.Historial.CrearColeccion(n) is not { } id) return;
        foreach (var t in cuales) servicios.Historial.Meter(id, t.E.Id);
        Refrescar();
    }

    // ---------- Descargas ----------
    public ObservableCollection<TarjetaHistorial> Entradas { get; } = [];
    public IReadOnlyList<string> Redes { get; private set; } = [Todas];
    public bool HayRedes => Redes.Count > 2;
    public bool HayMas { get; private set; }
    public string Resumen { get; private set; } = "";
    public bool Vacio => VerColecciones ? Tarjetas.Count == 0 && Sueltas.Count == 0 : Entradas.Count == 0;
    bool ColeccionVacia => abierta is { Cuantas: 0 };
    bool Buscando => texto.Trim().Length > 0 || Fuera && (red.Length > 0 || filtro.Valor != null);
    public string TituloVacio => ColeccionVacia ? Tr("Esta colección está vacía") : Buscando ? Tr("No hay nada con esa búsqueda") : Tr("Todavía no has descargado nada");
    public string TextoVacio => ColeccionVacia ? faltas.Count + enCola > 0 ? "" : Tr("Vuelve al historial, pulsa con el botón derecho en una descarga y añádela.") : Buscando ? Tr("Prueba con otra palabra o elige «Todas».") : Tr("Lo que descargues quedará apuntado aquí para volver a encontrarlo.");

    string texto = "";
    public string Texto { get => texto; set { if (Poner(ref texto, value)) _ = Esperar(); } }
    public string GuiaBuscar => EnAbierta ? Tr("Buscar aquí dentro") : Tr("Buscar descargas y colecciones");
    /// <summary>Vacía son todas.</summary>
    string red = "";
    public string Red { get => red.Length == 0 ? Todas : red; set { if (value != null && Poner(ref red, value == Todas ? "" : value)) Leer(); } }
    TarjetaHistorial? elegida;
    /// <summary>Al vaciar la lista para llenarla otra vez, la ventana avisa de que no hay nada elegido: no es verdad.</summary>
    bool releyendo;
    public TarjetaHistorial? Elegida { get => elegida; set { if (Poner(ref elegida, value)) { Avisar(nameof(HayElegida)); Avisar(nameof(HayPanel)); Aviso = ""; Avisar(nameof(DondeEsta)); if (value != null || !releyendo) Etiquetas.Ver(EnTabla ? abierta : null, value?.E); } } }
    /// <summary>Hay algo de lo que enseñar el detalle.</summary>
    public bool HayElegida => elegida is { EsMonton: false };

    async Task Esperar()
    {
        int esta = ++vuelta;
        await Task.Delay(200); // Mientras se escribe no se busca con cada letra.
        if (esta == vuelta) Leer();
    }

    public void Refrescar()
    {
        Redes = [Todas, .. servicios.Historial.Redes()];
        if (!Redes.Contains(red)) red = "";
        Leer(Entradas.Count);
    }

    void Leer(int cuantas = 0)
    {
        LeerColecciones();
        Traer(0, Math.Max(Pagina, cuantas));
    }

    void Traer(int desde, int cuantas = Pagina)
    {
        var (h, antes) = (servicios.Historial, elegida);
        var viejas = Entradas.ToLookup(t => (t.E.Id, t.EsMonton));
        if (desde == 0) { releyendo = true; Entradas.Clear(); }
        int van = 0;
        if (VerLista)
        {
            string? de = Fuera && red.Length > 0 ? red : null;
            var clase = Fuera ? filtro.Valor : null;
            IEnumerable<(Entrada E, Coleccion? Monton, int Cuantas)> pagina = abierta != null ? h.DeColeccion(abierta.Id, texto, cuantas + 1, desde).Select(e => (e, (Coleccion?)null, 1))
                : enSueltas ? h.Buscar(texto, null, cuantas + 1, desde, null, !buscandoSueltas).Select(e => (e, (Coleccion?)null, 1))
                : h.PorDias(texto, de, clase, cuantas + 1, desde).Select(m => (m.E, m.Coleccion is { } id ? Colecciones.FirstOrDefault(c => c.Id == id) : null, m.Cuantas));
            foreach (var x in pagina) if (++van <= cuantas) Entradas.Add(Tarjeta(x.E, viejas[(x.E.Id, x.Monton != null)].FirstOrDefault(), x.Monton, x.Cuantas));
        }
        if (desde == 0) varias = [];
        HayMas = van > cuantas;
        // El detalle solo sale al elegir algo: al leer otra vez se conserva lo elegido, si sigue ahí.
        if (desde == 0) { elegida = null; Elegida = antes is null ? null : Entradas.FirstOrDefault(t => t.E.Id == antes.E.Id && t.EsMonton == antes.EsMonton); Avisar(nameof(Elegida)); Avisar(nameof(HayElegida)); releyendo = false; if (elegida is null) Etiquetas.Ver(EnTabla ? abierta : null, null); }
        Resumir();
    }

    void Resumir()
    {
        var (n, b) = servicios.Historial.EsteMes(DateTime.Now);
        Resumen = n == 0 ? Tr("Ninguna descarga este mes") : Cuantos(n, "{0} descarga este mes, {1}", "{0} descargas este mes, {1}", Textos.Tamano(b).Replace(' ', '\u00a0'));
        foreach (var p in new[] { nameof(Resumen), nameof(HayMas), nameof(Vacio), nameof(TituloVacio), nameof(TextoVacio), nameof(EnEtiquetas), nameof(EnDetalle), nameof(HayPanel) }) Avisar(p);
    }
}
