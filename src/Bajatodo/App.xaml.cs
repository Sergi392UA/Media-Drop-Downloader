using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using Bajatodo.Nucleo;

namespace Bajatodo;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es-ES");
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("es-ES")));
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            Avisar("Algo ha fallado, pero puedes seguir usando la aplicación.\n\n" + Fallos.Limpiar(x.Exception.Message));
        };

        Ubicaciones sitio;
        try { sitio = Ubicaciones.Buscar(); }
        catch (FileNotFoundException)
        {
            Avisar("Falta la carpeta «bin» con los motores de descarga.\n\nExtrae el ZIP completo y abre Bajatodo desde la carpeta extraída.");
            Shutdown(1);
            return;
        }
        try { new CarpetaTemporal(sitio.Temporal).Dispose(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            Avisar($"Bajatodo no puede escribir en su carpeta:\n{sitio.Datos}\n\nMuévela a otro sitio, por ejemplo a Documentos o al Escritorio.");
            Shutdown(1);
            return;
        }
        CarpetaTemporal.LimpiarRestos(sitio.Temporal);

        // «--destino CARPETA» sirve para probar sin tocar la carpeta Descargas.
        int i = Array.IndexOf(e.Args, "--destino");
        string destino = i >= 0 && i + 1 < e.Args.Length ? Path.GetFullPath(e.Args[i + 1]) : Path.Combine(Carpetas.Descargas(), "Bajatodo");
        new VentanaPrincipal(new ModeloDescargar(new Motores(sitio), destino, Carpetas.LeerPortapapeles)).Show();
    }

    static void Avisar(string texto) => MessageBox.Show(texto, "Bajatodo", MessageBoxButton.OK, MessageBoxImage.Warning);
}
