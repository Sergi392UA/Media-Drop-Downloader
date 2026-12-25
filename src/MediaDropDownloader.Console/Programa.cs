using System.Globalization;
using System.Text;
using MediaDropDownloader.Core;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");

const string Ayuda = """
    Media Drop Downloader, consola de pruebas. No usa ninguna sesión.

      analizar <enlace>                        enseña qué hay en el enlace
      descargar <enlace> [carpeta] [opciones]  descarga (P pausa y continúa, Ctrl+C cancela)
      probar <archivo> [carpeta]               prueba una lista de enlaces, uno por línea
      spotify <enlace> [--solo-leer] [--desde 1] [--cuantas 20] [--guardar archivo.json]
                                               busca las canciones en YouTube Music, sin descargarlas
      repasar <archivo.json>                   vuelve a puntuar lo guardado, sin internet
      crear-clave <privada.pem> <publica.txt>  la pareja de claves con la que se firman las versiones
      firmar <app.zip> <privada.pem> <news.json> [publica.txt]
                                               crea el .sig de una versión y comprueba que la aplicación lo aceptaría

    Opciones de descargar:
      --formato mp4|mkv|webm|mov|mp3|m4a|opus|flac|wav|original|jpg|png   (jpg y png: solo la imagen)
      --alto 720          resolución máxima           --kbps 192          calidad del MP3
      --subtitulos es     idioma (ver «analizar»)     --auto              los automáticos
      --aparte            subtítulos en otro archivo  --miniatura         guarda también la miniatura
      --fragmento 5-12.5  segundos de inicio y fin    --limite 500        KB por segundo
      --pausa 40          pausa al llegar al 40 % y continúa solo (para probar la pausa)
    """;

if (args.Length < 2 || args[0] is not ("analizar" or "descargar" or "probar" or "spotify" or "repasar" or "crear-clave" or "firmar")) { Console.WriteLine(Ayuda); return 2; }

if (args[0] == "crear-clave" && args.Length == 3) return Firma.Crear(args[1], args[2]);
if (args[0] == "firmar" && args.Length is 4 or 5) return Firma.Firmar(args[1], args[2], args[3], args.ElementAtOrDefault(4));
if (args[0] == "repasar") return Spotify.Repasar(args[1]);

using var ctrlC = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; ctrlC.Cancel(); };

Ubicaciones sitio;
try { sitio = Ubicaciones.Buscar(); }
catch (FileNotFoundException e) { Console.WriteLine(e.Message); return 1; }
CarpetaTemporal.LimpiarRestos(sitio.Temporal);
var motores = new Motores(sitio);
if (args[0] == "spotify")
{
    if (Redes.LeerEnlace(args[1]) is not { } lista) { Console.WriteLine("Eso no parece un enlace."); return 2; }
    try { return await Spotify.Leer(motores, lista, args[2..], ctrlC.Token); }
    catch (OperationCanceledException) { Console.WriteLine("\nCancelado."); return 130; }
}
string destino = "descargas";
double? pausaAutomatica = null;
Opciones opciones;
try { opciones = LeerOpciones(args[2..]); }
catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException) { Console.WriteLine("Opción incorrecta.\n\n" + Ayuda); return 2; }
destino = Path.GetFullPath(destino);

try
{
    if (args[0] == "probar") return await Probar(args[1]);
    if (Redes.LeerEnlace(args[1]) is not { } enlace) { Console.WriteLine("Eso no parece un enlace."); return 2; }
    var b = await motores.Buscar(enlace, ctrlC.Token);
    Ensenar(b);
    if (b.Mejor.Fallo != Fallo.Ninguno) return 1;
    return args[0] == "analizar" ? 0 : (await Descargar(b)).Bien ? 0 : 1;
}
catch (OperationCanceledException) { Console.WriteLine("\nCancelado."); return 130; }

Opciones LeerOpciones(string[] a)
{
    var o = new Opciones { Alto = 1080 };
    bool auto = a.Contains("--auto"), aparte = a.Contains("--aparte");
    for (int i = 0; i < a.Length; i++)
        switch (a[i])
        {
            case "--formato":
                string f = a[++i];
                if (Enum.TryParse<FormatoVideo>(f, true, out var v)) o = o with { Video = v };
                else if (Enum.TryParse<FormatoAudio>(f, true, out var s)) o = o with { Tipo = TipoDescarga.Audio, Audio = s };
                else o = o with { Tipo = TipoDescarga.Imagen, Foto = Enum.Parse<FormatoFoto>(f, true) };
                break;
            case "--alto": o = o with { Alto = int.Parse(a[++i]) }; break;
            case "--kbps": o = o with { Kbps = int.Parse(a[++i]) }; break;
            case "--subtitulos": o = o with { Subtitulo = new(a[++i], "", auto), SubtituloDentro = !aparte }; break;
            case "--miniatura": o = o with { GuardarMiniatura = true }; break;
            case "--limite": o = o with { BytesPorSegundo = long.Parse(a[++i]) * 1024 }; break;
            case "--fragmento":
                var t = a[++i].Split('-').Select(x => TimeSpan.FromSeconds(double.Parse(x, CultureInfo.InvariantCulture))).ToArray();
                o = o with { Fragmento = (t[0], t[1]) };
                break;
            case "--pausa": pausaAutomatica = int.Parse(a[++i]) / 100.0; break;
            case "--auto" or "--aparte": break;
            default: destino = a[i].StartsWith("--") ? throw new ArgumentException(a[i]) : a[i]; break;
        }
    return o;
}

async Task<(bool Bien, string Resumen)> Descargar(Busqueda b)
{
    bool reanudada = false;
    using var d = motores.Preparar(b, opciones, Path.Combine(destino, Nombres.Seguro(b.Red.Nombre)));
    while (true)
    {
        Avance? primero = null, ultimo = null;
        using var pausa = CancellationTokenSource.CreateLinkedTokenSource(ctrlC.Token);
        try
        {
            var tarea = d.Continuar(v => { Pintar(v); ultimo = v; primero ??= v; if (v.Fraccion >= pausaAutomatica) pausa.Cancel(); }, pausa.Token);
            while (!Console.IsInputRedirected && !tarea.IsCompleted)
            {
                if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.P) pausa.Cancel();
                await Task.WhenAny(tarea, Task.Delay(100));
            }
            var r = await tarea;
            Console.WriteLine();
            if (reanudada) Console.WriteLine($"  Reanudada desde el {primero?.Fraccion:P0}");
            if (r.Fallo != Fallo.Ninguno)
            {
                var m = Fallos.Explicar(r.Fallo, b.Red.Nombre);
                Console.WriteLine($"  {m.QueHaPasado} {m.QueHacer}\n    {r.Detalle.Replace("\n", "\n    ")}");
                return (false, "Falla al descargar: " + r.Fallo);
            }
            return await ComprobarTodo(r);
        }
        catch (OperationCanceledException) when (!ctrlC.IsCancellationRequested)
        {
            reanudada = true;
            Console.Write($"\n  En pausa al {ultimo?.Fraccion:P0}.");
            if (pausaAutomatica is null) { Console.Write(" Pulsa una tecla para continuar."); Console.ReadKey(true); }
            pausaAutomatica = null;
            Console.WriteLine();
        }
    }
}

async Task<(bool, string)> ComprobarTodo(Descarga r)
{
    bool todo = true;
    var piezas = new List<string>();
    foreach (var f in r.Archivos)
    {
        string ext = Path.GetExtension(f)[1..];
        var (bien, contenido, dura) = ext == "srt" ? (new FileInfo(f).Length > 0, "subtítulos", null) : await motores.Comprobar(f);
        todo &= bien;
        string d = dura is { } s && ext is not ("jpg" or "png") ? $", {s:0.0} s" : "";
        Console.WriteLine($"  {(bien ? "correcto" : "DAÑADO")}  {Path.GetFileName(f)}  ({contenido}{d}, {Tamano(new FileInfo(f).Length)})");
        piezas.Add($"{ext}: {contenido}");
    }
    return (todo, (todo ? "" : "DAÑADO. ") + string.Join("; ", piezas.GroupBy(p => p).Select(g => (g.Count() > 1 ? g.Count() + " × " : "") + g.Key)));
}

async Task<int> Probar(string lista)
{
    var filas = new StringBuilder("| Red | Enlace | Motor | Resultado |\n|---|---|---|---|\n");
    foreach (var linea in File.ReadAllLines(lista).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
    {
        if (Redes.LeerEnlace(linea) is not { } enlace) { Console.WriteLine($"No es un enlace: {linea}"); continue; }
        Console.WriteLine($"\n{enlace}");
        var b = await motores.Buscar(enlace, ctrlC.Token);
        Ensenar(b);
        string resultado = b.Mejor.Fallo == Fallo.Ninguno ? (await Descargar(b)).Resumen : Fallos.Explicar(b.Mejor.Fallo, b.Red.Nombre).QueHaPasado;
        filas.Append($"| {b.Red.Nombre} | {enlace} | {b.Mejor.Motor} | {resultado.Replace("|", "/")} |\n");
        await Task.Delay(TimeSpan.FromSeconds(3), ctrlC.Token); // Sin prisas, para no provocar bloqueos.
    }
    Directory.CreateDirectory(destino);
    string informe = Path.Combine(destino, "resultados.md");
    File.WriteAllText(informe, filas.ToString());
    Console.WriteLine($"\nTabla guardada en {informe}");
    return 0;
}

static void Pintar(Avance v)
{
    if (Console.IsOutputRedirected) return;
    string t = v.Etapa switch
    {
        Etapa.Convirtiendo => "Convirtiendo",
        Etapa.Guardando => "Guardando",
        _ => (v.Fraccion is { } f ? $"{Math.Floor(f * 100)} %" : "Descargando")
            + (v.Queda is { } q ? $". Quedan {q.TotalSeconds:0} s" : "") + (v.BytesPorSegundo is { } b ? $" a {b / 1048576:0.0} MB/s" : "")
    };
    Console.Write("\r  " + t.PadRight(50));
}

static void Ensenar(Busqueda b)
{
    var a = b.Mejor;
    if (a.Fallo != Fallo.Ninguno)
    {
        var m = Fallos.Explicar(a.Fallo, b.Red.Nombre);
        Console.WriteLine($"  {m.QueHaPasado} {m.QueHacer}");
        foreach (var i in b.Intentos) Console.WriteLine($"    [{i.Motor}] {i.Fallo}: {i.Detalle.Replace("\n", "\n    ")}");
        return;
    }
    Console.WriteLine($"  {b.Red.Nombre}, con {a.Motor}\n  {a.Autor ?? "(sin autor)"} - {(a.Titulo ?? "(sin título)").ReplaceLineEndings(" ")}");
    var que = new[] { (a.TieneVideo, "vídeo"), (a.TieneAudio, "audio"), (a.TieneImagenes, "imagen") }.Where(x => x.Item1).Select(x => x.Item2);
    Console.WriteLine($"  {(a.EsLista ? "Lista" : a.Directo ? "En directo" : "Contiene")}{(a.EsLista ? "" : ": " + string.Join(", ", que))}"
        + (a.Elementos > 1 ? $"; {a.Elementos} elementos" : "") + (a.Segundos is { } s ? $"; {TimeSpan.FromSeconds(Math.Round(s))}" : ""));
    if (a.Calidades.Count > 0)
        Console.WriteLine("  " + string.Join(", ", a.Calidades.Select(c => $"{c.Alto}p{(c.Fps > 30 ? c.Fps : "")} ({(c.Bytes is { } n ? Tamano(n) : "?")})")));
    foreach (var g in a.Subtitulos.GroupBy(x => x.Automatico))
        Console.WriteLine($"  Subtítulos {(g.Key ? "automáticos" : "del autor")}: {string.Join(" ", g.Take(15).Select(x => x.Idioma))}{(g.Count() > 15 ? $" y {g.Count() - 15} más" : "")}");
}

static string Tamano(long b) => b < 1024 * 1024 ? $"{b / 1024.0:0} KB" : b < 1L << 30 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";
