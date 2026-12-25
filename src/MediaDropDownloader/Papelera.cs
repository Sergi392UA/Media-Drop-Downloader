using System.Runtime.InteropServices;

namespace MediaDropDownloader;

/// <summary>Borra como el Explorador: a la Papelera, de donde se puede recuperar.</summary>
static class Papelera
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Operacion
    {
        public nint Ventana;
        public uint Que;
        public string De;
        public string? A;
        public ushort Opciones;
        [MarshalAs(UnmanagedType.Bool)] public bool Cancelada;
        public nint Nombres;
        public string? Titulo;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref Operacion o);

    const uint Borrar = 3;
    const ushort Callado = 0x4, SinConfirmar = 0x10, ConPapelera = 0x40, SinErrores = 0x400, AvisarSiEsParaSiempre = 0x4000;

    /// <summary>
    /// En las unidades sin Papelera, como muchos USB, Windows pregunta antes de borrar para siempre. Lo que no se
    /// haya podido borrar sigue en su sitio: hay que mirarlo después.
    /// </summary>
    public static void Enviar(nint ventana, IReadOnlyList<string> archivos)
    {
        if (archivos.Count == 0) return;
        var o = new Operacion
        {
            Ventana = ventana, Que = Borrar, De = string.Join('\0', archivos) + "\0\0",
            Opciones = Callado | SinConfirmar | ConPapelera | SinErrores | AvisarSiEsParaSiempre
        };
        _ = SHFileOperationW(ref o);
    }
}
