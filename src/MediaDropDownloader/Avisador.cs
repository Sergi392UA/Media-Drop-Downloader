using System.Runtime.InteropServices;

namespace MediaDropDownloader;

/// <summary>Aviso de Windows y parpadeo en la barra de tareas, para cuando la ventana no está a la vista.</summary>
static class Avisador
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Icono
    {
        public int Tamano; public nint Ventana; public int Id, Opciones, Mensaje; public nint Dibujo;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Ayuda;
        public int Estado, Mascara;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Texto;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Titulo;
        public int Tipo; public Guid Guid; public nint DibujoGrande;
    }
    [StructLayout(LayoutKind.Sequential)] struct Parpadeo { public int Tamano; public nint Ventana; public int Como, Veces, Cada; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int que, ref Icono i);
    [DllImport("user32.dll")] static extern nint LoadIconW(nint modulo, nint cual);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? modulo);
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Parpadeo p);

    /// <summary>Falso si Windows no lo acepta. Que lo acepte no asegura que se vea: puede estar en «No molestar».</summary>
    public static bool Mostrar(nint ventana, string titulo, string texto)
    {
        var p = new Parpadeo { Tamano = Marshal.SizeOf<Parpadeo>(), Ventana = ventana, Como = 2 | 12, Veces = 3 }; // Hasta que se abra la ventana.
        FlashWindowEx(ref p);
        var i = new Icono { Tamano = Marshal.SizeOf<Icono>(), Ventana = ventana, Id = 1, Opciones = 2 | 4 | 16, Dibujo = LoadIconW(GetModuleHandleW(null), 32512),
            Ayuda = Idiomas.Aplicacion, Titulo = titulo, Texto = texto, Tipo = 0 };
        if (!Shell_NotifyIconW(0, ref i)) return false;
        // Quita después el icono de al lado del reloj.
        _ = Task.Delay(TimeSpan.FromSeconds(12)).ContinueWith(_ => Shell_NotifyIconW(2, ref i), TaskScheduler.Default);
        return true;
    }
}
