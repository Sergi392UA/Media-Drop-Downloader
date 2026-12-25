using System.IO;
using System.Runtime.InteropServices;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>
/// El arranque. Quien abre el .exe desde dentro del ZIP solo tiene el .exe: sin los .dll de al lado, WPF se cierra
/// sin decir nada. Por eso esto se comprueba antes de tocar nada de WPF, y se avisa con el cuadro de Windows.
/// </summary>
static class Programa
{
    static string Incompleto => Tr("A la aplicación le faltan archivos.\n\nExtrae el ZIP completo (botón derecho, «Extraer todo») y abre MediaDropDownloader.exe desde la carpeta extraída.");

    [STAThread]
    static int Main(string[] args)
    {
        Poner(null);
        string aqui = AppContext.BaseDirectory;
        // Lo primero, por si una actualización se cortó: de los archivos de al lado todavía no se puede fiar.
        if (args is [Relevo.Orden, var que, var quien]) return Relevo.Hacer(aqui, que, int.TryParse(quien, out int n) ? n : 0);
        if (args is not [Relevo.Probar])
        {
            var cambio = new Cambio(aqui);
            Arranque como;
            try { como = cambio.AlArrancar(args.Contains(Relevo.Recien)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { como = Arranque.Seguir; }
            if (como == Arranque.Salir || como == Arranque.Reparar && Relevo.Empezar(cambio, Relevo.Reparar)) return 0;
        }
        // Publicado va en un solo .exe; al desarrollar hay un MediaDropDownloader.dll y WPF sale del .NET instalado.
        bool publicado = !File.Exists(Path.Combine(aqui, "MediaDropDownloader.dll"));
        string[] deWpf = ["wpfgfx_cor3.dll", "PresentationNative_cor3.dll", "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "vcruntime140_cor3.dll"];
        if (publicado && !deWpf.All(f => File.Exists(Path.Combine(aqui, f)))) return args is [Relevo.Probar] ? 1 : Avisar(Incompleto);
        if (args is [Relevo.Probar]) return ProbarVentana();
        try { Ubicaciones.Buscar(); }
        catch (FileNotFoundException) { return Avisar(Incompleto); }
        return Abrir();
    }

    // Aparte, para que nada de WPF se cargue antes de comprobarlo.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Abrir()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>Dibuja algo con WPF sin enseñarlo: usa los .dll de al lado y las pantallas de verdad.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int ProbarVentana()
    {
        try
        {
            var app = new App(); // Sin Run no se ejecuta el arranque: no se tocan los datos.
            app.InitializeComponent();
            var b = new System.Windows.Controls.Button { Style = (System.Windows.Style)app.FindResource("Principal"), Content = Aplicacion };
            b.Measure(new(400, 100));
            b.Arrange(new(b.DesiredSize));
            new System.Windows.Media.Imaging.RenderTargetBitmap(400, 100, 96, 96, System.Windows.Media.PixelFormats.Pbgra32).Render(b);
            return b.ActualWidth > 50 ? Relevo.Bien : 1;
        }
        catch (Exception) { return 1; }
    }

    static int Avisar(string texto)
    {
        const uint Advertencia = 0x30, DeDerechaAIzquierda = 0x180000;
        MessageBoxW(0, texto, Aplicacion, Advertencia | (Actual.DeDerechaAIzquierda ? DeDerechaAIzquierda : 0));
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint ventana, string texto, string titulo, uint tipo);
}
