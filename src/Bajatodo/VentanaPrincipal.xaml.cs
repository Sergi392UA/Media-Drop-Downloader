using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace Bajatodo;

public partial class VentanaPrincipal : Window
{
    readonly ModeloPrincipal modelo;
    bool cerrada;

    public VentanaPrincipal(ModeloPrincipal modelo)
    {
        InitializeComponent();
        DataContext = this.modelo = modelo;
        modelo.Descargar.ElegirCarpeta = modelo.Ajustes.ElegirCarpeta = () =>
        {
            var d = new OpenFolderDialog { Title = "Elige dónde guardar" };
            return d.ShowDialog(this) == true ? d.FolderName : null;
        };
        modelo.Ajustes.ElegirArchivo = () =>
        {
            var d = new OpenFileDialog { Title = "Elige tu archivo de cookies", Filter = "Archivo de cookies (*.txt)|*.txt|Todos los archivos|*.*" };
            return d.ShowDialog(this) == true ? d.FileName : null;
        };
        modelo.Historial.Confirmar = (titulo, texto, boton) => Dialogo.Preguntar(this, titulo, texto, boton);
        modelo.Historial.PedirNombre = (titulo, valor) => Dialogo.Pedir(this, titulo, valor, "Guardar");
        modelo.Historial.ALaPapelera = f => Papelera.Enviar(new System.Windows.Interop.WindowInteropHelper(this).Handle, f);
        modelo.Descargar.AlTerminarCola += (bien, mal) =>
        {
            if (!modelo.Ajustes.AvisarAlTerminar || IsActive) return;
            bool visto = Avisador.Mostrar(new System.Windows.Interop.WindowInteropHelper(this).Handle, "Descargas terminadas",
                (bien == 1 ? "Una descarga guardada" : $"{bien} descargas guardadas") + (mal > 0 ? $" y {mal} con problemas." : "."));
            if (!visto) modelo.Anotar("Windows no ha aceptado el aviso de cola terminada");
        };
        // En pantallas pequeñas o con mucho escalado, que no se salga.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            // Windows saca un poco del borde fuera de la pantalla al maximizar.
            Raiz.Margin = new Thickness(max ? 7 : 0);
            BotonMax.Content = FindResource(max ? "IcoRest" : "IcoMax");
            System.Windows.Automation.AutomationProperties.SetName(BotonMax, max ? "Restaurar" : "Maximizar");
        };
        Loaded += (_, _) => Pantalla.Enfocar();
    }

    void AlCerrar(object s, RoutedEventArgs e) => Close();
    void AlMinimizar(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void AlMaximizar(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (cerrada) return;
        e.Cancel = true;
        if (modelo.Descargar.Cola.HayActivas && !Dialogo.Preguntar(this, "¿Cerrar Bajatodo?", modelo.Descargar.Cola.HayGrabaciones ? "Se está grabando un directo. Si cierras, se guarda lo grabado y se pierde cualquier otra descarga a medias." : "Hay descargas sin terminar. Si cierras, se pierde lo que llevan.", "Cerrar")) return;
        IsEnabled = false;
        await modelo.Cerrar();
        cerrada = true;
        // Close no se puede llamar mientras Windows todavía está cerrando la ventana.
        _ = Dispatcher.BeginInvoke(Close);
    }
}
