using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

// Los textos fijos se guardan en español y se traducen al enseñarlos.
public sealed record OpcionTipo(TipoDescarga Tipo, string Nombre, bool Disponible) { public string Texto => Tr(Nombre); public override string ToString() => Texto; }
public sealed record OpcionCalidad(string Titulo, string Detalle, int? Alto = null, int? Kbps = null)
{
    public override string ToString() => Textos.Unir(Titulo, Detalle);
}
public sealed record OpcionFormato(string Texto, object Valor) { public override string ToString() => Tr(Texto); }
public sealed record OpcionSubtitulo(string Texto, Subtitulo? Valor) { public override string ToString() => Texto; }

/// <summary>Un enlace buscado: lo que contiene y lo que el usuario elige de él.</summary>
public sealed class Ficha(Uri enlace, Servicios servicios) : Observable
{
    static readonly OpcionFormato[] Fotos = [new(Frase("Original, sin convertir"), FormatoFoto.Original), new("JPG", FormatoFoto.Jpg), new("PNG", FormatoFoto.Png)];
    static readonly OpcionFormato[] Audios = [new(Frase("MP3, el más compatible"), FormatoAudio.Mp3), new("M4A", FormatoAudio.M4a),
        new("OPUS", FormatoAudio.Opus), new("FLAC", FormatoAudio.Flac), new("WAV", FormatoAudio.Wav)];

    public Uri Enlace => enlace;
    public string Red { get; } = Redes.Identificar(enlace).Nombre;
    public Busqueda? Busqueda { get; private set; }
    Analisis? A => Lista ? Busqueda!.Mejor : null;

    // ---------- Estado ----------
    public bool Buscando => Busqueda is null;
    public bool Lista => Busqueda?.Mejor.Fallo == Fallo.Ninguno;
    public Mensaje? Error => Busqueda is { Mejor.Fallo: not Fallo.Ninguno } b ? b.Mejor.Motor == LectorSpotify.Motor ? LectorSpotify.Explicar(b.Mejor.Fallo) : Fallos.Explicar(b.Mejor.Fallo, Red, Sesion, servicios.NombreNavegador) : null;
    public string Detalle => Busqueda is null ? "" : string.Join("\n", Busqueda.Intentos.Select(i => $"[{i.Motor}] {i.Fallo}: {i.Detalle}"));
    public EstadoSesion Sesion { get; private set; }
    public bool SeOfreceSesion => Error?.Remedio == Remedio.UsarSesion && Sesion is EstadoSesion.Disponible or EstadoSesion.Posible;
    /// <summary>Lo que falta se arregla en Ajustes: activar la sesión o elegir otro navegador.</summary>
    public bool SeArreglaEnAjustes => Error != null && Sesion is EstadoSesion.Apagada or EstadoSesion.Protegida;
    public string TextoUsarSesion => servicios.TextoUsarSesion;
    /// <summary>«Usar siempre en esta red». Se guarda al pulsar el botón, no al marcar la casilla.</summary>
    public bool Siempre { get; set; }
    public string TextoSiempre => Tr("Usarla siempre que {0} la pida, sin preguntar", Red);

    /// <summary>Por qué todavía no se puede descargar algo que sí se ha encontrado.</summary>
    public string Impedimento => A is not { } a ? "" : a.Canciones != null ? Tr("De Spotify solo se leen los títulos; el audio se busca en YouTube Music.") : a.EsLista ? Tr("Contiene varias publicaciones. Ábrela para elegir cuáles descargar.") : "";
    public bool EsLista => A?.EsLista == true;
    public bool EnDirecto => A?.Directo == true;
    /// <summary>La cuadrícula de una lista o un perfil. Se conserva para poder volver a ella.</summary>
    public ModeloLista? Contenido { get; set; }
    /// <summary>Lo mismo, si es de Spotify.</summary>
    public ModeloSpotify? Canciones { get; set; }
    /// <summary>La pantalla para elegir el fragmento viéndolo, con su copia pequeña. Se guarda por si se vuelve a ella.</summary>
    public ModeloFragmento? Trozo { get; set; }
    public ListaSpotify? DeSpotify => A?.Canciones;
    public bool SePuede => Lista && Impedimento.Length == 0;

    public string Cabecera => A is { Canciones: { } l } ? Textos.Unir(Red, Textos.Piezas(Core.Clase.Musica, l.Canciones.Count)) : A is { } a ? Textos.Unir(Red, Textos.Contenido(a), Busqueda!.Sesion != null ? Tr("con tu sesión") : "") : Red;
    public string Titulo => A?.Titulo?.ReplaceLineEndings(" ") ?? Tr("Sin título");
    public string Autor => A?.Autor ?? "";

    public byte[]? DatosMiniatura { get; private set; }
    string repetida = "";
    /// <summary>Aviso de que ya se descargó antes. No impide volver a hacerlo.</summary>
    public string Repetida { get => repetida; set => Poner(ref repetida, value); }

    ImageSource? imagen;
    public ImageSource? Imagen { get => imagen; private set => Poner(ref imagen, value); }

    /// <summary>
    /// Primero siempre sin sesión. Con ella solo si se ha pedido (<paramref name="conSesion"/>) o si la red la
    /// exige y el usuario eligió usarla siempre ahí.
    /// </summary>
    public async Task Buscar(CancellationToken cancelar, bool conSesion = false)
    {
        var motores = servicios.Motores;
        Busqueda = null;
        Avisar();
        Busqueda? b = null;
        if (!conSesion)
        {
            Sesion = EstadoSesion.SinMirar;
            b = await motores.Buscar(enlace, cancelar);
            conSesion = Fallos.Explicar(b.Mejor.Fallo, Red).Remedio == Remedio.UsarSesion;
        }
        if (conSesion)
        {
            var (estado, origen) = await Task.Run(() => servicios.Sesion(Redes.Identificar(enlace)), cancelar);
            if (origen != null && (b is null || servicios.SiempreConSesion(Red)))
            {
                b = await motores.Buscar(enlace, cancelar, origen);
                estado = EstadoSesion.Usada;
            }
            Sesion = estado;
            b ??= await motores.Buscar(enlace, cancelar); // La sesión ha desaparecido entre medias.
        }
        Busqueda = b;
        if (Lista) Preparar(servicios.Ajustes.UltimasOpciones);
        Avisar();
        if (A?.Miniatura is { } m && await motores.Bajar(m, cancelar) is { } datos) { DatosMiniatura = datos; Imagen = Imagenes.Leer(datos, 560); }
    }

    // ---------- Lo que se elige ----------
    bool Galeria => A?.Motor == "gallery-dl";
    bool Mezcla => A is { TieneVideo: true, SoloFotos.Count: > 0 };

    public IReadOnlyList<OpcionTipo> Tipos { get; private set; } = [];
    public IReadOnlyList<OpcionCalidad> Calidades { get; private set; } = [];
    public IReadOnlyList<OpcionFormato> Formatos { get; private set; } = [];
    public IReadOnlyList<OpcionSubtitulo> Subtitulos { get; private set; } = [];

    // Las listas de la pantalla devuelven null un instante al cambiar su contenido: se ignora.
    OpcionTipo? tipo;
    public OpcionTipo? Tipo { get => tipo; set { if (value is not { Disponible: true } || value == tipo) return; Recordar(); tipo = value; CambiarTipo(); } }
    OpcionCalidad? calidad;
    public OpcionCalidad? Calidad { get => calidad; set { if (value != null && Poner(ref calidad, value)) alturaElegida = value.Alto ?? alturaElegida; } }
    /// <summary>Solo si la ha pulsado el usuario: que un vídeo no pase de 240p no significa que se quieran así los demás.</summary>
    int? alturaElegida;
    OpcionFormato? formato;
    public OpcionFormato? Formato { get => formato; set { if (value is null || value == formato) return; Recordar(); formato = value; CambiarFormato(); } }
    OpcionSubtitulo? subtitulo;
    /// <summary>Desde cuándo se graba un directo.</summary>
    public IReadOnlyList<OpcionFormato> Inicios { get; } = [new(Frase("Desde ahora"), false), new(Frase("Desde el principio, si se conserva"), true)];
    OpcionFormato? inicio;
    public OpcionFormato? Inicio { get => inicio ?? Inicios[0]; set { if (value != null) Poner(ref inicio, value); } }
    public bool VerInicios => EnDirecto && Busqueda!.Red.DirectosDesdeElPrincipio;
    public OpcionSubtitulo? Subtitulo { get => subtitulo; set { if (value != null && Poner(ref subtitulo, value)) Avisar(nameof(VerAparte)); } }

    bool subtituloAparte, guardarMiniatura, soloFragmento;
    string desde = "0:00", hasta = "";
    public bool SubtituloAparte { get => subtituloAparte; set => Poner(ref subtituloAparte, value); }
    public bool GuardarMiniatura { get => guardarMiniatura; set => Poner(ref guardarMiniatura, value); }
    public bool SoloFragmento { get => soloFragmento; set { if (Poner(ref soloFragmento, value)) AvisarFragmento(); } }
    public string Desde { get => desde; set { if (Poner(ref desde, value)) AvisarFragmento(); } }
    public string Hasta { get => hasta; set { if (Poner(ref hasta, value)) AvisarFragmento(); } }

    TipoDescarga Clase => tipo?.Tipo ?? TipoDescarga.Video;
    public string TituloCalidad => Clase switch { TipoDescarga.Video => Tr("Calidad disponible"), TipoDescarga.Audio => Tr("Calidad del sonido"), _ => Tr("Qué se guarda") };
    public bool VerFormatos => Formatos.Count > 0 && !EnDirecto;
    public bool VerSubtitulos => !EnDirecto && Clase == TipoDescarga.Video && !Galeria && Subtitulos.Count > 1;
    public bool VerAparte => VerSubtitulos && subtitulo?.Valor != null;
    public bool VerMiniatura => !EnDirecto && Clase != TipoDescarga.Imagen && !Galeria && !Mezcla && A?.TieneImagenes == true;
    public bool VerFragmento => Clase != TipoDescarga.Imagen && !Galeria && A is { Elementos: 1, Segundos: > 0 };
    public string Nota => formato?.Valor is FormatoAudio.Flac or FormatoAudio.Wav ? Tr("Ocupa más, pero no mejora la calidad del original.")
        : Clase == TipoDescarga.Video && Mezcla ? Tr("Se guardan los vídeos y también las fotos.")
        : EnDirecto ? Tr("Se graba en MP4 hasta que lo pares o termine la emisión.") : "";

    public string TextoElegir => A?.TieneVideo == true ? Tr("Elegirlo viendo el vídeo") : Tr("Elegirlo escuchándolo");
    public bool FragmentoBien => ErrorFragmento.Length == 0;
    void AvisarFragmento() { Avisar(nameof(ErrorFragmento)); Avisar(nameof(FragmentoBien)); }

    public string ErrorFragmento
    {
        get
        {
            if (!SoloFragmento || !VerFragmento) return "";
            if (Textos.LeerHora(Desde) is not { } d || Textos.LeerHora(Hasta) is not { } h) return Tr("Escribe las horas como 1:30 o 1:02:03.");
            if (h <= d) return Tr("El final tiene que ir después del inicio.");
            return A!.Segundos is { } s && h.TotalSeconds > s + 1 ? Tr("Dura {0}: el final se pasa.", Textos.Duracion(s)) : "";
        }
    }

    /// <summary>Lo elegido en cada tipo, para no perderlo al pasar de «Vídeo» a «Solo audio» y volver.</summary>
    Opciones recordadas = new();

    void Recordar()
    {
        var o = Opciones();
        recordadas = o.Tipo switch
        {
            TipoDescarga.Audio => recordadas with { Audio = o.Audio, Kbps = o.Audio == FormatoAudio.Mp3 ? o.Kbps : recordadas.Kbps },
            TipoDescarga.Imagen => recordadas with { Foto = o.Foto },
            _ => recordadas with { Video = EnDirecto ? recordadas.Video : o.Video, Alto = alturaElegida ?? recordadas.Alto }
        }
        // Unas fotos solo se pueden bajar como imagen: eso no significa que el siguiente vídeo se quiera así.
        with { Tipo = Tipos.Count(t => t.Disponible) > 1 ? o.Tipo : recordadas.Tipo, GuardarMiniatura = guardarMiniatura };
    }

    /// <summary>Para que el siguiente enlace empiece con lo mismo.</summary>
    public Opciones Preferencias() { Recordar(); return recordadas; }

    void Preparar(Opciones p)
    {
        recordadas = p;
        alturaElegida = null;
        guardarMiniatura = p.GuardarMiniatura;
        var a = A!;
        Tipos = [
            new(TipoDescarga.Video, Frase("Vídeo"), a.TieneVideo),
            new(TipoDescarga.Audio, Frase("Solo audio"), a.TieneAudio && !Galeria && !a.Directo),
            new(TipoDescarga.Imagen, Frase("Imagen"), a.TieneImagenes && !(Galeria && a.TieneVideo) && !a.Directo)];
        Hasta = a.Segundos is { } s ? Textos.Duracion(Math.Floor(s)) : "";
        // Primero los del autor; de los automáticos, los más probables arriba.
        string[] antes = [Actual.Codigo, "en"];
        Subtitulos = [new(Tr("Sin subtítulos"), null), .. a.Subtitulos
            .OrderBy(x => x.Automatico).ThenBy(x => !x.Idioma.EndsWith("-orig"))
            .ThenBy(x => Array.IndexOf(antes, x.Idioma.Split('-')[0]) is >= 0 and var i ? i : 9).ThenBy(Textos.Idioma)
            .Select(x => new OpcionSubtitulo(Textos.Idioma(x), x))];
        subtitulo = Subtitulos[0];
        // Lo último que se usó, si este enlace lo tiene; si no, lo primero que haya.
        tipo = Tipos.FirstOrDefault(t => t.Disponible && t.Tipo == p.Tipo) ?? Tipos.FirstOrDefault(t => t.Disponible) ?? Tipos[0];
        CambiarTipo();
    }

    /// <summary>Vuelve a escribir las opciones en el idioma nuevo, sin perder lo elegido.</summary>
    public void CambiarIdioma()
    {
        if (!SePuede) return;
        var (h, s) = (hasta, subtitulo?.Valor);
        Preparar(Preferencias());
        Hasta = h;
        subtitulo = Subtitulos.FirstOrDefault(x => x.Valor == s) ?? subtitulo;
    }

    /// <summary>Copia a esta ficha lo elegido en otra, en lo que se pueda.</summary>
    public void Aplicar(Opciones p) { if (SePuede) Preparar(p); }

    internal IReadOnlyList<OpcionFormato> FormatosDe(TipoDescarga t) => t switch
    {
        TipoDescarga.Audio => Audios,
        TipoDescarga.Imagen => Fotos,
        _ => [new(Frase("MP4, el más compatible"), FormatoVideo.Mp4), new("MKV", FormatoVideo.Mkv),
              .. A!.HayWebm ? [new OpcionFormato("WEBM", FormatoVideo.Webm)] : Array.Empty<OpcionFormato>(), new("MOV", FormatoVideo.Mov)]
    };

    void CambiarTipo()
    {
        var p = recordadas;
        Formatos = Galeria && Clase != TipoDescarga.Imagen ? [] : FormatosDe(Clase);
        object quiero = Clase switch { TipoDescarga.Audio => p.Audio, TipoDescarga.Imagen => p.Foto, _ => p.Video };
        formato = Formatos.FirstOrDefault(f => f.Valor.Equals(quiero)) ?? Formatos.FirstOrDefault();
        CambiarFormato();
    }

    void CambiarFormato()
    {
        var p = recordadas;
        var a = A!;
        string Peso(double? b) => b is > 0 ? Textos.Tamano(b.Value) : "";
        if (Clase == TipoDescarga.Imagen || Galeria)
        {
            string medidas = a.TamanoImagen is { } t ? $"{t.Ancho} × {t.Alto}" : "";
            Calidades = [a.Elementos > 1 ? a.TieneVideo ? new(Textos.Archivos(a.Elementos), Tr("todos")) : new(Textos.Fotos(a.Elementos), Tr("todas"))
                : new(a.TieneVideo || a.TieneAudio ? Galeria ? Tr("Original") : Tr("Miniatura") : Tr("Foto"), medidas)];
        }
        else if (Clase == TipoDescarga.Audio)
            Calidades = formato?.Valor is FormatoAudio.Mp3
                ? [new(Tr("Máxima"), Peso(a.Segundos * 245 * 125)), .. new[] { 320, 192, 128 }.Select(k => new OpcionCalidad($"{k} kbps", Peso(a.Segundos * k * 125), Kbps: k))]
                : [new(Tr("Original"), formato?.Valor is FormatoAudio.Wav ? Peso(a.Segundos * 176400) : formato?.Valor is FormatoAudio.Flac ? "" : Peso(a.BytesAudio))];
        else
            Calidades = a.Calidades.Count == 0 ? [new(Tr("La mejor"), "")]
                : [.. a.Calidades.Select(c => new OpcionCalidad($"{c.Alto}p" + (c.Fps > 30 ? $" {c.Fps}" : ""), Peso(c.Bytes), c.Alto))];
        calidad = (Clase == TipoDescarga.Audio ? Calidades.FirstOrDefault(c => c.Kbps == p.Kbps)
            : Calidades.FirstOrDefault(c => c.Alto <= (p.Alto ?? int.MaxValue)) ?? Calidades.LastOrDefault(c => c.Alto != null)) ?? Calidades[0];
        Avisar();
    }

    public Opciones Opciones() => new()
    {
        Tipo = Clase,
        Video = EnDirecto ? FormatoVideo.Mp4 : formato?.Valor as FormatoVideo? ?? default,
        Audio = formato?.Valor as FormatoAudio? ?? default,
        Foto = formato?.Valor as FormatoFoto? ?? default,
        Alto = calidad?.Alto,
        Kbps = calidad?.Kbps,
        Subtitulo = VerSubtitulos ? subtitulo?.Valor : null,
        SubtituloDentro = !SubtituloAparte,
        GuardarMiniatura = GuardarMiniatura && VerMiniatura,
        DesdeElPrincipio = VerInicios && Inicio!.Valor is true,
        Fragmento = SoloFragmento && VerFragmento && ErrorFragmento.Length == 0 ? (Textos.LeerHora(Desde)!.Value, Textos.LeerHora(Hasta)!.Value) : null
    };

    /// <summary>Lo que se apunta en el historial: «MP4» y «Vídeo 1080p, 14:32, subtítulos en español».</summary>
    public static (string Formato, string Detalle) Resumir(Busqueda b, Opciones o, IReadOnlyList<string> archivos)
    {
        var a = b.Mejor;
        string ext = System.IO.Path.GetExtension(archivos.OrderBy(f => System.IO.Path.GetExtension(f) is ".jpg" or ".srt" or ".vtt").First()).TrimStart('.').ToUpperInvariant();
        string dura = o.Fragmento is { } g ? Tr("fragmento de {0}", Textos.Duracion((g.Fin - g.Inicio).TotalSeconds)) : a.Segundos is > 0 and { } s ? Textos.Duracion(s) : "";
        if (a.Elementos > 1) return (a.TieneVideo ? Textos.Archivos(a.Elementos) : Textos.Fotos(a.Elementos), Textos.Mayuscula(Textos.Contenido(a)));
        return o.Tipo switch
        {
            TipoDescarga.Audio => (ext, Textos.Unir(Tr("Audio") + (o is { Audio: FormatoAudio.Mp3, Kbps: { } k } ? $" {k} kbps" : ""), dura)),
            TipoDescarga.Imagen => (ext, a.TieneVideo || a.TieneAudio ? Tr("Miniatura") : Tr("Foto")),
            _ => (ext, Textos.Unir((a.Directo ? Tr("Directo") : Tr("Vídeo")) + (o.Alto is { } h ? $" {h}p" : ""), dura, o.Subtitulo is { } t ? Tr("subtítulos en {0}", Textos.EnFrase(Textos.NombreIdioma(t))) : ""))
        };
    }

    /// <summary>Lo que se lee en la cola: «Instagram, vídeo 1080p», «Facebook, 9 fotos», «SoundCloud, MP3».</summary>
    public static string Describir(Busqueda b, Opciones o)
    {
        var a = b.Mejor;
        if (a.Elementos > 1 || a.Motor == "gallery-dl") return Textos.Unir(b.Red.Nombre, Textos.Contenido(a));
        string medida = o.Alto is { } h ? h + "p" : o.Video.ToString().ToUpperInvariant();
        return Textos.Unir(b.Red.Nombre, o.Tipo switch
        {
            TipoDescarga.Audio => o.Audio.ToString().ToUpperInvariant(),
            TipoDescarga.Imagen => a.TieneVideo || a.TieneAudio ? Tr("miniatura") : Tr("foto"),
            _ => a.Directo ? Tr("directo {0}", medida) : Tr("vídeo {0}", medida)
        }, o.Fragmento is { } g ? Tr("de {0} a {1}", Textos.HoraExacta(g.Inicio.TotalSeconds), Textos.HoraExacta(g.Fin.TotalSeconds)) : "");
    }
}
