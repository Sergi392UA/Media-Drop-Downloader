using System.IO;
using System.Windows.Media.Imaging;

namespace MediaDropDownloader;

static class Imagenes
{
    public static BitmapImage? Leer(byte[] datos, int ancho)
    {
        try
        {
            var i = new BitmapImage();
            i.BeginInit();
            i.CacheOption = BitmapCacheOption.OnLoad;
            i.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            i.DecodePixelWidth = ancho;
            i.StreamSource = new MemoryStream(datos);
            i.EndInit();
            i.Freeze();
            return i;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException or OverflowException) { return null; }
    }

    public static BitmapImage? LeerArchivo(string archivo, int ancho)
    {
        try { return File.Exists(archivo) ? Leer(File.ReadAllBytes(archivo), ancho) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Guarda una copia pequeña en JPG para el historial.</summary>
    public static bool GuardarPequena(byte[] datos, string archivo)
    {
        if (Leer(datos, 480) is not { } i) return false;
        var c = new JpegBitmapEncoder { QualityLevel = 85 };
        c.Frames.Add(BitmapFrame.Create(i));
        using var f = File.Create(archivo);
        c.Save(f);
        return true;
    }
}
