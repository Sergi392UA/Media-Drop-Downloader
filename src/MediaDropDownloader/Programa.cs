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
    static int Main()
    {
        Poner(null);
        string aqui = AppContext.BaseDirectory;
        // Publicado va en un solo .exe; al desarrollar hay un MediaDropDownloader.dll y WPF sale del .NET instalado.
        bool publicado = !File.Exists(Path.Combine(aqui, "MediaDropDownloader.dll"));
        string[] deWpf = ["wpfgfx_cor3.dll", "PresentationNative_cor3.dll", "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "vcruntime140_cor3.dll"];
        if (publicado && !deWpf.All(f => File.Exists(Path.Combine(aqui, f)))) return Avisar(Incompleto);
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

    static int Avisar(string texto)
    {
        const uint Advertencia = 0x30, DeDerechaAIzquierda = 0x180000;
        MessageBoxW(0, texto, Aplicacion, Advertencia | (Actual.DeDerechaAIzquierda ? DeDerechaAIzquierda : 0));
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint ventana, string texto, string titulo, uint tipo);
}
