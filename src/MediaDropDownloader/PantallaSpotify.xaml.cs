using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace MediaDropDownloader;

public partial class PantallaSpotify : UserControl
{
    public PantallaSpotify()
    {
        InitializeComponent();
        // Las listas se comen la rueda del ratón aunque no se deslicen ellas.
        Rueda(Lista, Deslizar);
        Rueda(Opciones, DeslizarPanel);
        SizeChanged += (_, _) => Colocar();
        // Al abrirse, el teclado y el lector de pantalla tienen que entrar aquí.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Dispatcher.InvokeAsync(Vuelta.Focus, System.Windows.Threading.DispatcherPriority.Loaded); };
    }

    void Rueda(ListBox lista, ScrollViewer quien) => lista.PreviewMouseWheel += (_, e) =>
    {
        // Al llegar al final de la lista, sigue la pantalla entera.
        var s = e.Delta < 0 ? quien.VerticalOffset < quien.ScrollableHeight ? quien : Todo : quien.VerticalOffset > 0 ? quien : Todo;
        s.ScrollToVerticalOffset(s.VerticalOffset - e.Delta);
        e.Handled = true;
    };

    /// <summary>El panel va al lado de la tabla. Si no hay ancho, debajo; y si tampoco hay alto, se quita lo que solo es adorno.</summary>
    void Colocar()
    {
        double ancho = ActualWidth, alto = ActualHeight;
        bool estrecha = ancho < 720, baja = alto < 640;
        Contenido.Height = Math.Max(alto, estrecha ? 780 : 520);
        Contenido.Margin = new(12, 12, Contenido.Height > alto ? 22 : 12, 12);
        ColHueco.Width = new(estrecha ? 0 : 20);
        ColPanel.Width = new(estrecha ? 0 : ancho < 900 ? 290 : 360);
        FilaPanel.Height = estrecha ? new(1.25, GridUnitType.Star) : new(0);
        Grid.SetColumnSpan(Tabla, estrecha ? 3 : 1);
        Grid.SetColumn(Panel, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Panel, estrecha ? 3 : 1);
        Grid.SetRow(Panel, estrecha ? 1 : 0);
        Panel.Margin = new(0, estrecha ? 10 : 0, 0, 0);
        Caratula.Visibility = baja || ancho < 520 ? Visibility.Collapsed : Visibility.Visible;
        Nombre.FontSize = baja ? 22 : 26;
        DockPanel.SetDock(Cuenta, ancho < 740 ? Dock.Top : Dock.Left);
        Cuenta.MaxWidth = ancho < 740 ? double.PositiveInfinity : 320;
        Cuenta.Margin = ancho < 740 ? new(0, 0, 0, 8) : new(0, 0, 14, 0);
    }

    /// <summary>Al pasar a la siguiente, que se vea en la tabla y que el panel empiece por arriba.</summary>
    void AlElegir(object s, SelectionChangedEventArgs e)
    {
        DeslizarPanel.ScrollToTop();
        if (Lista.SelectedItem is { } x) Dispatcher.InvokeAsync(() => (Lista.ItemContainerGenerator.ContainerFromItem(x) as FrameworkElement)?.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void AlTeclear(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        ((ModeloSpotify)DataContext).Usar.Execute(null);
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 14, 14);
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
}
