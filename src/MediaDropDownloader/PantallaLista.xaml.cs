using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace MediaDropDownloader;

public partial class PantallaLista : UserControl
{
    public PantallaLista()
    {
        InitializeComponent();
        // La lista se come la rueda del ratón aunque no se deslice ella.
        Cuadricula.PreviewMouseWheel += (_, e) => { Deslizar.ScrollToVerticalOffset(Deslizar.VerticalOffset - e.Delta); e.Handled = true; };
        // En una ventana estrecha, el resumen va encima de los desplegables y no al lado.
        SizeChanged += (_, e) =>
        {
            bool estrecha = e.NewSize.Width < 900;
            DockPanel.SetDock(Cuenta, estrecha ? Dock.Top : Dock.Left);
            Cuenta.MaxWidth = estrecha ? double.PositiveInfinity : 300;
            Cuenta.Margin = estrecha ? new(0, 0, 0, 10) : new(0, 0, 14, 0);
        };
        // Al abrirse, el teclado y el lector de pantalla tienen que entrar aquí.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Dispatcher.InvokeAsync(Vuelta.Focus, System.Windows.Threading.DispatcherPriority.Loaded); };
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
}
