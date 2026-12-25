namespace MediaDropDownloader.Core;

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

    /// <summary>
    /// Hasta la 1.1 las carpetas y los archivos tenían el nombre en español. Se cambian una sola vez, sin pisar nada:
    /// si Windows no deja mover alguno, se queda como está y se vuelve a intentar la próxima vez.
    /// </summary>
    public void PasarNombresAntiguos()
    {
        if (Path.GetFileName(Datos) == "data") Mover(Path.Combine(Programa, "datos"), Datos);
        foreach (var (antes, ahora) in new[] { ("ajustes.json", "settings.json"), ("historial.db", "history.db"), ("historial.db-wal", "history.db-wal"),
            ("historial.db-shm", "history.db-shm"), ("miniaturas", "thumbnails"), ("registro", "logs") }) Mover(Path.Combine(Datos, antes), Path.Combine(Datos, ahora));
        Mover(Path.Combine(Motores, "anterior"), Path.Combine(Motores, "previous"));

        static void Mover(string de, string a)
        {
            if (Path.Exists(a)) return;
            try { if (Directory.Exists(de)) Directory.Move(de, a); else if (File.Exists(de)) File.Move(de, a); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static Ubicaciones Buscar()
    {
        string aqui = AppContext.BaseDirectory;
        // Basta con uno: si el antivirus ha quitado alguno, la aplicación se abre y permite reponerlo.
        var junto = new Ubicaciones(Path.Combine(aqui, "bin"), Path.Combine(aqui, "data"));
        if (junto.Faltan().Count < Actualizador.Todos.Sum(m => m.Archivos.Length)) return junto;
        // Durante el desarrollo los motores están en engines/bin, en la raíz del repositorio.
        for (var d = new DirectoryInfo(aqui); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "engines", "bin", "yt-dlp.exe")))
                return new(Path.Combine(d.FullName, "engines", "bin"), Path.Combine(d.FullName, "data"));
        throw new FileNotFoundException(Tr("Falta la carpeta «bin» con los motores de descarga."));
    }
}
