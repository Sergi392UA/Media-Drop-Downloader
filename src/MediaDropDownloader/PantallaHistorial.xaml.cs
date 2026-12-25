using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public partial class PantallaHistorial : UserControl
{
    public PantallaHistorial()
    {
        InitializeComponent();
        Fotos.ContextMenu = new(); // Se rellena al abrirlo: sin uno puesto, Windows no avisa.
        SizeChanged += (_, _) => Colocar();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ModeloHistorial antes) antes.PropertyChanged -= AlCambiar;
            if (e.NewValue is ModeloHistorial m) { m.PropertyChanged += AlCambiar; Colocar(); }
        };
        // La lista se come la rueda del ratón aunque no se deslice ella.
        Fotos.PreviewMouseWheel += (_, e) => { Galeria.ScrollToVerticalOffset(Galeria.VerticalOffset - e.Delta); e.Handled = true; };
    }

    void AlCambiar(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "" or nameof(ModeloHistorial.HayPanel) or nameof(ModeloHistorial.VariasElegidas) or nameof(ModeloHistorial.SoloEtiquetas)) Colocar();
    }

    bool conDetalle, enAbierta;
    internal bool CabePanel { get; private set; } = true;
    /// <summary>El detalle sale al elegir algo, al lado de la galería. Si no hay ancho, va debajo y más bajo, para que se sigan viendo las dos cosas.</summary>
    void Colocar()
    {
        if (DataContext is not ModeloHistorial m) return;
        double ancho = ActualWidth, alto = ActualHeight;
        bool estrecha = ancho < 540, hay = m.HayPanel;
        ColHueco.Width = new GridLength(estrecha || !hay ? 0 : 20);
        ColDetalle.Width = new GridLength(estrecha || !hay ? 0 : ancho < 760 ? 272 : 344);
        Grid.SetColumnSpan(Galeria, estrecha ? 3 : 1);
        Grid.SetColumn(Detalle, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Detalle, estrecha ? 3 : 1);
        Grid.SetRow(Detalle, estrecha ? 1 : 0);
        Detalle.Margin = new Thickness(0, estrecha ? 12 : 0, 0, 0);
        // En una ventana mínima no caben los dos: queda la galería, y todo está en su menú del botón derecho.
        CabePanel = !estrecha || alto >= 480;
        bool solo = m.SoloEtiquetas && m.EnEtiquetas && !CabePanel;
        Detalle.MaxHeight = !estrecha || solo ? double.PositiveInfinity : alto < 480 ? 0 : (alto - 200) * .5;
        Galeria.Visibility = Cabecera.Visibility = solo ? Visibility.Collapsed : Visibility.Visible;
        if (solo) Grid.SetRow(Detalle, 0);
        // Al lado, el botón de guardar se queda siempre a la vista. Debajo no hay alto para eso y va detrás de las casillas.
        var (pie, otro) = estrecha && !solo ? (PieDentro, PieFuera) : (PieFuera, PieDentro);
        if (pie.Child is null) { otro.Child = null; pie.Child = PieEtiquetas; }
        DeslizarDetalle.Margin = new Thickness(-12, -12, -12, m.EnEtiquetas && pie == PieFuera ? 0 : -12);
        CerrarDetalle.Visibility = !m.EnEtiquetas || solo ? Visibility.Visible : Visibility.Collapsed;
        MenuCancion.Visibility = m.EnEtiquetas && !solo && m.HayElegida ? Visibility.Visible : Visibility.Collapsed;
        // Con menos sitio se quita lo que se puede quitar, para que la lista siga siendo lo que más ocupa.
        bool angosta = ancho < 700, baja = alto < 520;
        m.Sitio = ancho < 460 ? 0 : angosta ? 1 : 2;
        m.Apretado = baja;
        Resumen.Visibility = angosta ? Visibility.Collapsed : Visibility.Visible;
        Conmutador.Margin = new Thickness(0, 0, angosta ? 6 : 20, 8);
        Nueva.Padding = new Thickness(ancho < 460 ? 10 : 16, 0, ancho < 460 ? 10 : 16, 0);
        Grid.SetRow(Clases, angosta ? 1 : 0);
        Grid.SetColumn(Clases, angosta ? 0 : 1);
        Grid.SetColumnSpan(Clases, angosta ? 3 : 1);
        Vista.Visibility = estrecha ? Visibility.Collapsed : Visibility.Visible;
        Caratula.Width = Caratula.Height = baja || ancho < 480 ? 0 : alto < 700 || angosta ? 96 : 150;
        Caratula.Margin = Caratula.Width == 0 ? new Thickness() : new Thickness(0, 0, 20, 8);
        Nombre.FontSize = baja ? 22 : 28;
        DatosDe.TextWrapping = baja ? TextWrapping.NoWrap : TextWrapping.Wrap;
        Botones.Margin = new Thickness(0, baja ? 6 : 12, 0, 0);
        Cuales.MaxHeight = baja ? 72 : 150;
        // Al hacer sitio al detalle, lo elegido puede haber cambiado de fila.
        if (hay && !conDetalle && m.Elegida is { } t) Dispatcher.InvokeAsync(() => (Fotos.ItemContainerGenerator.ContainerFromItem(t) as FrameworkElement)?.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background);
        conDetalle = hay;
        if (enAbierta != m.EnAbierta) { enAbierta = m.EnAbierta; Galeria.ScrollToTop(); if (IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window) Dispatcher.InvokeAsync(() => { if (IsVisible) Enfocar(m); }, System.Windows.Threading.DispatcherPriority.Input); }
    }

    /// <summary>Al entrar, en «Volver»; al volver, en la colección de la que se viene, para seguir donde se estaba.</summary>
    void Enfocar(ModeloHistorial m)
    {
        if (enAbierta) { BotonVolver.Focus(); return; }
        var sitio = m.Tarjetas.FirstOrDefault(t => t.C.Id == m.UltimaAbierta) is { } c && m.VerColecciones ? Cuadricula.ItemContainerGenerator.ContainerFromItem(c) is ContentPresenter p && VisualTreeHelper.GetChildrenCount(p) > 0 ? VisualTreeHelper.GetChild(p, 0) as UIElement : null
            : m.Entradas.FirstOrDefault(t => t.Monton?.Id == m.UltimaAbierta) is { } t ? Fotos.ItemContainerGenerator.ContainerFromItem(t) as UIElement : null;
        (sitio ?? Caja).Focus();
    }

    ModeloHistorial M => (ModeloHistorial)DataContext;
    void AlMarcar(object s, SelectionChangedEventArgs e) { if (DataContext is ModeloHistorial m) m.Marcar(Fotos.SelectedItems.Cast<TarjetaHistorial>()); DeslizarDetalle.ScrollToTop(); }
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
    static bool EnUna(object origen) => origen is DependencyObject o && ItemsControl.ContainerFromElement(null, o) is ListBoxItem;

    // Al primer clic sale el detalle y las tarjetas se recolocan: el segundo puede caer sobre otra. Vale la del primero.
    TarjetaHistorial? pulsada;
    void AlPulsar(object s, MouseButtonEventArgs e)
    {
        var esta = e.OriginalSource is DependencyObject o ? (ItemsControl.ContainerFromElement(null, o) as ListBoxItem)?.DataContext as TarjetaHistorial : null;
        if (e.ClickCount == 1) { pulsada = Keyboard.Modifiers == ModifierKeys.None ? esta : null; return; }
        e.Handled = true;
        if (e.ClickCount == 2 && pulsada is { EsMonton: false } t) { M.Elegida = t; M.Abrir.Execute(null); }
    }

    /// <summary>Un montón se abre con un clic, como una colección.</summary>
    void AlSoltar(object s, MouseButtonEventArgs e) { if (pulsada is { EsMonton: true } t && EnUna(e.OriginalSource)) { pulsada = null; M.AbrirColeccion(t.Monton!.Id); } }

    void AlTeclear(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (M.HayElegida || M.VariasElegidas) && !M.EnEtiquetas) { e.Handled = true; Fotos.UnselectAll(); M.QuitarEleccion.Execute(null); return; }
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
        if (t.Monton is { } c) RellenarColeccion(Fotos.ContextMenu.Items, c); else Rellenar(Fotos.ContextMenu.Items, t);
    }

    // ---------- Menú de una colección ----------
    void AlAbrirMenuColeccion(object s, ContextMenuEventArgs e) { if (s is Button { DataContext: TarjetaColeccion t, ContextMenu: { } m }) RellenarColeccion(m.Items, t.C); }

    void AlPedirOpciones(object s, RoutedEventArgs e)
    {
        if (M.Abierta is not { } c) return;
        var m = new ContextMenu { PlacementTarget = (UIElement)s, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        RellenarColeccion(m.Items, c);
        m.IsOpen = true;
    }

    /// <summary>Lo que ya está en un botón de la colección abierta no se repite en su menú.</summary>
    internal void RellenarColeccion(ItemCollection menu, Coleccion c)
    {
        menu.Clear();
        bool suena = c.Musica + c.Videos > 0;
        bool dentro = M.Abierta != null;
        if (!dentro)
        {
            menu.Add(Accion(Tr("Abrir"), () => M.AbrirColeccion(c.Id), Tr("Intro")));
            if (suena) menu.Add(Accion(c.EsMusica ? Tr("Escuchar en orden") : Tr("Ver en orden"), () => M.EscucharTodo(c)));
        }
        if (c.Enlace.Length > 0 && !(dentro && M.ConBuscarNuevo)) menu.Add(Accion(c.EsMusica ? Tr("Buscar canciones nuevas") : Tr("Buscar lo nuevo"), () => M.BuscarNuevas(c.Enlace)));
        if (c.Cuantas > 0 && !(dentro && M.ConVerCarpeta)) menu.Add(Accion(Tr("Ver en su carpeta"), () => M.AbrirCarpeta(c)));
        if (menu.Count > 0) menu.Add(new Separator());
        if (suena) { var l = Accion(Tr("Lista de reproducción (.m3u8)"), () => M.AlternarLista(c)); l.IsChecked = c.ConLista; menu.Add(l); }
        if (c.Enlace.Length > 0)
        {
            menu.Add(Accion(Tr("Copiar el enlace"), () => Carpetas.Copiar(c.Enlace)));
            menu.Add(Accion(Tr("Ver la lista original en el navegador"), () => Carpetas.AbrirEnlace(c.Enlace)));
        }
        if (menu.Count > 0 && menu[^1] is not Separator) menu.Add(new Separator());
        menu.Add(Accion(Tr("Cambiar nombre"), () => M.CambiarNombre(c)));
        menu.Add(Accion(Tr("Deshacer colección"), () => M.Deshacer(c)));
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
        if (una && hay && M.EnEtiquetas && !CabePanel) menu.Add(Accion(Tr("Editar las etiquetas"), EditarEtiquetas));
        var colecciones = new MenuItem { Header = Tr("Añadir a una colección") };
        PonerColecciones(colecciones.Items);
        menu.Add(colecciones);
        if (M.Abierta is { } c) menu.Add(Accion(Tr("Sacar de «{0}»", c.Nombre), () => M.Alternar(c.Id)));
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
        foreach (var c in M.Colecciones)
        {
            var m = Accion(c.Nombre, () => M.Alternar(c.Id));
            m.IsChecked = M.Estan(c.Id);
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

    /// <summary>Lo mismo que el botón derecho en la tabla.</summary>
    void AlPedirMenu(object s, RoutedEventArgs e)
    {
        if (M.Elegida is not { } t) return;
        var m = new ContextMenu { PlacementTarget = (UIElement)s, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        Rellenar(m.Items, t);
        m.IsOpen = true;
    }

    void EditarEtiquetas()
    {
        M.SoloEtiquetas = true;
        Dispatcher.InvokeAsync(() => PanelEtiquetas.MoveFocus(new(FocusNavigationDirection.First)), System.Windows.Threading.DispatcherPriority.Background);
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
}
