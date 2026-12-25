namespace Bajatodo.Nucleo;

/// <summary>Dónde están los motores y los datos. Todo cuelga de la carpeta del programa.</summary>
public sealed record Ubicaciones(string Motores, string Datos)
{
    /// <summary>La carpeta del programa, de la que cuelgan las rutas relativas.</summary>
    public string Programa => Path.GetDirectoryName(Path.GetFullPath(Datos))!;
    public string Temporal => Path.Combine(Datos, "tmp");
    public string Motor(string nombre) => Path.Combine(Motores, nombre + ".exe");

    /// <summary>Los programas de «bin» que no están.</summary>
    public IReadOnlyList<string> Faltan() =>
        [.. Actualizador.Todos.SelectMany(m => m.Archivos).Where(f => !File.Exists(Path.Combine(Motores, f)))];

    public static Ubicaciones Buscar()
    {
        string aqui = AppContext.BaseDirectory;
        // Basta con uno: si el antivirus ha quitado alguno, la aplicación se abre y permite reponerlo.
        var junto = new Ubicaciones(Path.Combine(aqui, "bin"), Path.Combine(aqui, "datos"));
        if (junto.Faltan().Count < Actualizador.Todos.Sum(m => m.Archivos.Length)) return junto;
        // Durante el desarrollo los motores están en motores/bin, en la raíz del repositorio.
        for (var d = new DirectoryInfo(aqui); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "motores", "bin", "yt-dlp.exe")))
                return new(Path.Combine(d.FullName, "motores", "bin"), Path.Combine(d.FullName, "datos"));
        throw new FileNotFoundException("Falta la carpeta «bin» con los motores de descarga.");
    }
}
