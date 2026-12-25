using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>Puerta de entrada del núcleo: busca un enlace y prepara su descarga.</summary>
public sealed class Motores(Ubicaciones sitio, FrenoRedes? freno = null)
{
    static readonly TimeSpan LimiteAnalisis = TimeSpan.FromMinutes(2);

    internal Ejecutor Ejecutor { get; } = new(sitio.Temporal);
    public Task Cerrar() => Ejecutor.Cerrar();
    internal Argumentos Argumentos { get; } = new(sitio);
    internal FrenoRedes Freno { get; } = freno ?? new();
    internal Ubicaciones Sitio => sitio;
    /// <summary>Solo en las pruebas, para no salir a internet.</summary>
    internal HttpMessageHandler? RedDePrueba { get; set; }

    /// <summary>
    /// Prueba los motores de esa red en orden. Pasa al siguiente si uno no entiende el enlace, no encuentra
    /// nada o pide sesión; no insiste si la causa es definitiva (borrado, privado, sin conexión...).
    /// Sin <paramref name="sesion"/> no se envía ninguna cookie.
    /// </summary>
    public async Task<Busqueda> Buscar(Uri enlace, CancellationToken cancelar = default, Sesion? sesion = null)
    {
        var red = Redes.Identificar(enlace);
        if (Freno.Queda(red.Nombre) != null) return new(enlace, red, new("", Fallo.DemasiadasPeticiones, ""), []);
        var intentos = new List<Analisis>();
        foreach (var m in sesion is null ? red.Motores : red.MotoresConSesion ?? red.Motores)
        {
            var a = await Analizar(m, enlace, cancelar, sesion);
            intentos.Add(a);
            Freno.Anotar(red.Nombre, a.Fallo);
            if (a.Fallo is not (Fallo.NoCompatible or Fallo.SinContenido or Fallo.RequiereSesion or Fallo.Desconocido))
                return new(enlace, red, a, intentos) { Sesion = sesion };
        }
        // Todos han fallado: se enseña el motivo más útil, no el del último.
        Fallo[] utiles = [Fallo.RequiereSesion, Fallo.Desconocido, Fallo.SinContenido, Fallo.NoCompatible];
        return new(enlace, red, intentos.OrderBy(a => Array.IndexOf(utiles, a.Fallo)).First(), intentos) { Sesion = sesion };
    }

    public async Task<Analisis> Analizar(string motor, Uri enlace, CancellationToken cancelar = default, Sesion? sesion = null, int desde = 1, bool porArchivos = false, int salto = 0)
    {
        if (motor == LectorSpotify.Motor) return await LectorSpotify.Analizar(enlace, cancelar, RedDePrueba);
        if (motor == LectorReddit.Motor)
        {
            var publico = await LectorReddit.Analizar(enlace, cancelar);
            if (publico.Video is null) return publico;
            // El vídeo lo examina y lo baja yt-dlp; de Reddit salen el título y el autor.
            var v = await Analizar(Argumentos.YtDlp, publico.Video, cancelar);
            return v with { Motor = motor, Video = publico.Video, Titulo = publico.Titulo, Autor = publico.Autor, Clave = null };
        }
        var a = LectorAnalisis.Leer(motor, await Lanzar(motor, Argumentos.Analizar(motor, enlace, desde, porArchivos), Redes.Identificar(enlace), sesion,
            limite: LimiteAnalisis, cancelar: cancelar), desde);
        // gallery-dl contesta a un perfil con la dirección de sus publicaciones: se sigue, como mucho dos veces.
        if (motor == Argumentos.GalleryDl && salto < 2 && a.Contenido is [{ Clase: ClaseElemento.Lista, Enlace: { } otra }] && otra != enlace)
            return await Analizar(motor, otra, cancelar, sesion, desde, porArchivos, salto + 1) is var b ? b with { Fuente = b.Fuente ?? otra } : a;
        // Instagram dice que la cuenta no existe a quien no ha iniciado sesión.
        if (sesion is null && a.Fallo == Fallo.Eliminado && a.Detalle.Contains("user could not be found")) return a with { Fallo = Fallo.RequiereSesion };
        return a;
    }

    /// <summary>Las publicaciones siguientes de una lista ya buscada.</summary>
    public async Task<Analisis> Pagina(Busqueda b, int desde, CancellationToken cancelar = default)
    {
        if (Freno.Queda(b.Red.Nombre) != null) return new(b.Mejor.Motor, Fallo.DemasiadasPeticiones, "");
        await Freno.Turno(b.Red.Nombre, cancelar);
        var a = await Analizar(b.Mejor.Motor, b.Mejor.Fuente ?? b.Enlace, cancelar, b.Sesion, desde, b.Mejor.PorArchivos);
        Freno.Anotar(b.Red.Nombre, a.Fallo);
        return a;
    }

    /// <summary>Abre una publicación elegida en una lista, dejando una pausa para no agobiar a la red.</summary>
    internal async Task<Busqueda> Abrir(Busqueda b, CancellationToken cancelar)
    {
        await Freno.Turno(b.Red.Nombre, cancelar);
        var r = await Buscar(b.Enlace, cancelar, b.Sesion);
        return r with { Mejor = r.Mejor with { Titulo = r.Mejor.Titulo ?? b.Mejor.Titulo, Autor = r.Mejor.Autor ?? b.Mejor.Autor, Publicado = r.Mejor.Publicado ?? b.Mejor.Publicado } };
    }

    /// <summary>Lanza un motor de descarga, con la sesión del usuario si se ha pedido. La copia de las cookies se borra al terminar.</summary>
    internal async Task<Salida> Lanzar(string motor, IReadOnlyList<string> argumentos, Red red, Sesion? sesion,
        TimeSpan? limite = null, Action<string>? alLeer = null, CancellationToken cancelar = default)
    {
        if (sesion is null) return await Ejecutor.Lanzar(Programa(motor), argumentos, limite: limite, alLeer: alLeer, cancelar: cancelar);
        using var tmp = new CarpetaTemporal(sitio.Temporal);
        IReadOnlyList<string> suyas;
        try { suyas = sesion.Argumentos(motor, red, tmp.Ruta); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(-1, "", "ERROR: no se han podido leer las cookies: " + e.Message); }
        return await Ejecutor.Lanzar(Programa(motor), [.. suyas, .. argumentos], limite: limite, alLeer: alLeer, cancelar: cancelar);
    }

    /// <summary>
    /// Baja archivos con yt-dlp. Si la red rechaza la dirección que acaba de dar, se pide otra vez lo mismo, tras una pausa y una
    /// sola vez: si vuelve a decir que no, es que no.
    /// </summary>
    internal async Task<Salida> Bajar(string motor, IReadOnlyList<string> argumentos, Busqueda b, Action<string> alLeer, CancellationToken cancelar)
    {
        var s = await Lanzar(motor, argumentos, b.Red, b.Sesion, alLeer: alLeer, cancelar: cancelar);
        if (s.Codigo == 0 || motor == Argumentos.GalleryDl || !Fallos.DireccionRechazada(s.Errores)) return s;
        await Task.Delay(Freno.Pausa, cancelar);
        return await Lanzar(motor, argumentos, b.Red, b.Sesion, alLeer: alLeer, cancelar: cancelar);
    }

    internal string Programa(string motor) => sitio.Motor(motor == Argumentos.GalleryDl ? motor : Argumentos.YtDlp);

    public DescargaActiva Preparar(Busqueda b, Opciones o, string destino) => new(this, b, o, destino);

    /// <summary>Decodifica el archivo entero con FFmpeg. Devuelve qué contiene y si se reproduce sin errores.</summary>
    public async Task<(bool Bien, string Contenido, double? Segundos)> Comprobar(string archivo)
    {
        var s = await Ejecutor.Lanzar(sitio.Motor("ffprobe"),
            ["-v", "error", "-show_entries", "stream=codec_name,width,height:format=duration", "-of", "json", "-i", archivo]);
        if (s.Codigo != 0) return (false, "ilegible", null);
        using var doc = JsonDocument.Parse(s.Texto);
        string contenido = string.Join(" + ", doc.RootElement.GetProperty("streams").EnumerateArray().Select(p =>
            LectorAnalisis.Texto(p, "codec_name") + (LectorAnalisis.Numero(p, "width") is { } w ? $" {w}×{LectorAnalisis.Numero(p, "height")}" : "")));
        double? dura = double.TryParse(LectorAnalisis.Texto(doc.RootElement.GetProperty("format"), "duration"),
            System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : null;
        var d = await Ejecutor.Lanzar(sitio.Motor("ffmpeg"),
            ["-nostdin", "-v", "error", "-xerror", "-i", archivo, "-f", "null", "-"], limite: TimeSpan.FromMinutes(10));
        return (d.Codigo == 0 && contenido.Length > 0, contenido, dura);
    }
}
