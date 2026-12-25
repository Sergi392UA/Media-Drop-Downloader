using System.Diagnostics;
using System.Text;

// Motor simulado: hace lo que le pide el primer argumento, sin tocar la red.
Console.OutputEncoding = new UTF8Encoding(false);
switch (args[0])
{
    case "eco": // Devuelve los argumentos tal y como le han llegado.
        foreach (var a in args.Skip(1)) Console.WriteLine(a);
        return 0;
    case "entorno":
        foreach (var v in new[] { "TEMP", "TMP", "DENO_DIR" }) Console.WriteLine(Environment.GetEnvironmentVariable(v));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cookies.sqlite"), "copia");
        return 0;
    case "colgado": // Abre un hijo, como yt-dlp, y ninguno de los dos termina.
        using (var hijo = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "dormir") { UseShellExecute = false })!)
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "cookies.sqlite"), "copia");
            Console.WriteLine($"{Environment.ProcessId} {hijo.Id} {Path.GetTempPath()}");
            Thread.Sleep(Timeout.Infinite);
        }
        return 0;
    case "dormir":
        Thread.Sleep(Timeout.Infinite);
        return 0;
    default:
        Console.Error.WriteLine("ERROR: orden desconocida");
        return 1;
}
