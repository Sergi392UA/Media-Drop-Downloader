using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace MediaDropDownloader;

public partial class VentanaPrincipal : Window
{
    readonly ModeloPrincipal modelo;
    readonly Action<int, int> alTerminar;
    bool cerrada, sinPreguntar;

    public VentanaPrincipal(ModeloPrincipal modelo)
    {
        InitializeComponent();
        PonerIdioma(this);
        // De los tamaños que lleva el .ico se elige el justo: encoger el grande lo deja borroso.
        Icono.Source = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/MediaDropDownloader;component/Images/icon.ico"), default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad)
            .Frames.Where(f => f.PixelWidth >= 32).MinBy(f => f.PixelWidth);
        DataContext = this.modelo = modelo;
        modelo.Descargar.ElegirCarpeta = modelo.Ajustes.ElegirCarpeta = () =>
        {
            var d = new OpenFolderDialog { Title = Tr("Elige dónde guardar") };
            return d.ShowDialog(this) == true ? d.FolderName : null;
        };
        modelo.Ajustes.ElegirArchivo = () =>
        {
            var d = new OpenFileDialog { Title = Tr("Elige tu archivo de cookies"), Filter = Tr("Archivo de cookies") + " (*.txt)|*.txt|" + Tr("Todos los archivos") + "|*.*" };
            return d.ShowDialog(this) == true ? d.FileName : null;
        };
        modelo.Ajustes.Version.ElegirCarpeta = () =>
        {
            var d = new OpenFolderDialog { Title = Tr("Elige la carpeta de la otra versión") };
            return d.ShowDialog(this) == true ? d.FolderName : null;
        };
        modelo.Ajustes.Version.Cerrar = () => { sinPreguntar = true; Close(); };
        modelo.Ajustes.Version.Confirmar = modelo.Descargar.Confirmar = modelo.Historial.Confirmar = (titulo, texto, boton) => Dialogo.Preguntar(this, titulo, texto, boton);
        modelo.Historial.Etiquetas.ElegirImagen = () =>
        {
            var d = new OpenFileDialog { Title = Tr("Elige la carátula"), Filter = Tr("Imágenes") + " (*.jpg, *.png, *.webp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
            return d.ShowDialog(this) == true ? d.FileName : null;
        };
        modelo.Historial.PedirNombre = (titulo, valor) => Dialogo.Pedir(this, titulo, valor, Tr("Guardar"));
        modelo.Historial.ALaPapelera = f => Papelera.Enviar(new System.Windows.Interop.WindowInteropHelper(this).Handle, f);
        alTerminar = (bien, mal) =>
        {
            if (!modelo.Ajustes.AvisarAlTerminar || IsActive) return;
            bool visto = Avisador.Mostrar(new System.Windows.Interop.WindowInteropHelper(this).Handle, Tr("Descargas terminadas"),
                Cuantos(bien, "Una descarga guardada.", "{0} descargas guardadas.") + (mal > 0 ? " " + Cuantos(mal, "Una con problemas.", "{0} con problemas.") : ""));
            if (!visto) modelo.Anotar("Windows no ha aceptado el aviso de cola terminada");
        };
        modelo.Descargar.AlTerminarCola += alTerminar;
        // En pantallas pequeñas o con mucho escalado, que no se salga.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            // Windows saca un poco del borde fuera de la pantalla al maximizar.
            Raiz.Margin = new Thickness(max ? 7 : 0);
            BotonMax.Content = FindResource(max ? "IcoRest" : "IcoMax");
            System.Windows.Automation.AutomationProperties.SetName(BotonMax, max ? Tr("Restaurar") : Tr("Maximizar"));
        };
        Loaded += (_, _) => { if (modelo.EnDescargar) Pantalla.Enfocar(); };
    }

    /// <summary>El árabe va de derecha a izquierda; Language decide qué letra usa Windows en chino, hindi o bengalí.</summary>
    internal static void PonerIdioma(Window v)
    {
        v.FlowDirection = Actual.DeDerechaAIzquierda ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // En árabe no: WPF pondría delante el número con el que acaba un título en letra latina.
        if (!Actual.DeDerechaAIzquierda) v.Language = System.Windows.Markup.XmlLanguage.GetLanguage(Cultura.IetfLanguageTag);
    }

    /// <summary>Abre otra ventana igual en el idioma nuevo y cierra esta. Las descargas siguen: son de los modelos, no de la ventana.</summary>
    internal VentanaPrincipal Rehacer()
    {
        bool max = WindowState == WindowState.Maximized;
        var sitio = RestoreBounds;
        modelo.Descargar.AlTerminarCola -= alTerminar;
        DataContext = null; // Para que las listas de esta ventana no toquen lo elegido.
        modelo.CambiarIdioma();
        var nueva = new VentanaPrincipal(modelo) { WindowStartupLocation = WindowStartupLocation.Manual, Left = sitio.Left, Top = sitio.Top, Width = sitio.Width, Height = sitio.Height, ShowActivated = ShowActivated, ShowInTaskbar = ShowInTaskbar };
        nueva.Show();
        if (max) nueva.WindowState = WindowState.Maximized;
        // Se ha cambiado desde Ajustes: el teclado sigue donde estaba.
        nueva.Dispatcher.InvokeAsync(nueva.PAjustes.EnfocarIdioma, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        cerrada = true;
        Close();
        return nueva;
    }

    void AlCerrar(object s, RoutedEventArgs e) => Close();
    void AlMinimizar(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void AlMaximizar(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (cerrada) return;
        e.Cancel = true;
        if (!sinPreguntar && modelo.Descargar.Cola.SeCortaria && !Dialogo.Preguntar(this, Tr("¿Cerrar la aplicación?"), modelo.Descargar.Cola.HayGrabaciones ? Tr("Se está grabando un directo. Si cierras, se guarda lo grabado. Con las demás descargas podrás seguir al volver a abrir.") : Tr("Hay descargas sin terminar. Podrás seguir con ellas al volver a abrir; lo que esté a medias empezará de nuevo."), Tr("Cerrar"))) return;
        IsEnabled = false;
        await modelo.Cerrar();
        cerrada = true;
        // Close no se puede llamar mientras Windows todavía está cerrando la ventana.
        _ = Dispatcher.BeginInvoke(Close);
    }
}
