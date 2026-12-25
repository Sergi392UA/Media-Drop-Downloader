using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Cómo se ve una descarga en la cola.</summary>
public sealed class TarjetaCola : Observable, IFilaCola
{
    readonly Cola cola;
    readonly Servicios servicios;
    EstadoSesion sesion;
    Sesion? origen;
    double tope;

    public ElementoCola E { get; }
    public Orden Pausar { get; }
    public Orden Continuar { get; }
    public Orden Parar { get; }
    public Orden Resolver { get; }
    public Orden Quitar { get; }
    public Orden Abrir { get; }
    public Orden Ensenar { get; }
    public Orden CopiarDetalle { get; }

    /// <param name="alQuitar">La saca de la cola.</param>
    /// <param name="elegirCarpeta">Pregunta por otra carpeta; devuelve null si se cancela.</param>
    public TarjetaCola(Cola cola, ElementoCola e, Servicios servicios, Action<TarjetaCola> alQuitar, Func<string?> elegirCarpeta)
    {
        this.cola = cola;
        this.servicios = servicios;
        E = e;
        // WPF admite estos avisos desde cualquier hilo.
        e.Cambio += () =>
        {
            if (e.Estado == EstadoCola.Fallida && e.Resultado is { } r && Fallos.Explicar(r.Fallo, Red).Remedio == Remedio.UsarSesion)
            {
                (sesion, origen) = e.Busqueda.Sesion != null ? (EstadoSesion.Usada, null) : servicios.Sesion(e.Busqueda.Red);
                if (origen != null && servicios.SiempreConSesion(Red)) { cola.Continuar(e, sesion: origen); return; }
            }
            Avisar();
        };
        Pausar = new(() => cola.Pausar(e));
        Parar = new(() => cola.Parar(e));
        Continuar = new(() => cola.Continuar(e));
        Quitar = new(() => alQuitar(this));
        Abrir = new(() => { if (e.Resultado?.Archivos.Count > 0) Carpetas.Abrir(e.Resultado.Archivos[0]); });
        Ensenar = new(() => { if (e.Resultado?.Archivos.Count > 0) Carpetas.Ensenar(e.Resultado.Archivos[0]); });
        CopiarDetalle = new(() => Carpetas.Copiar(e.Resultado?.Detalle ?? ""));
        Resolver = new(() => Arreglar(elegirCarpeta));
    }

    /// <summary>Lo que hace el botón que acompaña al fallo.</summary>
    public void Arreglar(Func<string?> elegirCarpeta)
    {
        tope = 0;
        if (Remedio == Remedio.CambiarFormato && !EsMp4) cola.Continuar(E, E.Opciones with { Video = FormatoVideo.Mp4 });
        else if (Remedio == Remedio.CambiarCarpeta) { if (elegirCarpeta() is { } otra) cola.Continuar(E, otroDestino: otra); }
        else if (Remedio == Remedio.UsarSesion && origen != null) cola.Continuar(E, sesion: origen);
        else cola.Continuar(E);
    }

    /// <summary>Su sitio en la lista de la que sale, o cero.</summary>
    public int Numero { get; init; }
    /// <summary>Cuántas publicaciones son. Lo que se elige de un álbum de fotos se baja junto.</summary>
    public int Piezas { get; init; } = 1;
    public System.Windows.Media.ImageSource? Imagen { get; init; }
    /// <summary>La última vez se quedó a medias.</summary>
    public bool Empezado { get; init; }

    Avance? V => E.Avance;
    bool EsMp4 => E.Opciones.Tipo != TipoDescarga.Video || E.Opciones.Video == FormatoVideo.Mp4;
    Mensaje? Mensaje => E.Estado == EstadoCola.Fallida && E.Resultado is { } r ? Fallos.Explicar(r.Fallo, Red, sesion, servicios.NombreNavegador) : null;
    string Red => E.Busqueda.Red.Nombre;
    Remedio Remedio => Mensaje?.Remedio ?? Remedio.Ninguno;

    public string Titulo => E.Busqueda.Mejor.Titulo?.ReplaceLineEndings(" ") ?? E.Busqueda.Mejor.Autor ?? Tr("Sin título");
    public bool Fallida => E.Estado == EstadoCola.Fallida;
    public bool Terminada => E.Estado == EstadoCola.Terminada;
    public bool SePuedePausar => (E.Estado is EstadoCola.Descargando or EstadoCola.Esperando) && !Grabando;
    public bool Grabando => E.Grabando;
    public bool SePuedeParar => Grabando && V?.Etapa != Etapa.Guardando;
    public bool EnPausa => E.Estado == EstadoCola.Pausada;
    public bool VerBarra => E.Estado == EstadoCola.Descargando || EnPausa && V != null;

    /// <summary>Entre 0 y 100. No retrocede, aunque el motor recalcule el total sobre la marcha.</summary>
    public double Porcentaje => tope = Math.Max(tope, 100 * (V?.Fraccion ?? 0));
    public bool SinPorcentaje => E.Estado == EstadoCola.Descargando && V?.Fraccion is null;

    public string Derecha => !VerBarra || V?.Fraccion is null ? ""
        : E.Busqueda.Mejor.Elementos > 1 && V.Hechos > 0 ? Tr("{0} de {1}", V.Hechos, E.Busqueda.Mejor.Elementos) : Tr("{0} %", Math.Floor(Porcentaje));

    public string Texto => $"{Ficha.Describir(E.Busqueda, E.Opciones)}. " + E.Estado switch
    {
        EstadoCola.Esperando => Tr("Esperando turno"),
        EstadoCola.Pausada => Tr("En pausa"),
        EstadoCola.Terminada => Textos.Unir(Tr("Guardado"), Peso() is > 0 and var b ? Textos.Tamano(b) : ""),
        EstadoCola.Fallida => "",
        _ => V switch
        {
            null => Haciendo,
            { Etapa: Etapa.Convirtiendo or Etapa.Guardando } or { Etapa: Etapa.Descargando, BytesPorSegundo: null } => Haciendo,
            { Etapa: Etapa.Grabando, Bytes: 0 } => Tr("Conectando con la emisión"),
            { Etapa: Etapa.Grabando } => Textos.Unir(Tr("Grabando"), Textos.Duracion(V.Lleva.TotalSeconds), Textos.Tamano(V.Bytes)),
            { Queda: { } q, BytesPorSegundo: { } v } => Tr("Quedan {0} a {1}/s", Textos.Queda(q), Textos.Tamano(v)),
            { BytesPorSegundo: { } v } => Tr("A {0}/s", Textos.Tamano(v)),
            _ => Haciendo
        }
    };

    /// <summary>Qué se está haciendo, en una palabra.</summary>
    internal string Haciendo => V switch
    {
        null => E.Busqueda.Mejor.SinAbrir ? Tr("Buscando") : Tr("Empezando"),
        { Etapa: Etapa.Convirtiendo } => Tr("Convirtiendo"),
        { Etapa: Etapa.Guardando } => Tr("Guardando"),
        _ => Tr("Descargando")
    };

    // ---------- Como una línea de su lista ----------
    internal static string Numerar(int n, string titulo) => n > 0 ? Tr("{0}. {1}", n, titulo) : titulo;
    public string Linea => Numerar(Numero, Titulo);
    public string Corto => E.Estado switch
    {
        EstadoCola.Esperando => Tr("Esperando"),
        EstadoCola.Pausada => Tr("En pausa"),
        EstadoCola.Terminada => Tr("Guardado"),
        EstadoCola.Fallida => Tr("No se ha podido"),
        _ => V is { Etapa: Etapa.Descargando, Fraccion: not null } ? Tr("{0} %", Math.Floor(Porcentaje)) : Haciendo
    };
    public bool SePuedeQuitar => !Terminada && !Fallida;

    // ---------- Al preguntar qué se hace con lo que quedó ----------
    public bool TodoEnPausa => EnPausa;
    public string CuentaAntes => Empezado ? Tr("Empieza de nuevo") : Tr("Sin empezar");
    public string DatoAntes => Ficha.Describir(E.Busqueda, E.Opciones);

    long? peso;
    long Peso()
    {
        if (peso is null)
            try { peso = E.Resultado!.Archivos.Sum(f => new FileInfo(f).Length); } catch (IOException) { peso = 0; }
        return peso.Value;
    }

    public string QueHaPasado => Mensaje?.QueHaPasado ?? "";
    public string QueHacer => Mensaje?.QueHacer ?? "";
    public string TextoResolver => Remedio switch
    {
        Remedio.CambiarFormato when !EsMp4 => Tr("Descargar en MP4"),
        Remedio.CambiarCarpeta => Tr("Elegir otra carpeta"),
        Remedio.UsarSesion when origen != null => servicios.TextoUsarSesion,
        _ => Tr("Reintentar")
    };
    public bool HayDetalle => Fallida && !string.IsNullOrEmpty(E.Resultado?.Detalle);
}
