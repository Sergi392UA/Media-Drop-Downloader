namespace Bajatodo.Nucleo;

/// <summary>Baja la miniatura para enseñarla en pantalla, sin cookies. Si no se puede, simplemente no hay imagen.</summary>
public static class Miniaturas
{
    const int Maximo = 20 * 1024 * 1024;
    static readonly HttpClient Web = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = Maximo,
        DefaultRequestHeaders = { { "User-Agent", "descargador-portable/1.0" } }
    };

    /// <summary>Devuelve un JPG o un PNG. Lo que venga en otro formato (WebP, HEIC) lo convierte FFmpeg.</summary>
    public static async Task<byte[]?> Bajar(this Motores motores, Uri direccion, CancellationToken cancelar)
    {
        try
        {
            var datos = await Web.GetByteArrayAsync(direccion, cancelar);
            if (datos is [0xFF, 0xD8, ..] or [0x89, 0x50, ..]) return datos;
            using var tmp = new CarpetaTemporal(motores.Sitio.Temporal);
            string entrada = Path.Combine(tmp.Ruta, "m"), salida = Path.Combine(tmp.Ruta, "m.png");
            await File.WriteAllBytesAsync(entrada, datos, cancelar);
            var s = await motores.Ejecutor.Lanzar(motores.Sitio.Motor("ffmpeg"),
                ["-nostdin", "-v", "error", "-i", entrada, "-frames:v", "1", "-vf", "scale='min(640,iw)':-2", "-update", "1", salida],
                limite: TimeSpan.FromSeconds(20), cancelar: cancelar);
            return s.Codigo == 0 ? await File.ReadAllBytesAsync(salida, cancelar) : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException
            || e is TaskCanceledException && !cancelar.IsCancellationRequested) { return null; }
    }
}
