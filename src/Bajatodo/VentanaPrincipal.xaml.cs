using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace Bajatodo;

public partial class VentanaPrincipal : Window
{
    readonly ModeloDescargar modelo;
    bool cerrada;

    public VentanaPrincipal(ModeloDescargar modelo)
    {
        InitializeComponent();
        DataContext = this.modelo = modelo;
        modelo.ElegirCarpeta = () =>
        {
            var d = new OpenFolderDialog { Title = "Elige dónde guardar" };
            return d.ShowDialog(this) == true ? d.FolderName : null;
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
        if (modelo.Cola.HayActivas && MessageBox.Show(this, "Hay descargas sin terminar. Si cierras, se pierde lo que llevan.\n\n¿Cerrar de todas formas?",
            "Bajatodo", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        modelo.Cancelar.Execute(null);
        await modelo.Cola.Cerrar();
        cerrada = true;
        // Close no se puede llamar mientras Windows todavía está cerrando la ventana.
        _ = Dispatcher.BeginInvoke(Close);
    }
}
