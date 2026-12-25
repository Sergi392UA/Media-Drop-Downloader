using System.Globalization;
using System.IO;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Una casilla del panel de etiquetas.</summary>
/// <param name="guia">Un ejemplo que se ve mientras está vacía.</param>
public sealed class CampoEtiqueta(string nombre, Action alEscribir, string guia = "") : Observable
{
    public string Nombre => Tr(nombre);
    public string Guia => guia.Length > 0 ? Tr(guia) : "";
    string valor = "", original = "";
    public string Valor { get => valor; set { if (Poner(ref valor, value ?? "")) alEscribir(); } }
    bool fijo;
    /// <summary>No se puede escribir: el archivo no está o se está guardando.</summary>
    public bool Fijo { get => fijo; set => Poner(ref fijo, value); }

    public bool Cambiado => valor.Trim() != original;
    /// <summary>Lo que hay que guardar, o null si no se ha tocado.</summary>
    public string? Nuevo => Cambiado ? valor.Trim() : null;
    /// <summary>Lo que está guardado ahora. Lo escrito y sin guardar se respeta.</summary>
    public void Leido(string v) { bool tocado = Cambiado; original = v.Trim(); if (!tocado) Poner(ref valor, original, nameof(Valor)); }
    public void Guardado() => original = valor.Trim();
}

/// <summary>Las casillas de una canción, o las de toda una colección.</summary>
public abstract class HojaEtiquetas : Observable
{
    public IReadOnlyList<CampoEtiqueta> Largos { get; protected init; } = [];
    /// <summary>Los que van de dos en dos.</summary>
    public IReadOnlyList<CampoEtiqueta> Cortos { get; protected init; } = [];
    protected IEnumerable<CampoEtiqueta> Todos => Largos.Concat(Cortos);

    public byte[]? NuevaCaratula { get; private set; }
    ImageSource? caratula;
    public ImageSource? Caratula { get => caratula; protected set { if (Poner(ref caratula, value)) Avisar(nameof(TextoCaratula)); } }
    public string TextoCaratula => caratula is null ? Tr("Poner una carátula") : Tr("Cambiar la carátula");
    public virtual bool ConCaratula => true;
    public void PonerCaratula(byte[] datos) { NuevaCaratula = datos; Caratula = Imagenes.Leer(datos, 120); Escrito(); }

    public bool Cambiada => NuevaCaratula != null || Todos.Any(c => c.Cambiado);
    protected abstract string NotaDeSiempre { get; }
    string mensaje = "";
    public bool Mal { get; private set; }
    public string Nota => mensaje.Length > 0 ? mensaje : Cambiada ? Tr("Hay cambios sin guardar.") : NotaDeSiempre;
    public void Decir(string m, bool mal = false) { (mensaje, Mal) = (m, mal); Avisar(nameof(Mal)); Avisar(nameof(Nota)); }
    /// <summary>Al tocar algo, lo que se había dicho antes ya no vale.</summary>
    protected void Escrito() => Decir("");

    public void Fijar(bool si) { foreach (var c in Todos) c.Fijo = si; }
    protected void Guardada() { NuevaCaratula = null; foreach (var c in Todos) c.Guardado(); }
}

/// <summary>Una canción.</summary>
public sealed class HojaCancion : HojaEtiquetas
{
    readonly CampoEtiqueta titulo, artista, album, anio, pista;
    Etiquetas leidas = new();

    public HojaCancion(Entrada e)
    {
        E = e;
        Largos = [titulo = new(Frase("Título"), Escrito), artista = new(Frase("Artista"), Escrito), album = new(Frase("Álbum"), Escrito)];
        Cortos = [anio = new(Frase("Año"), Escrito), pista = new(Frase("Pista"), Escrito)];
        // Mientras se lee el archivo, lo que dice el historial.
        titulo.Leido(e.Titulo); artista.Leido(e.Autor); album.Leido(e.Album);
        Fijar(true);
    }

    public Entrada E { get; private set; }
    string? Archivo => E.Archivos.FirstOrDefault(f => Clases.De(f) == Clase.Musica);
    public override bool ConCaratula => Archivo is { } f && EditorEtiquetas.AdmiteCaratula(f);
    protected override string NotaDeSiempre => Tr("Se escriben dentro del archivo. El audio no cambia.") + (ConCaratula ? "" : " " + Tr("En un archivo WAV no cabe la carátula."));

    public async Task Leer(Servicios s, Entrada e)
    {
        E = e;
        var (esta, hay) = Archivo is { } f ? await Task.Run(async () => (File.Exists(f), await s.Motores.LeerEtiquetas(f))) : (false, null);
        if (hay is null)
        {
            Fijar(true);
            Decir(!esta ? Tr("El archivo ya no está en su sitio.") : EditorEtiquetas.Admite(Archivo!) ? Tr("No se han podido leer las etiquetas de este archivo.") : Tr("Este tipo de archivo no admite etiquetas."), true);
            return;
        }
        leidas = hay;
        titulo.Leido(hay.Titulo.Length > 0 ? hay.Titulo : e.Titulo); artista.Leido(hay.Artista); album.Leido(hay.Album); anio.Leido(hay.Anio); pista.Leido(hay.Numero);
        if (NuevaCaratula is null) Caratula = hay.Caratula is { } c ? await Task.Run(() => Imagenes.Leer(c, 120)) : null;
        Fijar(false);
        Avisar(nameof(Nota));
    }

    /// <summary>Lo que no vale, o vacío.</summary>
    string Repasar()
    {
        anio.Valor = Cifras(anio.Valor); pista.Valor = Cifras(pista.Valor);
        if (titulo.Valor.Trim().Length == 0) return Tr("El título no puede quedar vacío.");
        if (anio.Nuevo is { Length: > 0 } a && !(a.Length == 4 && a.All(char.IsAsciiDigit))) return Tr("El año son cuatro cifras.");
        if (pista.Nuevo is { Length: > 0 } p && !(p.Length <= 3 && p.All(char.IsAsciiDigit) && p.Trim('0').Length > 0)) return Tr("La pista es un número del 1 al 999.");
        return "";
    }
    /// <summary>Un teclado árabe o hindi puede escribir otras cifras.</summary>
    static string Cifras(string t) => string.Concat(t.Trim().Select(c => CharUnicodeInfo.GetDecimalDigitValue(c) is >= 0 and var n ? (char)('0' + n) : c));

    public async Task<bool> Guardar(Servicios s)
    {
        if (Repasar() is { Length: > 0 } mal) { Decir(mal, true); return false; }
        if (!Cambiada) { Decir(Tr("No has cambiado nada.")); return false; }
        string f = Archivo!;
        var c = new CambioEtiquetas
        {
            Titulo = titulo.Nuevo, Artista = artista.Nuevo, Album = album.Nuevo, Fecha = anio.Nuevo, Caratula = NuevaCaratula,
            // Si decía «3/12», el 12 se queda.
            Pista = pista.Nuevo is { Length: > 0 } p && leidas.Pista.Split('/') is [_, var total] ? $"{p}/{total}" : pista.Nuevo
        };
        Fijar(true);
        var r = await Task.Run(() => s.Motores.CambiarEtiquetas(f, c));
        Fijar(false);
        if (r != FalloEtiquetas.Ninguno) { Decir(ModeloEtiquetas.Explicar(r), true); return false; }
        ModeloEtiquetas.Apuntar(s, E, titulo.Valor.Trim(), artista.Valor.Trim(), album.Valor.Trim(), c.Caratula);
        foreach (long id in s.Historial.ColeccionesDe(E.Id)) s.PonerListaAlDia(id);
        leidas = leidas with { Pista = c.Pista ?? leidas.Pista };
        Guardada();
        Decir(Tr("Guardadas. La colección ya las usa."));
        return true;
    }
}

/// <summary>Todas las canciones de una colección a la vez.</summary>
public sealed class HojaColeccion : HojaEtiquetas
{
    readonly CampoEtiqueta nombre, artista, genero;

    public HojaColeccion() => Largos = [nombre = new(Frase("Nombre de la colección"), Escrito), artista = new(Frase("Artista del álbum"), Escrito, Frase("Varios artistas")), genero = new(Frase("Género"), Escrito)];

    public Coleccion C { get; private set; } = new(0, "", 0, 0);
    protected override string NotaDeSiempre => Cuantos(C.Musica, "Se aplica a {0} canción. Lo que dejes vacío no se toca.", "Se aplica a las {0} canciones. Lo que dejes vacío no se toca.") + (hayWav ? " " + Tr("En los archivos WAV no caben la carátula ni el artista del álbum.") : "");
    bool hayWav;

    public void Leer(Servicios s, Coleccion c)
    {
        C = c;
        nombre.Leido(c.Nombre);
        hayWav = s.Historial.DeColeccion(c.Id).SelectMany(e => e.Archivos).Any(f => EditorEtiquetas.Admite(f) && !EditorEtiquetas.AdmiteCaratula(f));
        if (NuevaCaratula is null) Caratula = Imagenes.LeerArchivo(s.Historial.Caratula(c.Id), 120);
        Avisar(nameof(Nota));
    }

    /// <param name="avance">Lo que lleva, para enseñarlo.</param>
    public async Task<bool> Guardar(Servicios s, Action<string> avance, CancellationToken parar)
    {
        // Aquí lo vacío no se toca: tampoco lo que se escribe y se vuelve a borrar.
        string? Escrita(CampoEtiqueta c) => c.Valor.Trim() is { Length: > 0 } v ? v : null;
        var c = new CambioEtiquetas { ArtistaAlbum = Escrita(artista), Genero = Escrita(genero), Caratula = NuevaCaratula };
        string? otro = nombre.Nuevo is { Length: > 0 } n ? n : null;
        bool enArchivos = c.ArtistaAlbum != null || c.Genero != null || c.Caratula != null;
        if (!enArchivos && otro is null) { nombre.Leido(C.Nombre); if (nombre.Valor.Trim().Length == 0) nombre.Valor = C.Nombre; Decir(Tr("No has cambiado nada.")); return false; }

        if (otro != null && !s.Historial.RenombrarColeccion(C.Id, otro)) { Decir(Tr("Ya hay otra colección con ese nombre."), true); return false; }
        if (otro is null && nombre.Cambiado) nombre.Valor = C.Nombre;
        if (!enArchivos) { C = C with { Nombre = otro! }; nombre.Guardado(); Decir(Tr("Nombre cambiado.")); return true; }

        Fijar(true);
        var canciones = s.Historial.DeColeccion(C.Id).Where(e => e.Clase == Clase.Musica).ToArray();
        int bien = 0, van = 0;
        var mal = new List<string>();
        try
        {
            foreach (var e in canciones)
            {
                parar.ThrowIfCancellationRequested();
                avance(Tr("Guardando {0} de {1}", ++van, canciones.Length));
                string f = e.Archivos.First(a => Clases.De(a) == Clase.Musica);
                if (c.Genero is null && EditorEtiquetas.Admite(f) && !EditorEtiquetas.AdmiteCaratula(f)) continue; // Un WAV: no le cabe nada de lo pedido.
                var r = await Task.Run(() => s.Motores.CambiarEtiquetas(f, c, parar), CancellationToken.None);
                if (r != FalloEtiquetas.Ninguno) { mal.Add($"{e.Titulo}: {ModeloEtiquetas.Explicar(r)}"); continue; }
                bien++;
                ModeloEtiquetas.Apuntar(s, e, null, null, null, EditorEtiquetas.AdmiteCaratula(f) ? c.Caratula : null);
            }
        }
        catch (OperationCanceledException) { }
        finally { Fijar(false); }
        if (c.Caratula != null && bien > 0) ModeloEtiquetas.GuardarImagen(s, c.Caratula, s.Historial.Caratula(C.Id));
        string hecho = Cuantos(bien, "Guardadas en {0} canción.", "Guardadas en {0} canciones.");
        if (parar.IsCancellationRequested) { Decir(hecho + " " + Tr("Has parado antes de acabar.")); return bien > 0 || otro != null; }
        // Si alguna ha fallado, lo escrito se queda para poder repetirlo.
        if (mal.Count == 0) Guardada(); else nombre.Guardado();
        Decir(mal.Count == 0 ? hecho : (bien > 0 ? hecho + "\n" : "") + Cuantos(mal.Count, "No se ha podido cambiar {0} canción:", "No se han podido cambiar {0} canciones:") + "\n" + string.Join("\n", mal.Take(5)) + (mal.Count > 5 ? "\n…" : ""), mal.Count > 0);
        return bien > 0 || otro != null;
    }
}

/// <summary>El panel de etiquetas de una colección de música.</summary>
public sealed class ModeloEtiquetas : Observable
{
    readonly Servicios servicios;
    readonly Dictionary<long, HojaCancion> canciones = [];
    readonly Dictionary<long, HojaColeccion> colecciones = [];
    HojaCancion? una;
    HojaColeccion? todas;
    CancellationTokenSource? parar;
    bool guardandoUna;
    string avance = "";

    /// <param name="alGuardar">Hay que volver a leer el historial. Verdadero si ha cambiado alguna carátula.</param>
    public ModeloEtiquetas(Servicios s, Action<bool> alGuardar)
    {
        servicios = s;
        modo = Modos[0];
        Guardar = new(() => { if (parar != null) parar.Cancel(); else if (!Guardando) Trabajo = AlGuardar(alGuardar); });
        CambiarCaratula = new(() => _ = Elegir());
    }

    public IReadOnlyList<Eleccion<bool>> Modos { get; } = [new(Frase("Esta canción"), false), new(Frase("Toda la colección"), true)];
    Eleccion<bool> modo;
    public Eleccion<bool> Modo { get => modo; set { if (value != null && Poner(ref modo, value)) Avisar(); } }
    public HojaEtiquetas? Hoja => modo.Valor ? todas : una;
    public bool HayHoja => Hoja != null;
    public Orden Guardar { get; }
    public Orden CambiarCaratula { get; }
    /// <summary>La pone la ventana.</summary>
    public Func<string?> ElegirImagen { get; set; } = () => null;

    public bool Guardando => guardandoUna || parar != null;
    public string TextoGuardar => parar != null ? Tr("Parar") : Tr("Guardar etiquetas");
    /// <summary>Lo que se está haciendo con toda una colección, aunque se esté mirando otra.</summary>
    public string Avance => avance;

    /// <summary>Lo que se está viendo. Lo escrito y sin guardar en otras canciones se conserva.</summary>
    public void Ver(Coleccion? c, Entrada? e)
    {
        bool otra = e?.Id != una?.E.Id;
        if (c is null) (una, todas) = (null, null);
        else
        {
            if (todas?.C.Id != c.Id) todas = colecciones.TryGetValue(c.Id, out var ya) ? ya : colecciones[c.Id] = new();
            if (!Guardando) todas.Leer(servicios, c);
            // Al pulsar en una canción se pasa a editarla; al volver a leer la lista, no.
            if (otra && e != null) Poner(ref modo, Modos[0], nameof(Modo));
            if (e is null) una = null;
            else if (otra)
            {
                una = canciones.TryGetValue(e.Id, out var suya) ? suya : canciones[e.Id] = new(e);
                una.Decir("");
                _ = una.Leer(servicios, e);
            }
        }
        foreach (var x in canciones.Where(x => x.Value != una && !x.Value.Cambiada).ToArray()) canciones.Remove(x.Key);
        foreach (var x in colecciones.Where(x => x.Value != todas && !x.Value.Cambiada).ToArray()) colecciones.Remove(x.Key);
        Avisar();
    }

    /// <summary>Lo último que se dijo estaba en el otro idioma.</summary>
    public void CambiarIdioma()
    {
        todas?.Decir("");
        if (una is not { } u) return;
        u.Decir("");
        _ = u.Leer(servicios, u.E);
    }

    /// <summary>Lo último que se ha mandado guardar. Acaba después de avisar al historial, no al dejar de estar «guardando».</summary>
    internal Task Trabajo { get; private set; } = Task.CompletedTask;
    async Task AlGuardar(Action<bool> avisar)
    {
        if (Hoja is not { } h) return;
        bool conCaratula = h.NuevaCaratula != null, bien;
        try
        {
            if (h is HojaCancion c) { guardandoUna = true; bien = await c.Guardar(servicios); }
            else
            {
                parar = new();
                Avisar(nameof(TextoGuardar));
                bien = await ((HojaColeccion)h).Guardar(servicios, t => Poner(ref avance, t, nameof(Avance)), parar.Token);
            }
        }
        catch (OperationCanceledException) { return; } // Se está cerrando la aplicación.
        finally { parar?.Dispose(); parar = null; guardandoUna = false; Poner(ref avance, "", nameof(Avance)); Avisar(nameof(TextoGuardar)); }
        // Si es de toda la colección, la canción que se estaba viendo también ha cambiado por dentro.
        if (bien && h is HojaColeccion && una is { Cambiada: false } v) _ = v.Leer(servicios, v.E);
        if (bien) avisar(conCaratula);
    }

    async Task Elegir()
    {
        if (Guardando || Hoja is not { ConCaratula: true } h || ElegirImagen() is not { } f) return;
        if (await Task.Run(() => servicios.Motores.PrepararCaratula(f)) is { } jpg) h.PonerCaratula(jpg);
        else h.Decir(Tr("No se ha podido abrir esa imagen."), true);
    }

    internal static string Explicar(FalloEtiquetas f) => f switch
    {
        FalloEtiquetas.NoEsta => Tr("El archivo ya no está en su sitio."),
        FalloEtiquetas.Abierto => Tr("Está abierto en otro programa. Ciérralo y vuelve a guardar."),
        FalloEtiquetas.SinPermiso => Tr("Windows no deja escribir en ese archivo."),
        FalloEtiquetas.SinEspacio => Tr("No queda espacio en el disco."),
        FalloEtiquetas.NoAdmite => Tr("Este tipo de archivo no admite etiquetas."),
        _ => Tr("No se ha podido escribir. El archivo se queda como estaba.")
    };

    internal static void Apuntar(Servicios s, Entrada e, string? titulo, string? autor, string? album, byte[]? caratula)
    {
        s.Historial.CambiarDatos(e, titulo, autor, album);
        if (caratula != null) GuardarImagen(s, caratula, s.Historial.Miniatura(e.Id));
    }
    internal static void GuardarImagen(Servicios s, byte[] datos, string archivo)
    {
        try { Imagenes.GuardarPequena(datos, archivo); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { s.Registro.Anotar("No se ha podido guardar la miniatura", x.Message); }
    }
}
