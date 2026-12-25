using System.Globalization;
using System.IO;
using System.Windows;
using MediaDropDownloader.Core;
using Microsoft.Win32;

namespace MediaDropDownloader;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            // Con el aviso abierto se sigue dibujando. Si lo que falla es el dibujo, volvería a avisar dentro del aviso hasta agotar la pila.
            if (avisando) return;
            avisando = true;
            servicios?.Registro.Anotar("Fallo de la ventana: " + x.Exception.GetType().Name, Fallos.Limpiar(x.Exception.ToString()));
            try { Avisar(Tr("Algo ha fallado, pero puedes seguir usando la aplicación.\n\n") + Fallos.Limpiar(x.Exception.Message)); }
            finally { avisando = false; }
        };

        // «--destino», «--datos» y «--navegadores» (con «firefox», «brave»... dentro), con una carpeta, sirven para probar sin tocar las de verdad.
        string? Opcion(string n) => Array.IndexOf(e.Args, n) is >= 0 and var i && i + 1 < e.Args.Length ? Path.GetFullPath(e.Args[i + 1]) : null;
        var sitio = Ubicaciones.Buscar(); // Programa ya ha comprobado que está.
        if (Opcion("--datos") is { } d) sitio = sitio with { Datos = d };
        sitio.PasarNombresAntiguos();
        try { new CarpetaTemporal(sitio.Temporal).Dispose(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            Avisar(Tr("La aplicación no puede escribir en su carpeta:\n{0}\n\nMuévela a otro sitio, por ejemplo a Documentos o al Escritorio.", sitio.Datos));
            Shutdown(1);
            return;
        }
        CarpetaTemporal.LimpiarRestos(sitio.Temporal);

        servicios = new(sitio, Opcion("--destino"), carpetaNavegadores: Opcion("--navegadores")) { Argumentos = [.. e.Args.Where(a => a != Relevo.Recien)] };
        // «--idioma en» sirve para probar uno sin cambiar los ajustes.
        string? fijo = Array.IndexOf(e.Args, "--idioma") is >= 0 and var k && k + 1 < e.Args.Length ? e.Args[k + 1] : null;
        PonerIdioma(fijo ?? servicios.Ajustes.Idioma);
        Tema.Poner(servicios.Ajustes);
        servicios.CambioAjustes += () => Tema.Poner(servicios.Ajustes);
        SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category == UserPreferenceCategory.General) Dispatcher.InvokeAsync(() => Tema.Poner(servicios.Ajustes)); };
        var modelo = new ModeloPrincipal(servicios, Carpetas.LeerPortapapeles);
        var ventana = new VentanaPrincipal(modelo);
        // Hasta que la ventana no se ha visto, una versión recién puesta no se da por buena.
        ventana.ContentRendered += (_, _) => modelo.Ajustes.Version.YaFunciona();
        ventana.Show();
        modelo.Descargar.Recuperar();
        string? elegido = servicios.Ajustes.Idioma;
        servicios.CambioAjustes += () =>
        {
            if (servicios.Ajustes.Idioma == elegido) return;
            var antes = Actual;
            PonerIdioma(elegido = servicios.Ajustes.Idioma);
            // Después, no ahora: el aviso llega desde el desplegable de la ventana que se va a cerrar.
            if (Actual != antes) Dispatcher.InvokeAsync(() => ventana = ventana.Rehacer());
        };
        if (servicios.Historial.Recuperado) Avisar(Tr("El historial estaba estropeado y se ha empezado uno nuevo. El anterior se conserva en la carpeta «data». Tus archivos no se han tocado."));
        if (sitio.Faltan() is { Count: > 0 } faltan)
            Avisar(Tr("Falta en la carpeta «bin»: {0}.\n\nPuede que lo haya quitado el antivirus. Mira su cuarentena, o ve a Ajustes, pulsa «Buscar actualizaciones» e instálalo de nuevo.", string.Join(", ", faltan)));
        _ = modelo.Ajustes.ComprobarSiToca();
        _ = modelo.Ajustes.Version.ComprobarSiToca();
    }

    static void PonerIdioma(string? codigo) { Idiomas.Poner(codigo); CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Cultura; }

    Servicios? servicios;
    bool avisando;
    protected override void OnExit(ExitEventArgs e) { servicios?.Dispose(); base.OnExit(e); }

    static void Avisar(string texto) => MessageBox.Show(texto, Aplicacion, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, Actual.DeDerechaAIzquierda ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
}
