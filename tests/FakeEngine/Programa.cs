using System.Diagnostics;
using System.Text;

// Motor simulado: no toca la red. Copiado con el nombre de un motor de verdad se comporta como él, y
// el enlace (https://falso.test/<caso>) decide qué ocurre. Con su propio nombre obedece órdenes sueltas.
Console.OutputEncoding = new UTF8Encoding(false);
string yo = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
if (yo == "ffmpeg") { File.WriteAllText(args[^1], "rehecho:" + string.Concat(args.Where((a, i) => i > 0 && args[i - 1] == "-i").Select(File.ReadAllText))); return 0; }
if (yo is "yt-dlp" or "gallery-dl")
{
    // Varios motores a la vez escriben en el mismo archivo.
    using (var turno = new Mutex(false, "FakeEngine-calls"))
    {
        try { turno.WaitOne(); } catch (AbandonedMutexException) { }
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "llamadas.txt"), yo + "\t" + string.Join('\t', args) + "\n");
        turno.ReleaseMutex();
    }
    // Como los de verdad: lee el archivo de cookies y además escribe en él.
    if (Array.IndexOf(args, "--cookies") is >= 0 and var c)
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "cookies-recibidas.txt"), File.ReadAllText(args[c + 1]));
        File.AppendAllText(args[c + 1], "escrito por el motor");
    }
    // Se queda con la copia de las cookies de Firefox, para que la prueba vea qué ha recibido.
    if (Array.IndexOf(args, "--cookies-from-browser") is >= 0 and var n)
        File.Copy(Path.Combine(args[n + 1][(args[n + 1].IndexOf(':') + 1)..].Replace("::all", ""), args[n + 1].StartsWith("chrome") ? "Cookies" : "cookies.sqlite"), Path.Combine(AppContext.BaseDirectory, "recibida.sqlite"), true);
    if (args.Contains("--print")) return Musica(Uri.UnescapeDataString(args[^1]));
    if (args[^1].Contains("youtube.com/watch?v=") && args.Contains("-J") && !args[^1].EndsWith("privada"))
    {
        Console.WriteLine($$"""{"title":"Título del vídeo","uploader":"Un canal","extractor_key":"Youtube","id":"{{args[^1].Split("v=")[1]}}","duration":200,"formats":[{"vcodec":"none","acodec":"mp4a","filesize":1000}]}""");
        return 0;
    }
    if (args[^1].Contains("youtube.com/watch?v=")) return YtDlp(args[^1].EndsWith("privada") ? "privado" : "ok");
    string caso = new Uri(args[^1]).AbsolutePath.Trim('/').Split('/')[0];
    return yo == "yt-dlp" ? YtDlp(caso) : GalleryDl(caso);
}
switch (args[0])
{
    case "eco": // Devuelve los argumentos tal y como le han llegado.
        foreach (var a in args.Skip(1)) Console.WriteLine(a);
        return 0;
    case "entorno":
        foreach (var v in new[] { "TEMP", "TMP", "DENO_DIR" }) Console.WriteLine(Environment.GetEnvironmentVariable(v));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cookies.sqlite"), "copia");
        return 0;
    case "colgado":
        return Colgarse();
    case "dormir":
        Thread.Sleep(Timeout.Infinite);
        return 0;
    default:
        return Error("orden desconocida");
}

// Buscar canciones: el catálogo da título e identificador, y la duración sale al pedir los detalles.
int Musica(string que)
{
    void Linea(string id, string titulo, string canal, int? segundos, string? artista = null, string? album = null) => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
        { ["id"] = id, ["title"] = titulo, ["channel"] = canal, ["duration"] = segundos, ["artists"] = artista is null ? null : new[] { artista }, ["album"] = album, ["release_year"] = album is null ? null : 2003 }));
    if (que.Contains("Demasiadas")) return Error("HTTP Error 429: Too Many Requests");
    if (que.Contains("Retirada") && que.Contains("music.")) return Error("[youtube] aaa: Video unavailable");
    if (que.Contains("watch?v=buena")) Linea("buena", "Canción", "Autora", 200, "Autora", "Disco");
    else if (que.Contains("watch?v=otra")) Linea("otra", "Otra cosa", "Nadie", 90, "Nadie");
    else if (que.StartsWith("ytsearch") && que.Contains("Dudosa")) { Linea("duda", "Autora - Dudosa (Live)", "Autora", 229); Linea("letra", "Autora - Dudosa (Lyrics)", "Letras", 200); }
    else if (que.StartsWith("ytsearch") && que.Contains("Privada")) Linea("privada", "Autora - Privada", "Autora", 200);
    else if (que.StartsWith("ytsearch")) { if (!que.Contains("Inexistente")) Linea("video", que.Contains("Retirada") ? "Autora - Retirada" : "Autora - Rara", "Autora", 201); }
    else if (que.Contains("Canción")) { Linea("otra", "Otra cosa", "", null); Linea("buena", "Canción", "", null); }
    else Linea("otra", "Otra cosa", "", null);
    return 0;
}

int Error(string texto) { Console.Error.WriteLine("ERROR: " + texto); return 1; }

int Colgarse() // Abre un hijo, como yt-dlp, y ninguno de los dos termina.
{
    using var hijo = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "FakeEngine.exe"), "dormir") { UseShellExecute = false })!;
    File.WriteAllText(Path.Combine(Path.GetTempPath(), "cookies.sqlite"), "copia");
    Console.WriteLine($"{Environment.ProcessId} {hijo.Id} {Path.GetTempPath()}");
    Thread.Sleep(Timeout.Infinite);
    return 0;
}

bool FaltaSesion(string caso) => caso == "caducada" || caso == "sesion" && !args.Contains("--cookies") && !args.Contains("--cookies-from-browser")
    || caso == "sesion-tarde" && !args.Contains("-J") && !args.Contains("--cookies-from-browser");

// El tramo pedido con «-I 31:60» o «--post-range 31:60».
(int De, int A) Tramo(string opcion, int total)
{
    if (Array.IndexOf(args, opcion) is not (>= 0 and var i)) return (1, total);
    // Como los de verdad: gallery-dl no incluye el último si se escribe con dos puntos.
    var p = args[i + 1].Split(':', '-');
    if (opcion != "-I" && args[i + 1].Contains(':')) p[1] = (int.Parse(p[1]) - 1).ToString();
    return (int.Parse(p[0]), Math.Min(total, int.Parse(p[1])));
}

string Entradas(int total, string caso)
{
    var (de, a) = Tramo("-I", total);
    return string.Join(",", Enumerable.Range(de, Math.Max(0, a - de + 1)).Select(n => $$"""
        {"_type":"url","ie_key":"{{(n == 5 ? "FalsoPlaylist" : "Falso")}}","id":"{{n}}","url":"https://falso.test/{{caso}}/{{n}}","title":"Número {{n}}","duration":{{n}},"timestamp":{{1798000000L - n * 86400L}},"live_status":{{(n == 3 ? "\"is_live\"" : n == 4 ? "\"is_upcoming\"" : "null")}}}
        """.Trim()));
}

int YtDlp(string caso)
{
    if (args.Contains("-J") && caso is "lista" or "lista429" or "listarota")
    {
        Console.WriteLine($$"""{"_type":"playlist","title":"Mi lista","uploader":"Autora","playlist_count":45,"entries":[{{Entradas(45, caso == "lista" ? "ok" : caso == "listarota" ? "privado" : "429")}}]}""");
        return 0;
    }
    if (args.Contains("-J") && caso == "canal")
    {
        Console.WriteLine($$"""{"_type":"playlist","title":"Canal","entries":[{"_type":"playlist","title":"Canal - Videos","webpage_url":"https://falso.test/lista","entries":[{{Entradas(45, "ok")}}]},{"_type":"playlist","title":"Canal - Live","webpage_url":"https://falso.test/corta","entries":[]}]}""");
        return 0;
    }
    if (args.Contains("-J") && caso == "corta") { Console.WriteLine($$"""{"_type":"playlist","title":"Canal - Live","entries":[{{Entradas(3, "ok")}}]}"""); return 0; }
    if (args.Contains("-J") && caso == "perfil") return Error("Unsupported URL: https://falso.test/perfil");
    if (args.Contains("-J") && caso == "directo") { Console.WriteLine("""{"title":"Emisión","is_live":true,"formats":[{"vcodec":"avc1","acodec":"mp4a","height":480,"width":854}]}"""); return 0; }
    if (caso == "directo")
    {
        // Un directo no termina solo: deja el vídeo a medias y sigue hasta que lo maten.
        string d = args[Array.IndexOf(args, "-P") + 1];
        if (args.Contains("--live-from-start")) { File.WriteAllText(Path.Combine(d, "0.f1.mp4.part"), "imagen"); File.WriteAllText(Path.Combine(d, "0.f2.mp4.part"), "+sonido"); File.WriteAllText(Path.Combine(d, "0.f2.mp4.part-Frag7"), "x"); }
        else File.WriteAllText(Path.Combine(d, "0.mp4"), "grabado");
        return Colgarse();
    }
    if (FaltaSesion(caso)) return Error("[x] 1: Login required. Use --cookies, --cookies-from-browser");
    if (args.Contains("-J"))
    {
        switch (caso)
        {
            case "sin-cuenta": return Error("Unsupported URL: https://falso.test/sin-cuenta");
            case "privado": return Error("[x] 1: Private video. Sign in if you've been granted access to this video");
            case "429": return Error("HTTP Error 429: Too Many Requests");
            case "fotos": return Error("[x] 1: No video could be found in this post");
            case "nada": return Error("Unsupported URL: https://falso.test/nada");
        }
        if (caso == "bajo") { Console.WriteLine("""{"title":"Bajo","duration":10,"formats":[{"vcodec":"avc1","acodec":"mp4a","height":240,"width":320}]}"""); return 0; }
        Console.WriteLine("""{"title":"Título ñ 🍞: ¿qué?","uploader":"CON","duration":10,"formats":[{"vcodec":"avc1","acodec":"mp4a","height":720,"width":1280,"filesize":1000}]}""");
        return 0;
    }
    string carpeta = args[Array.IndexOf(args, "-P") + 1], final = Path.Combine(carpeta, args.Contains("-x") ? "0.mp3" : "0.mp4"), medias = final + ".part";
    // Rechaza la dirección del archivo: la primera vez o siempre.
    if (caso is "rechazo" or "rechazado")
    {
        string marca = Path.Combine(carpeta, "0.f1.mp4.part");
        if (caso == "rechazado" || !File.Exists(marca)) { File.WriteAllText(marca, "x"); return Error("unable to download video data: HTTP Error 403: Forbidden"); }
        File.Delete(marca);
    }
    if (caso == "lento")
    {
        // La primera vez se queda a medias; si encuentra lo que dejó, lo termina.
        if (!File.Exists(medias))
        {
            File.WriteAllText(medias, "mitad");
            Console.WriteLine("@P|50|100|1|1|avc1|mp4a|mp4");
            return Colgarse();
        }
        File.WriteAllText(final, File.ReadAllText(medias) + "+resto");
        File.Delete(medias);
        return 0;
    }
    // Así falla yt-dlp de verdad: si ve un archivo anterior, lo da por bueno.
    if (Directory.EnumerateFiles(carpeta).Any(f => Path.GetFileName(f) != ".en-uso")) return Error("la carpeta no estaba vacía");
    File.WriteAllText(final, "vídeo");
    if (caso == "completo") { File.WriteAllText(Path.Combine(carpeta, "0.es.srt"), "s"); File.WriteAllText(Path.Combine(carpeta, "0.jpg"), "m"); }
    return 0;
}

int GalleryDl(string caso)
{
    if (FaltaSesion(caso)) { Console.Error.WriteLine("[x][error] AuthRequired: authenticated cookies needed"); return 16; }
    if (caso == "nada") { Console.Error.WriteLine("[gallery-dl][error] Unsupported URL 'https://falso.test/nada'"); return 64; }
    if (caso == "sin-cuenta") { Console.WriteLine("""[[-1,{"error":"NotFoundError","message":"Requested user could not be found"}]]"""); return 0; }
    if (args.Contains("-j") && caso == "perfil") { Console.WriteLine("""[[6,"https://falso.test/publicaciones",{"category":"falso"}]]"""); return 0; }
    if (args.Contains("-j") && caso == "publicaciones")
    {
        var (de, a) = Tramo("--post-range", 40);
        Console.WriteLine("[" + string.Join(",", Enumerable.Range(de, a - de + 1).Select(n =>
            $$"""[2,{"category":"falso"}],[3,"https://falso.test/f{{n}}.jpg",{"category":"falso","user":"Autora","caption":"Foto {{n}}","extension":"jpg","date":"2026-12-{{1 + n % 28:00}} 10:00:00"}]""")) + "]");
        return 0;
    }
    if (args.Contains("-j")) { Console.WriteLine("""[[3,"https://falso.test/a.jpg",{"title":"Fotos","extension":"jpg"}],[3,"https://falso.test/b.jpg",{"title":"Fotos","extension":"jpg"}]]"""); return 0; }
    string carpeta = args[Array.IndexOf(args, "-D") + 1];
    File.WriteAllText(Path.Combine(carpeta, "00001_a.b.jpg"), "1");
    File.WriteAllText(Path.Combine(carpeta, "00002_c.jpg"), "2");
    return 0;
}
