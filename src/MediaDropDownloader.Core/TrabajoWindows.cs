using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MediaDropDownloader.Core;

/// <summary>
/// Job Object: un grupo de procesos que Windows cierra entero cuando se cierra el grupo, incluidos
/// los procesos hijos del motor y también si la app se cuelga o la matan (lección 4).
/// </summary>
sealed class TrabajoWindows : IDisposable
{
    readonly SafeFileHandle asa;

    public TrabajoWindows()
    {
        asa = CreateJobObjectW(IntPtr.Zero, null);
        if (asa.IsInvalid) throw new Win32Exception();
        var info = new LimitesAmpliados();
        info.Basicos.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (!SetInformationJobObject(asa, 9, ref info, (uint)Marshal.SizeOf<LimitesAmpliados>()))
            throw new Win32Exception();
    }

    public void Agregar(Process p)
    {
        if (!AssignProcessToJobObject(asa, p.SafeHandle) && !p.HasExited) throw new Win32Exception();
    }

    public void CerrarTodo() => TerminateJobObject(asa, 1);

    public void Dispose() => asa.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    struct LimitesBasicos
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LimitesAmpliados
    {
        public LimitesBasicos Basicos;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObjectW(IntPtr atributos, string? nombre);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(SafeFileHandle trabajo, int clase, ref LimitesAmpliados info, uint tamano);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle trabajo, SafeProcessHandle proceso);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateJobObject(SafeFileHandle trabajo, uint codigo);
}
