using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Bajatodo;

public partial class PantallaHistorial : UserControl
{
    public PantallaHistorial()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Colocar(ActualWidth < 760);
        // La lista se come la rueda del ratón aunque no se deslice ella.
        Fotos.PreviewMouseWheel += (_, e) =>
        {
            var s = Todo.VerticalScrollBarVisibility == ScrollBarVisibility.Auto ? Todo : Galeria;
            s.ScrollToVerticalOffset(s.VerticalOffset - e.Delta);
            e.Handled = true;
        };
    }

    void Colocar(bool estrecha)
    {
        Todo.VerticalScrollBarVisibility = estrecha ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Galeria.VerticalScrollBarVisibility = DeslizarDetalle.VerticalScrollBarVisibility = estrecha ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Zonas.Margin = new Thickness(6, 0, estrecha ? 20 : 6, 6);
        ColDetalle.Width = new GridLength(estrecha ? 0 : 344);
        Grid.SetColumnSpan(Galeria, estrecha ? 3 : 1);
        Grid.SetColumn(Detalle, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Detalle, estrecha ? 3 : 1);
        // En estrecho el detalle va arriba: si no, quedaría debajo de toda la galería.
        Grid.SetRow(Detalle, 0);
        Grid.SetRow(Galeria, estrecha ? 1 : 0);
        Zonas.RowDefinitions[0].Height = estrecha ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Galeria.Margin = estrecha ? new Thickness(-6, 8, -14, 0) : new Thickness(-6, 0, -14, 0);
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
}
