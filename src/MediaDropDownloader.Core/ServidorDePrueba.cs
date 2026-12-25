#if SERVIDOR_DE_PRUEBA
namespace MediaDropDownloader.Core;

/// <summary>
/// Un GitHub de mentira, para probar una actualización de verdad sin publicar nada: cada dirección es un archivo de la carpeta
/// que diga MDD_SERVIDOR. Solo existe si se compila con -p:ServidorDePrueba=true; publish.ps1 no lo hace nunca.
/// </summary>
sealed class ServidorDePrueba : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage p, CancellationToken c)
    {
        string f = Path.Combine(Environment.GetEnvironmentVariable("MDD_SERVIDOR")!, p.RequestUri!.Host + p.RequestUri.AbsolutePath);
        return Task.FromResult(File.Exists(f) ? new HttpResponseMessage { Content = new StreamContent(File.OpenRead(f)) } : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
#endif
