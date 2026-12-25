using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace MediaDropDownloader;

/// <summary>Lo poco que hay que pedirle a Windows.</summary>
static class Carpetas
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern string SHGetKnownFolderPath(in Guid carpeta, uint opciones, nint usuario);

    /// <summary>La carpeta Descargas de verdad, aunque el usuario la haya cambiado de sitio.</summary>
    public static string Descargas()
    {
        try { return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0); }
        catch (Exception e) when (e is COMException or IOException)
        { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
    }

    static readonly HashSet<string> Seguros = new([".mp4", ".mkv", ".webm", ".mov", ".m4v", ".avi", ".flv", ".ts", ".3gp", ".mp3", ".m4a", ".opus", ".ogg",
        ".flac", ".wav", ".aac", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic", ".avif", ".bmp"], StringComparer.OrdinalIgnoreCase);

    public static void Abrir(string archivo)
    {
        // Una web podría entregar cualquier cosa: lo que no sea vídeo, sonido o imagen no se ejecuta, solo se enseña.
        if (!Seguros.Contains(Path.GetExtension(archivo))) Ensenar(archivo);
        else if (File.Exists(archivo)) Process.Start(new ProcessStartInfo(archivo) { UseShellExecute = true })?.Dispose();
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryStringW(int opciones, int que, string de, string? extra, System.Text.StringBuilder salida, ref int largo);

    /// <summary>Si Windows tiene con qué abrir esos archivos. Sin mirarlo antes saldría su cuadro de «¿Cómo quieres abrirlo?».</summary>
    public static bool HayPrograma(string extension)
    {
        int largo = 512;
        return AssocQueryStringW(0x400, 4, extension, null, new(largo), ref largo) == 0; // El nombre del programa, sin contar «desconocido».
    }

    public static void AbrirLista(string archivo) => Process.Start(new ProcessStartInfo(archivo) { UseShellExecute = true })?.Dispose();

    public static void AbrirCarpeta(string carpeta) { if (Directory.Exists(carpeta)) Process.Start("explorer.exe", $"\"{carpeta}\"")?.Dispose(); }

    public static void Ensenar(string archivo)
    {
        // El nombre no puede llevar comillas: Windows no las admite en archivos.
        if (File.Exists(archivo)) Process.Start("explorer.exe", $"/select,\"{archivo}\"")?.Dispose();
        else if (Path.GetDirectoryName(archivo) is { } c && Directory.Exists(c)) Process.Start("explorer.exe", $"\"{c}\"")?.Dispose();
    }

    /// <summary>Abre la publicación original en el navegador. Solo direcciones web: nunca un programa.</summary>
    public static void AbrirEnlace(string enlace)
    {
        if (Uri.TryCreate(enlace, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Como «Copiar» en el Explorador: luego se pega en una carpeta o en un chat.</summary>
    public static void CopiarArchivos(IReadOnlyList<string> archivos)
    {
        var l = new System.Collections.Specialized.StringCollection();
        l.AddRange([.. archivos]);
        try { Clipboard.SetFileDropList(l); } catch (COMException) { }
    }

    /// <summary>Otra aplicación puede tener el portapapeles ocupado un instante.</summary>
    public static string? LeerPortapapeles()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (COMException) { return null; }
    }

    public static void Copiar(string texto) { try { Clipboard.SetText(texto); } catch (COMException) { } }
}
