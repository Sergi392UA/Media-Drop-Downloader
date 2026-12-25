using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public partial class PantallaFragmento : UserControl
{
    readonly WriteableBitmap lienzo = new(VistaPrevia.Ancho, VistaPrevia.Alto, 96, 96, PixelFormats.Bgra32, null);
    ModeloFragmento? modelo;

    public PantallaFragmento()
    {
        InitializeComponent();
        Imagen.Source = lienzo;
        SizeChanged += (_, _) => Colocar();
        DataContextChanged += (_, e) => Escuchar(e.NewValue as ModeloFragmento);
        // Al cambiar de idioma se hace otra ventana con el mismo modelo: esta tiene que dejar de escucharlo.
        Unloaded += (_, _) => Escuchar(null);
        Loaded += (_, _) => Escuchar(DataContext as ModeloFragmento);
        IsVisibleChanged += (_, e) =>
        {
            // Al ir al historial no se queda sonando.
            if (e.NewValue is false) modelo?.Pausar();
            else Dispatcher.InvokeAsync(Vuelta.Focus, DispatcherPriority.Loaded);
        };
    }

    void Escuchar(ModeloFragmento? m)
    {
        if (m == modelo) return;
        if (modelo != null) { modelo.AlPintar -= Pintar; modelo.PropertyChanged -= AlCambiar; }
        modelo = m;
        if (m is null) return;
        m.AlPintar += Pintar;
        m.PropertyChanged += AlCambiar;
        Borrar();
        m.Repintar();
        Marcar();
    }

    void Borrar() => Pintar(new byte[VistaPrevia.Bytes]);
    void Pintar(byte[] b) => lienzo.WritePixels(new Int32Rect(0, 0, VistaPrevia.Ancho, VistaPrevia.Alto), b, VistaPrevia.Ancho * 4, 0);

    void AlCambiar(object? s, PropertyChangedEventArgs e) { if (e.PropertyName is "" or nameof(ModeloFragmento.Inicio) or nameof(ModeloFragmento.Fin)) Marcar(); }

    /// <summary>Apaga lo que queda fuera del fragmento y pone el marco encima de lo elegido.</summary>
    void Marcar()
    {
        if (modelo is not { Total: > 0 } m || Tira.ActualWidth <= 0) return;
        double w = Tira.ActualWidth, a = w * m.Inicio / m.Total, b = w * m.Fin / m.Total;
        Antes.Width = a;
        Despues.Width = Math.Max(0, w - b);
        Marco.Margin = new(22 + a, 8, 0, 0);
        Marco.Width = Math.Max(0, b - a);
    }

    void AlMedirLinea(object s, SizeChangedEventArgs e)
    {
        Tira.UpdateLayout();
        Tira.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, e.NewSize.Width - 44), 56), 10, 10);
        Marcar();
    }

    /// <summary>El panel va al lado del vídeo o, si no hay ancho, debajo. El vídeo deja sitio a los mandos y a la línea de tiempo.</summary>
    void Colocar()
    {
        double ancho = ActualWidth, alto = ActualHeight;
        bool estrecha = ancho < 720;
        // Si no va a caber entero, se deja sitio a la barra.
        Contenido.Margin = new(12, 12, estrecha || alto < 660 ? 24 : 12, 12);
        ColHueco.Width = new(estrecha ? 0 : 20);
        ColPanel.Width = new(estrecha ? 0 : ancho < 900 ? 280 : 330);
        Grid.SetColumnSpan(Vista, estrecha ? 3 : 1);
        Grid.SetColumn(Panel, estrecha ? 0 : 2);
        Grid.SetColumnSpan(Panel, estrecha ? 3 : 1);
        Grid.SetRow(Panel, estrecha ? 1 : 0);
        Panel.Margin = new(0, estrecha ? 16 : 0, 0, 0);
        Titulo.FontSize = alto < 640 ? 22 : 26;
        double sitio = ancho - 12 - (estrecha ? 0 : ColPanel.Width.Value + 20);
        Pantalla.Height = Math.Max(150, Math.Min(sitio * 9 / 16, alto - 290));
    }

    void AlTeclear(object s, KeyEventArgs e)
    {
        if (modelo is null || e.OriginalSource is not Slider q) return;
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { modelo.Tocar.Execute(null); e.Handled = true; }
        // Con Mayúsculas, de décima en décima.
        else if (e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.Shift) { q.Value += e.Key == Key.Left ? -0.1 : 0.1; e.Handled = true; }
    }

    void AlMedir(object s, SizeChangedEventArgs e) => ((UIElement)s).Clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
    void AlVerAviso(object s, DependencyPropertyChangedEventArgs e) { if (e.NewValue is true) PantallaDescargar.Anunciar(s); }
}
