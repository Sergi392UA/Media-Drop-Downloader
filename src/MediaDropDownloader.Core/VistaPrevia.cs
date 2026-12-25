using System.Globalization;
using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>
/// Una copia pequeña de un vídeo o de un audio, para elegir un fragmento viéndolo. Vive en data/tmp y se borra al soltarla.
/// Las imágenes y el sonido los saca FFmpeg: WPF necesita el Reproductor de Windows Media, y hay Windows que no lo traen.
/// </summary>
public sealed class VistaPrevia : IDisposable
{
    /// <summary>Todas las imágenes salen de este tamaño, con el fondo transparente si el vídeo tiene otra forma.</summary>
    public const int Ancho = 640, Alto = 360, Bytes = Ancho * Alto * 4, PorSegundo = 25;
    /// <summary>Sonido en 16 bits y dos canales.</summary>
    public const int Muestras = 44100, BytesDeSonido = Muestras * 4;
    /// <summary>Cuántas imágenes hay en la tira que va debajo de la línea de tiempo.</summary>
    public const int EnLaTira = 12;

    static readonly string Encajar = $"scale=iw*sar:ih,scale={Ancho}:{Alto}:force_original_aspect_ratio=decrease,setsar=1,pad={Ancho}:{Alto}:(ow-iw)/2:(oh-ih)/2:color=black@0,format=bgra";

    readonly Motores motores;
    readonly CarpetaTemporal carpeta;
    readonly CancellationTokenSource fin = new();
    readonly string archivo;

    public double Segundos { get; }
    public bool HayImagen { get; }
    public bool HaySonido { get; }

    VistaPrevia(Motores motores, CarpetaTemporal carpeta, string archivo, double segundos, bool imagen, bool sonido) =>
        (this.motores, this.carpeta, this.archivo, Segundos, HayImagen, HaySonido) = (motores, carpeta, archivo, segundos, imagen, sonido);

    /// <summary>Cuanto más dura, más pequeña: así la de una hora no tarda mucho más que la de diez minutos.</summary>
    internal static int AltoPara(double segundos) => segundos <= 20 * 60 ? 360 : segundos <= 60 * 60 ? 240 : 144;

    public static async Task<(VistaPrevia? Vista, Fallo Fallo, string Detalle)> Preparar(Motores m, Busqueda b, long? bytesPorSegundo = null,
        Action<double?>? alAvanzar = null, CancellationToken cancelar = default)
    {
        var a = b.Mejor;
        if (m.Freno.Queda(b.Red.Nombre) != null) return (null, Fallo.DemasiadasPeticiones, "");
        CarpetaTemporal? tmp = null;
        try
        {
            tmp = new CarpetaTemporal(m.Sitio.Temporal);
            var s = await m.Bajar(Argumentos.YtDlp, m.Argumentos.VistaPrevia(a, a.Fuente ?? b.Enlace, a.TieneVideo ? AltoPara(a.Segundos ?? 0) : null, bytesPorSegundo, tmp.Ruta), b,
                l => { if (LectorAvance.Leer(l) is { } v) alAvanzar?.Invoke(v.Fraccion); }, cancelar);
            var fallo = s.Codigo == 0 ? Fallo.Ninguno : Fallos.Clasificar(s.Errores);
            m.Freno.Anotar(b.Red.Nombre, fallo);
            if (fallo != Fallo.Ninguno) return (null, fallo, Fallos.Limpiar(s.Errores.Trim()));
            if (await Abrir(m, tmp) is not { } v) return (null, Fallo.SinContenido, Fallos.Limpiar(s.Errores.Trim()));
            tmp = null; // Ahora la borra la vista previa.
            return (v, Fallo.Ninguno, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, Fallo.SinPermiso, Fallos.Limpiar(e.Message)); }
        finally { tmp?.Dispose(); }
    }

    /// <summary>Mira qué hay en la copia que se ha dejado en la carpeta. Null si no se puede leer.</summary>
    internal static async Task<VistaPrevia?> Abrir(Motores m, CarpetaTemporal carpeta)
    {
        if (carpeta.Archivos().FirstOrDefault() is not { } archivo) return null;
        var s = await m.Ejecutor.Lanzar(m.Sitio.Motor("ffprobe"), ["-v", "error", "-show_entries", "stream=codec_type:format=duration", "-of", "json", "-i", archivo], limite: TimeSpan.FromSeconds(20));
        if (s.Codigo != 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(s.Texto);
            var tipos = doc.RootElement.GetProperty("streams").EnumerateArray().Select(p => LectorAnalisis.Texto(p, "codec_type")).ToArray();
            double dura = double.TryParse(LectorAnalisis.Texto(doc.RootElement.GetProperty("format"), "duration"), CultureInfo.InvariantCulture, out var x) ? x : 0;
            return tipos.Length == 0 || dura <= 0 ? null : new(m, carpeta, archivo, dura, tipos.Contains("video"), tipos.Contains("audio"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException) { return null; }
    }

    static string N(double x) => Math.Max(0, x).ToString("0.###", CultureInfo.InvariantCulture);

    async Task<Salida> Ffmpeg(IEnumerable<string> argumentos, Func<Stream, CancellationToken, Task> leer, CancellationToken cancelar)
    {
        using var t = CancellationTokenSource.CreateLinkedTokenSource(cancelar, fin.Token);
        return await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"), ["-nostdin", "-v", "error", .. argumentos], enBruto: s => leer(s, t.Token), cancelar: t.Token);
    }

    /// <summary>La imagen que hay en ese segundo, en BGRA. Null si no la hay.</summary>
    public async Task<byte[]?> Imagen(double segundo, CancellationToken cancelar = default)
    {
        byte[]? r = null;
        // La última imagen empieza un poco antes de que acabe el vídeo.
        await Ffmpeg(["-ss", N(Math.Min(segundo, Segundos - 0.2)), "-i", archivo, "-an", "-frames:v", "1", "-vf", Encajar, "-f", "rawvideo", "-"], async (s, t) =>
        {
            var b = new byte[Bytes];
            if (await s.ReadAtLeastAsync(b, Bytes, false, t) == Bytes) r = b;
        }, cancelar);
        return r;
    }

    /// <summary>Da las imágenes una detrás de otra, 25 por segundo, desde donde se diga. Quien las recibe manda en la velocidad.</summary>
    /// <param name="pedir">De dónde se coge un hueco de memoria para la siguiente.</param>
    public Task Imagenes(double desde, Func<byte[]> pedir, Func<byte[], CancellationToken, ValueTask> dar, CancellationToken cancelar) =>
        Ffmpeg(["-ss", N(desde), "-i", archivo, "-an", "-vf", $"fps={PorSegundo},{Encajar}", "-f", "rawvideo", "-"], async (s, t) =>
        {
            while (true)
            {
                var b = pedir();
                if (await s.ReadAtLeastAsync(b.AsMemory(0, Bytes), Bytes, false, t) < Bytes) return;
                await dar(b, t);
            }
        }, cancelar);

    /// <summary>El sonido, desde donde se diga.</summary>
    public Task Sonido(double desde, Func<Stream, CancellationToken, Task> leer, CancellationToken cancelar) =>
        Ffmpeg(["-ss", N(desde), "-i", archivo, "-vn", "-ac", "2", "-ar", Muestras.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-"], leer, cancelar);

    /// <summary>Un PNG alargado: doce imágenes repartidas por el vídeo o, si solo hay sonido, el dibujo de sus ondas en blanco.</summary>
    public async Task<byte[]?> Tira(CancellationToken cancelar = default)
    {
        string[] que = HayImagen
            ? [.. Enumerable.Range(0, EnLaTira).SelectMany(i => new[] { "-ss", N(Segundos * (i + 0.5) / EnLaTira), "-i", archivo }), "-filter_complex",
               string.Concat(Enumerable.Range(0, EnLaTira).Select(i => $"[{i}:v]trim=end_frame=1,scale=iw*sar:ih,scale=160:112:force_original_aspect_ratio=increase,crop=160:112,setsar=1,format=rgb24[v{i}];"))
               + string.Concat(Enumerable.Range(0, EnLaTira).Select(i => $"[v{i}]")) + $"hstack={EnLaTira}"]
            : ["-i", archivo, "-filter_complex", "aformat=channel_layouts=mono,showwavespic=s=1200x112:colors=white"];
        using var m = new MemoryStream();
        var s = await Ffmpeg([.. que, "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", "-"], (x, t) => x.CopyToAsync(m, t), cancelar);
        return m.Length > 0 ? m.ToArray() : null;
    }

    public void Dispose()
    {
        if (fin.IsCancellationRequested) return;
        fin.Cancel();
        // FFmpeg puede tardar un instante en soltar el archivo, y borrar la carpeta espera por él.
        Borrada = Task.Run(carpeta.Dispose);
    }
    /// <summary>Para esperar, al cerrar la aplicación, a que no quede nada en data/tmp.</summary>
    public Task Borrada { get; private set; } = Task.CompletedTask;
}
