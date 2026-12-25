namespace Bajatodo.Nucleo;

/// <summary>Dónde están los motores y los datos. Todo cuelga de la carpeta del programa.</summary>
public sealed record Ubicaciones(string Motores, string Datos)
{
    /// <summary>La carpeta del programa, de la que cuelgan las rutas relativas.</summary>
    public string Programa => Path.GetDirectoryName(Path.GetFullPath(Datos))!;
    public string Temporal => Path.Combine(Datos, "tmp");
    public string Motor(string nombre) => Path.Combine(Motores, nombre + ".exe");

    public static Ubicaciones Buscar()
    {
        string aqui = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(aqui, "bin", "yt-dlp.exe")))
            return new(Path.Combine(aqui, "bin"), Path.Combine(aqui, "datos"));
        // Durante el desarrollo los motores están en motores/bin, en la raíz del repositorio.
        for (var d = new DirectoryInfo(aqui); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "motores", "bin", "yt-dlp.exe")))
                return new(Path.Combine(d.FullName, "motores", "bin"), Path.Combine(d.FullName, "datos"));
        throw new FileNotFoundException("Falta la carpeta «bin» con los motores de descarga.");
    }
}
