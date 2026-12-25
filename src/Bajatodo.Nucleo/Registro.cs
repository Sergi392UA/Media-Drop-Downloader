namespace Bajatodo.Nucleo;

/// <summary>Anota los fallos en datos/registro, sin cookies, sin enlaces y sin el nombre del usuario. Guarda dos meses.</summary>
public sealed class Registro(Ubicaciones sitio)
{
    readonly string carpeta = Path.Combine(sitio.Datos, "registro");
    readonly Lock cerrojo = new();

    public void Anotar(string que, string detalle)
    {
        lock (cerrojo)
            try
            {
                Directory.CreateDirectory(carpeta);
                foreach (var f in Directory.EnumerateFiles(carpeta, "*.txt").OrderDescending().Skip(2).ToArray()) File.Delete(f);
                File.AppendAllText(Path.Combine(carpeta, $"{DateTime.Now:yyyy-MM}.txt"),
                    $"{DateTime.Now:dd-MM-yyyy HH:mm:ss}  {Fallos.Limpiar(que)}\n{Fallos.Limpiar(detalle).Trim()}\n\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Un registro no debe parar nada.
    }
}
