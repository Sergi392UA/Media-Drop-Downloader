using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>
/// Carpeta nueva y vacía para un solo uso (lección 1). Mientras se usa mantiene abierto un archivo
/// testigo; así, al limpiar, se distinguen los restos de un cierre brusco de lo que otra ventana usa.
/// </summary>
public sealed partial class CarpetaTemporal : IDisposable
{
    const string Prefijo = ".mdd-", PrefijoAntiguo = ".bajatodo-", NombreTestigo = ".en-uso";
    readonly FileStream testigo;

    public string Ruta { get; }

    public CarpetaTemporal(string raiz)
    {
        Ruta = Path.Combine(raiz, Prefijo + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Ruta).Attributes |= FileAttributes.Hidden;
        testigo = new FileStream(Path.Combine(Ruta, NombreTestigo), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    /// <summary>Archivos que ha dejado el motor, por orden de nombre y sin descargas a medias.</summary>
    public IReadOnlyList<string> Archivos() =>
        [.. Directory.EnumerateFiles(Ruta, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != NombreTestigo && !AMedias().IsMatch(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];

    public void Dispose()
    {
        testigo.Dispose();
        Borrar(Ruta);
    }

    /// <summary>Borra lo que quedó de un cierre brusco. Puede contener una copia de las cookies.</summary>
    public static void LimpiarRestos(string raiz)
    {
        if (!Directory.Exists(raiz)) return;
        // El prefijo antiguo es el de cuando la aplicación se llamaba Bajatodo.
        foreach (var d in Directory.EnumerateDirectories(raiz, Prefijo + "*").Concat(Directory.EnumerateDirectories(raiz, PrefijoAntiguo + "*")))
        {
            try
            {
                string t = Path.Combine(d, NombreTestigo);
                if (File.Exists(t)) File.Delete(t); // Falla si alguien la está usando.
                // Sin testigo y recién creada: otra descarga está a punto de ponerlo.
                else if (DateTime.UtcNow - Directory.GetCreationTimeUtc(d) < TimeSpan.FromMinutes(1)) continue;
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            Borrar(d);
        }
    }

    [GeneratedRegex(@"\.(part|ytdl|part-Frag\d+(\.part)?|temp\.\w+)$")] private static partial Regex AMedias();

    static void Borrar(string ruta)
    {
        for (int i = 0; i < 20; i++)
        {
            try { if (Directory.Exists(ruta)) Directory.Delete(ruta, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
        }
    }
}
