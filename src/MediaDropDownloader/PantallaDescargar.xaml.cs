using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace MediaDropDownloader;

public partial class PantallaDescargar : UserControl
{
    /// <summary>Por debajo de este ancho la cola pasa debajo de la ficha, como en el diseño.</summary>
    const double AnchoMinimo = 760;

    public PantallaDescargar()
    {
        InitializeComponent();
        // Al volver de una lista o contestar qué se hace con lo que quedó, el teclado no se queda en un botón que ya no se ve.
        Pregunta.IsVisibleChanged += AlVolver;
        PLista.IsVisibleChanged += AlVolver;
        PSpotify.IsVisibleChanged += AlVolver;
        PFragmento.IsVisibleChanged += AlVolver;
        void AlVolver(object s, DependencyPropertyChangedEventArgs e) { if (e.NewValue is false && IsVisible) Dispatcher.InvokeAsync(Enfocar, System.Windows.Threading.DispatcherPriority.Loaded); }
        SizeChanged += (_, e) => { if (e.WidthChanged) Colocar(ActualWidth < AnchoMinimo); };
    }

    public void Enfocar() => Caja.Focus();

    void Colocar(bool estrecha)
    {
        Todo.VerticalScrollBarVisibility = estrecha ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Contenido.Margin = new Thickness(6, 6, estrecha ? 20 : 6, 6);
        Grid.SetColumnSpan(Izquierda, estrecha ? 3 : 1);
        Grid.SetColumn(Derecha, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Derecha, estrecha ? 3 : 1);
        Grid.SetRow(Derecha, estrecha ? 1 : 0);
        Zonas.RowDefinitions[1].Height = estrecha ? GridLength.Auto : new GridLength(0);
        Derecha.Margin = new Thickness(0, estrecha ? 20 : 4, 0, 0);
        // Con la columna única se desliza todo junto, sin barras dentro de otras.
        Deslizar.VerticalScrollBarVisibility = DeslizarPregunta.VerticalScrollBarVisibility = DeslizarCola.VerticalScrollBarVisibility = estrecha ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    void AlTeclear(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        ((ModeloDescargar)DataContext).Buscar.Execute(null);
    }

    /// <summary>Hace que el lector de pantalla lea los avisos en cuanto aparecen.</summary>
    void AlAnunciar(object s, DataTransferEventArgs e) => Anunciar(s);

    internal static void Anunciar(object s)
    {
        if (s is TextBlock { Text.Length: > 0 } t)
            (UIElementAutomationPeer.FromElement(t) ?? UIElementAutomationPeer.CreatePeerForElement(t))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Al marcar «Solo un fragmento», que se vean las dos horas aunque haya que deslizar.</summary>
    void AlAbrirFragmento(object s, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) Dispatcher.InvokeAsync(((FrameworkElement)s).BringIntoView, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Redondea las esquinas de la imagen, que no siguen solas a las del marco.</summary>
    void AlMedirMiniatura(object s, SizeChangedEventArgs e) =>
        ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
}
