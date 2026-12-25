using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace MediaDropDownloader;

public partial class PantallaHistorial : UserControl
{
    public PantallaHistorial()
    {
        InitializeComponent();
        Fotos.ContextMenu = new(); // Se rellena al abrirlo: sin uno puesto, Windows no avisa.
        Zona.SizeChanged += (_, e) => Colocar(e.NewSize.Width, e.NewSize.Height);
        // La lista se come la rueda del ratón aunque no se deslice ella.
        Fotos.PreviewMouseWheel += (_, e) => { Galeria.ScrollToVerticalOffset(Galeria.VerticalOffset - e.Delta); e.Handled = true; };
    }

    /// <summary>El detalle va al lado de la galería. Si no hay ancho, va debajo y más bajo, para que se sigan viendo las dos cosas.</summary>
    void Colocar(double ancho, double alto)
    {
        bool estrecha = ancho < 540;
        ColDetalle.Width = new GridLength(estrecha ? 0 : ancho < 760 ? 272 : 344);
        Grid.SetColumnSpan(Galeria, estrecha ? 3 : 1);
        Grid.SetColumn(Detalle, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Detalle, estrecha ? 3 : 1);
        Grid.SetRow(Detalle, estrecha ? 1 : 0);
        Detalle.Margin = new Thickness(0, estrecha ? 12 : 0, 0, 0);
        // En una ventana mínima no caben los dos: queda la galería, y todo está en su menú del botón derecho.
        Detalle.MaxHeight = !estrecha ? double.PositiveInfinity : alto < 280 ? 0 : alto * .5;
        Vista.Visibility = estrecha ? Visibility.Collapsed : Visibility.Visible;
    }

    ModeloHistorial M => (ModeloHistorial)DataContext;
    void AlMarcar(object s, SelectionChangedEventArgs e) { if (DataContext is ModeloHistorial m) m.Marcar(Fotos.SelectedItems.Cast<TarjetaHistorial>()); DeslizarDetalle.ScrollToTop(); }
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
    static bool EnUna(object origen) => origen is DependencyObject o && ItemsControl.ContainerFromElement(null, o) is ListBoxItem;

    void AlDobleClic(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && EnUna(e.OriginalSource)) M.Abrir.Execute(null); }
    void AlTeclear(object s, KeyEventArgs e)
    {
        if (e.Key is not (Key.Delete or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        (e.Key == Key.Delete ? M.Borrar : M.Abrir).Execute(null);
    }

    // ---------- Menú del botón derecho ----------
    static MenuItem Accion(string texto, Action hacer, string tecla = "")
    {
        var m = new MenuItem { Header = new TextBlock { Text = texto, TextTrimming = TextTrimming.CharacterEllipsis }, InputGestureText = tecla };
        System.Windows.Automation.AutomationProperties.SetName(m, texto);
        m.Click += (_, _) => hacer();
        return m;
    }
    static MenuItem Accion(string texto, Orden o, string tecla = "") => Accion(texto, () => o.Execute(null), tecla);

    void AlAbrirMenu(object s, ContextMenuEventArgs e)
    {
        var t = M.Elegida;
        if (t is null || !EnUna(e.OriginalSource)) { e.Handled = true; return; }
        Rellenar(Fotos.ContextMenu.Items, t);
    }

    internal void Rellenar(ItemCollection menu, TarjetaHistorial t)
    {
        menu.Clear();
        bool una = !M.VariasElegidas, hay = M.Elegidas.Any(x => x.Primero != null);
        if (una)
        {
            menu.Add(Accion(hay ? Tr("Abrir") : Tr("Volver a descargar"), M.Abrir, Tr("Intro")));
            if (hay) menu.Add(Accion(Tr("Ver en su carpeta"), M.Ensenar));
            if (hay) menu.Add(Accion(Tr("Descargar en otro formato"), M.OtroFormato));
            menu.Add(new Separator());
        }
        var colecciones = new MenuItem { Header = Tr("Añadir a una colección") };
        PonerColecciones(colecciones.Items);
        menu.Add(colecciones);
        if (M.Coleccion is { Id: { } id } c) menu.Add(Accion(Tr("Sacar de «{0}»", c.Nombre), () => M.Alternar(id)));
        menu.Add(new Separator());
        if (hay) menu.Add(Accion(una && t.E.Archivos.Count == 1 ? Tr("Copiar el archivo") : Tr("Copiar los archivos"), M.CopiarArchivo));
        if (una)
        {
            menu.Add(Accion(Tr("Copiar el enlace"), M.CopiarEnlace));
            menu.Add(Accion(Tr("Ver la publicación en el navegador"), M.AbrirOriginal));
        }
        menu.Add(new Separator());
        menu.Add(Accion(Tr("Quitar del historial, sin borrar"), M.Quitar));
        if (hay) menu.Add(Accion(una && t.E.Archivos.Count == 1 ? Tr("Borrar el archivo") : Tr("Borrar los archivos"), M.Borrar, Tr("Supr")));
    }

    void PonerColecciones(ItemCollection menu)
    {
        menu.Clear();
        foreach (var c in M.Colecciones.Where(c => c.Id != null))
        {
            var m = Accion(c.Nombre, () => M.Alternar(c.Id!.Value));
            m.IsChecked = M.Estan(c.Id!.Value);
            menu.Add(m);
        }
        if (menu.Count > 0) menu.Add(new Separator());
        menu.Add(Accion(Tr("Nueva colección"), M.MeterEnNueva));
    }

    void AlPedirColeccion(object s, RoutedEventArgs e)
    {
        var m = new ContextMenu { PlacementTarget = (UIElement)s, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        PonerColecciones(m.Items);
        m.IsOpen = true;
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
}
