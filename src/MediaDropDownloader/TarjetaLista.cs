using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Lo que se ve en la cola: una descarga suelta o una lista entera.</summary>
public interface IFilaCola
{
    bool Terminada { get; }
    /// <summary>Nada en marcha ni esperando, y algo en pausa.</summary>
    bool TodoEnPausa { get; }
    Orden Continuar { get; }
    Orden Quitar { get; }
}

/// <summary>Algo de la lista que se descargó antes de cerrar la aplicación.</summary>
public sealed record HechaAntes(int Numero, string Titulo) { public string Linea => TarjetaCola.Numerar(Numero, Titulo); }

/// <summary>Una lista en la cola: una sola tarjeta para todo lo suyo, que se puede desplegar.</summary>
public sealed class TarjetaLista : Observable, IFilaCola
{
    readonly Servicios servicios;
    readonly SynchronizationContext? pantalla = SynchronizationContext.Current;
    readonly bool musica;
    readonly int antes;
    // Los avisos llegan desde los hilos de las descargas: nunca se cambia el que se está recorriendo, se pone otro.
    TarjetaCola[] piezas = [];
    int avisando;

    /// <param name="hechas">Lo que ya se había descargado de este mismo encargo antes de cerrar la aplicación.</param>
    /// <param name="quitar">Saca de la cola varias a la vez.</param>
    public TarjetaLista(Cola cola, Servicios servicios, Coleccion c, bool musica, IReadOnlyList<Pendiente> hechas, Action<IReadOnlyList<TarjetaCola>> quitar, Func<string, string, string, bool> confirmar,
        Func<string?> elegirCarpeta, Action<long> verColeccion)
    {
        (this.servicios, C, this.musica) = (servicios, c, musica);
        antes = hechas.Sum(h => Math.Max(1, h.Piezas.Count));
        Filas = [.. hechas.Select(h => new HechaAntes(h.Piezas.Count == 1 ? h.Piezas[0].Numero : 0, h.Titulo ?? Tr("Sin título")))];
        // Primero las que esperan: si no, irían arrancando según se paran las otras.
        Pausar = new(() => { foreach (var t in piezas.OrderBy(t => t.E.Estado != EstadoCola.Esperando).ToArray()) if (t.SePuedePausar) cola.Pausar(t.E); });
        Continuar = new(() => { foreach (var t in piezas) if (t.EnPausa) cola.Continuar(t.E); });
        Resolver = new(() =>
        {
            // La carpeta se pregunta una sola vez para todas.
            string? elegida = null;
            bool preguntado = false;
            string que = TextoResolver;
            foreach (var t in Fallidas.Where(t => t.TextoResolver == que).ToArray())
                t.Arreglar(() => { if (!preguntado) (preguntado, elegida) = (true, elegirCarpeta()); return elegida; });
        });
        QuitarFallidas = new(() => quitar([.. Fallidas]));
        Quitar = new(() =>
        {
            if (Quedan > 1 && !confirmar(Tr("¿Quitar «{0}» de la cola?", c.Nombre), TextoQuedan + ". " + Tr("Lo que ya se ha descargado no se borra."), Tr("Quitar"))) return;
            quitar(piezas);
        });
        Desplegar = new(() => { desplegada = !desplegada; Avisar(nameof(Desplegada)); Avisar(nameof(TextoDesplegar)); });
        Ver = new(() => verColeccion(c.Id));
        _ = PonerImagen();
    }

    public Coleccion C { get; }
    public Orden Pausar { get; }
    public Orden Continuar { get; }
    public Orden Resolver { get; }
    public Orden Quitar { get; }
    public Orden QuitarFallidas { get; }
    public Orden Desplegar { get; }
    public Orden Ver { get; }

    public IReadOnlyList<TarjetaCola> Piezas => piezas;
    /// <summary>Lo que se ve al desplegarla: <see cref="HechaAntes"/> y <see cref="TarjetaCola"/>, por el orden de la lista.</summary>
    public System.Collections.ObjectModel.ObservableCollection<object> Filas { get; }

    public void Anadir(IReadOnlyList<TarjetaCola> nuevas)
    {
        static int Sitio(object f) => f is TarjetaCola t ? t.Numero : ((HechaAntes)f).Numero;
        foreach (var t in nuevas)
        {
            t.PropertyChanged += (_, _) => AlCambiar();
            int i = Filas.Count;
            while (i > 0 && t.Numero > 0 && Sitio(Filas[i - 1]) > t.Numero) i--;
            Filas.Insert(i, t);
        }
        piezas = [.. piezas, .. nuevas];
        if (Imagen is null && nuevas.FirstOrDefault(t => t.Imagen != null) is { } con) Imagen = con.Imagen;
        Avisar();
    }

    public void Sacar(IReadOnlyCollection<TarjetaCola> estas)
    {
        piezas = [.. piezas.Except(estas)];
        foreach (var t in estas) Filas.Remove(t);
        Avisar();
    }

    /// <summary>El avance llega muchas veces por segundo y de varias a la vez: se junta en un solo aviso.</summary>
    void AlCambiar()
    {
        if (pantalla is null) { Avisar(); return; }
        if (Interlocked.Exchange(ref avisando, 1) == 0) pantalla.Post(_ => { avisando = 0; if (Imagen is null && Hechas > 0) _ = PonerImagen(); Avisar(); }, null);
    }

    bool pidiendo;
    async Task PonerImagen()
    {
        if (pidiendo) return;
        pidiendo = true;
        try { Imagen = await Task.Run(() => servicios.Historial.Portada(C) is [var f, ..] ? Imagenes.LeerArchivo(f, 92) : null) ?? Imagen; }
        catch (System.IO.IOException) { } // Sin portada se ve igual.
        pidiendo = false;
        if (Imagen != null) Avisar(nameof(Imagen));
    }

    IEnumerable<TarjetaCola> Fallidas => piezas.Where(t => t.Fallida);
    public ImageSource? Imagen { get; private set; }
    public string Titulo => C.Nombre;
    public int Total => antes + piezas.Sum(t => t.Piezas);
    public int Hechas => antes + piezas.Sum(t => t.Terminada ? t.Piezas : t.Piezas > 1 ? Math.Min(t.Piezas, t.E.Avance?.Hechos ?? 0) : 0);
    public int Quedan => piezas.Sum(t => t.Terminada || t.Fallida ? 0 : t.Piezas);
    public string TextoQuedan => musica ? Cuantos(Quedan, "Queda {0} canción", "Quedan {0} canciones") : Cuantos(Quedan, "Queda {0} publicación", "Quedan {0} publicaciones");
    public bool Terminada => piezas.All(t => t.Terminada);
    public bool SePuedePausar => piezas.Any(t => t.SePuedePausar);
    public bool EnPausa => !SePuedePausar && piezas.Any(t => t.EnPausa);
    public bool TodoEnPausa => EnPausa && !piezas.Any(t => t.E.Estado is EstadoCola.Descargando);
    public bool VerBarra => !Terminada;

    double tope;
    /// <summary>Entre 0 y 100. Cuenta también lo que lleva cada una de las que están en marcha. No retrocede.</summary>
    public double Porcentaje => tope = Math.Max(Total == lasDelTope ? tope : 0, 100.0 * (antes + piezas.Sum(t => t.Piezas * (t.Terminada ? 1 : t.E.Avance?.Fraccion is { } f && !t.Fallida ? Math.Clamp(f, 0, 1) : 0))) / Math.Max(1, lasDelTope = Total));
    int lasDelTope;
    public string Derecha => VerBarra ? Tr("{0} %", Math.Floor(Porcentaje)) : "";

    public string Texto
    {
        get
        {
            if (Terminada) return Textos.Unir(Tr("Guardado"), musica ? Cuantos(Total, "{0} canción", "{0} canciones") : Cuantos(Total, "{0} publicación", "{0} publicaciones"));
            string van = musica ? Cuantos(Total, "{1} de {0} canción", "{1} de {0} canciones", Hechas) : Cuantos(Total, "{1} de {0} publicación", "{1} de {0} publicaciones", Hechas);
            var enMarcha = piezas.Where(t => t.E.Estado == EstadoCola.Descargando).ToArray();
            string como = enMarcha.Length > 0 ? enMarcha.Sum(t => t.E.Avance?.BytesPorSegundo ?? 0) is > 0 and var v ? Tr("A {0}/s", Textos.Tamano(v)) : enMarcha[0].Haciendo
                : piezas.Any(t => t.E.Estado == EstadoCola.Esperando) ? Tr("Esperando turno") : EnPausa ? Tr("En pausa") : "";
            return como.Length > 0 ? $"{van}. {como}" : van;
        }
    }

    public bool HayFallidas => piezas.Any(t => t.Fallida);
    /// <summary>Cuántas han fallado y qué le ha pasado a la primera. Al desplegarla, cada una dice lo suyo.</summary>
    public string QueHaPasado => Fallidas.FirstOrDefault() is { } f ? Cuantos(Fallidas.Count(), "No se ha podido descargar {0}", "No se han podido descargar {0}") + ". " + f.QueHaPasado : "";
    public string QueHacer => Fallidas.FirstOrDefault()?.QueHacer ?? "";
    public string TextoResolver => Fallidas.FirstOrDefault()?.TextoResolver ?? "";

    bool desplegada;
    public bool Desplegada => desplegada;
    public string TextoDesplegar => (musica, desplegada) switch
    {
        (true, false) => Tr("Ver canciones"), (true, true) => Tr("Ocultar canciones"),
        (false, false) => Tr("Ver publicaciones"), _ => Tr("Ocultar publicaciones")
    };

    // ---------- Al preguntar qué se hace con lo que quedó ----------
    public string CuentaAntes => Tr("{0} de {1}", Hechas, Total);
    public string DatoAntes => $"{Textos.Origen(C)}. {TextoQuedan}";
}
