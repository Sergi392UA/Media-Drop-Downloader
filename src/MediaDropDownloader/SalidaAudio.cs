using System.IO;
using System.Runtime.InteropServices;

namespace MediaDropDownloader;

/// <summary>
/// Pone sonido en los altavoces con las funciones de siempre de Windows (waveOut), sin bibliotecas añadidas. Se llena
/// parada y empieza cuando se le dice, para ir a la vez que la imagen. Si no hay altavoces, no suena y nada más.
/// </summary>
sealed class SalidaAudio : IDisposable
{
    const int Trozo = 17640, Trozos = 5; // Décimas de segundo a 44.100 Hz, 16 bits y dos canales.
    const uint AlAvisar = 0x50000, Hecho = 1;
    static readonly int Cabeza = Marshal.SizeOf<Cabecera>();
    readonly AutoResetEvent aviso;
    readonly IntPtr memoria;
    readonly IntPtr asa;

    SalidaAudio(IntPtr asa, AutoResetEvent aviso)
    {
        (this.asa, this.aviso) = (asa, aviso);
        memoria = Marshal.AllocHGlobal((Cabeza + Trozo) * Trozos);
        for (int i = 0; i < Trozos; i++)
        {
            Marshal.StructureToPtr(new Cabecera { Datos = Sitio(i) + Cabeza, Largo = Trozo }, Sitio(i), false);
            _ = waveOutPrepareHeader(asa, Sitio(i), Cabeza);
        }
    }

    public static SalidaAudio? Abrir()
    {
        var formato = new Formato { Tipo = 1, Canales = 2, Muestras = 44100, PorSegundo = 176400, Bloque = 4, Bits = 16 };
        var aviso = new AutoResetEvent(false);
        if (waveOutOpen(out var asa, -1, ref formato, aviso.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, AlAvisar) != 0) { aviso.Dispose(); return null; }
        _ = waveOutPause(asa);
        return new(asa, aviso);
    }

    IntPtr Sitio(int i) => memoria + i * (Cabeza + Trozo);
    bool Libre(int i) => (Marshal.ReadInt32(Sitio(i), (int)Marshal.OffsetOf<Cabecera>(nameof(Cabecera.Estado))) & (Hecho | 0x10)) != 0x10;

    /// <summary>Lee hasta que se acabe o se cancele. Avisa cuando ya tiene bastante para empezar a sonar.</summary>
    public async Task Tocar(Stream de, Action preparada, CancellationToken cancelar)
    {
        var b = new byte[Trozo];
        int escritos = 0;
        for (int i = 0; ; i = (i + 1) % Trozos)
        {
            int n = await de.ReadAtLeastAsync(b, Trozo, false, cancelar);
            if (n == 0) break;
            while (!Libre(i)) { cancelar.ThrowIfCancellationRequested(); aviso.WaitOne(50); }
            Marshal.Copy(b, 0, Sitio(i) + Cabeza, n);
            Marshal.WriteInt32(Sitio(i), (int)Marshal.OffsetOf<Cabecera>(nameof(Cabecera.Largo)), n);
            if (waveOutWrite(asa, Sitio(i), Cabeza) != 0) break; // Se han desconectado los auriculares.
            if (++escritos == Trozos - 1) preparada();
        }
        preparada();
        for (int i = 0; i < Trozos; i++) while (!Libre(i)) { cancelar.ThrowIfCancellationRequested(); aviso.WaitOne(50); }
    }

    public void Empezar() => _ = waveOutRestart(asa);

    public void Dispose()
    {
        _ = waveOutReset(asa);
        for (int i = 0; i < Trozos; i++) _ = waveOutUnprepareHeader(asa, Sitio(i), Cabeza);
        _ = waveOutClose(asa);
        Marshal.FreeHGlobal(memoria);
        aviso.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] struct Cabecera { public IntPtr Datos; public int Largo, Grabado; public IntPtr Usuario; public uint Estado, Vueltas; public IntPtr Siguiente, Reservado; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Formato { public ushort Tipo, Canales; public uint Muestras, PorSegundo; public ushort Bloque, Bits, Mas; }
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr asa, int cual, ref Formato formato, IntPtr aviso, IntPtr dato, uint como);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr asa, IntPtr cabecera, int largo);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr asa, IntPtr cabecera, int largo);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr asa, IntPtr cabecera, int largo);
    [DllImport("winmm.dll")] static extern int waveOutPause(IntPtr asa);
    [DllImport("winmm.dll")] static extern int waveOutRestart(IntPtr asa);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr asa);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr asa);
}
