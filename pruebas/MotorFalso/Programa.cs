using System.Diagnostics;
using System.Text;

// Motor simulado: no toca la red. Copiado con el nombre de un motor de verdad se comporta como él, y
// el enlace (https://falso.test/<caso>) decide qué ocurre. Con su propio nombre obedece órdenes sueltas.
Console.OutputEncoding = new UTF8Encoding(false);
string yo = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
if (yo is "yt-dlp" or "gallery-dl")
{
    // Varios motores a la vez escriben en el mismo archivo.
    using (var turno = new Mutex(false, "MotorFalso-llamadas"))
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
        File.Copy(Path.Combine(args[n + 1][(args[n + 1].IndexOf(':') + 1)..].Replace("::all", ""), "cookies.sqlite"), Path.Combine(AppContext.BaseDirectory, "recibida.sqlite"), true);
    string caso = new Uri(args[^1]).AbsolutePath.Trim('/');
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

int Error(string texto) { Console.Error.WriteLine("ERROR: " + texto); return 1; }

int Colgarse() // Abre un hijo, como yt-dlp, y ninguno de los dos termina.
{
    using var hijo = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "MotorFalso.exe"), "dormir") { UseShellExecute = false })!;
    File.WriteAllText(Path.Combine(Path.GetTempPath(), "cookies.sqlite"), "copia");
    Console.WriteLine($"{Environment.ProcessId} {hijo.Id} {Path.GetTempPath()}");
    Thread.Sleep(Timeout.Infinite);
    return 0;
}

bool FaltaSesion(string caso) => caso == "caducada" || caso == "sesion" && !args.Contains("--cookies") && !args.Contains("--cookies-from-browser")
    || caso == "sesion-tarde" && !args.Contains("-J") && !args.Contains("--cookies-from-browser");

int YtDlp(string caso)
{
    if (FaltaSesion(caso)) return Error("[x] 1: Login required. Use --cookies, --cookies-from-browser");
    if (args.Contains("-J"))
    {
        switch (caso)
        {
            case "privado": return Error("[x] 1: Private video. Sign in if you've been granted access to this video");
            case "429": return Error("HTTP Error 429: Too Many Requests");
            case "fotos": return Error("[x] 1: No video could be found in this post");
            case "nada": return Error("Unsupported URL: https://falso.test/nada");
        }
        if (caso == "bajo") { Console.WriteLine("""{"title":"Bajo","duration":10,"formats":[{"vcodec":"avc1","acodec":"mp4a","height":240,"width":320}]}"""); return 0; }
        Console.WriteLine("""{"title":"Título ñ 🍞: ¿qué?","uploader":"CON","duration":10,"formats":[{"vcodec":"avc1","acodec":"mp4a","height":720,"width":1280,"filesize":1000}]}""");
        return 0;
    }
    string carpeta = args[Array.IndexOf(args, "-P") + 1], final = Path.Combine(carpeta, "0.mp4"), medias = final + ".part";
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
    if (args.Contains("-j")) { Console.WriteLine("""[[3,"https://falso.test/a.jpg",{"title":"Fotos","extension":"jpg"}],[3,"https://falso.test/b.jpg",{"title":"Fotos","extension":"jpg"}]]"""); return 0; }
    string carpeta = args[Array.IndexOf(args, "-D") + 1];
    File.WriteAllText(Path.Combine(carpeta, "00001_a.b.jpg"), "1");
    File.WriteAllText(Path.Combine(carpeta, "00002_c.jpg"), "2");
    return 0;
}
