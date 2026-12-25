using System.ComponentModel;
using System.Diagnostics;

namespace MediaDropDownloader.Core;

/// <summary>
/// Quien cambia los archivos con la aplicación cerrada. Es siempre la versión anterior, la que se sabe que funciona, abierta desde
/// update/previous sin ventana. Estas órdenes las usan versiones distintas entre sí: no se les puede cambiar el nombre.
/// </summary>
public static class Relevo
{
    public const string Orden = "--update-step", Aplicar = "apply", Volver = "back", Reparar = "repair", Recien = "--just-updated", Probar = "--self-test";
    /// <summary>Lo que contesta «--self-test» si todo va bien.</summary>
    public const int Bien = 42;

    static string Principal(Cambio c) => Path.Combine(c.Raiz, Paquete.Programa);

    /// <summary>Otras ventanas de esta misma copia.</summary>
    public static IEnumerable<int> Abiertas(string raiz)
    {
        string este = Path.GetFullPath(Path.Combine(raiz, Paquete.Programa));
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Paquete.Programa)))
            using (p) if (p.Id != Environment.ProcessId && string.Equals(Ruta(p), este, StringComparison.OrdinalIgnoreCase)) yield return p.Id;
    }
    static string? Ruta(Process p) { try { return p.MainModule?.FileName; } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return null; } }

    /// <summary>Lo abre y espera a que se haga cargo. Desde ese momento, quien lo ha abierto tiene que cerrarse.</summary>
    public static bool Empezar(Cambio c, string que)
    {
        try
        {
            using var x = Process.Start(new ProcessStartInfo(Path.Combine(c.Anterior, Paquete.Programa), [Orden, que, Environment.ProcessId.ToString()]) { UseShellExecute = false, WorkingDirectory = c.Raiz });
            for (int i = 0; x != null && i < 600 && !x.HasExited; i++)
            {
                using (var libre = c.Coger()) if (libre is null && c.Cogida("swap")) return true;
                Thread.Sleep(100);
            }
            try { x?.Kill(true); } catch (InvalidOperationException) { }
        }
        catch (Exception e) when (e is Win32Exception or IOException) { }
        return false;
    }

    /// <summary>El trabajo entero, ya en la copia guardada.</summary>
    public static int Hacer(string carpeta, string que, int quien)
    {
        // Solo desde su sitio: update\previous, dentro de la carpeta del programa.
        var c = new Cambio(Path.Combine(carpeta, "..", ".."));
        if (!Path.GetFullPath(carpeta).TrimEnd('\\').Equals(c.Anterior, StringComparison.OrdinalIgnoreCase)) return 1;
        FileStream? cerrojo = null;
        for (int i = 0; i < 50 && cerrojo is null; i++) { cerrojo = c.Coger(); if (cerrojo is null) Thread.Sleep(100); }
        if (cerrojo is null || c.Leer() is not { } e) { cerrojo?.Dispose(); return 1; }
        Esperar(quien, Principal(c));
        bool bien = false;
        try
        {
            if (que == Aplicar && e.Paso == PasoCambio.Lista) { if (PonerNueva(c, e)) return 0; bien = true; } // Si va bien, la nueva ya está abierta.
            else if (que == Volver && c.SePuedeVolver(e)) { c.Deshacer(e with { ConDatos = false, Motivo = MotivoFallo.Ninguno }, PasoCambio.Vuelta); bien = true; }
            else if (que == Reparar) { Arreglar(c, e); bien = true; }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException) { }
        finally { cerrojo.Dispose(); }
        // Si no se ha podido dejar bien, se abre como esté y se vuelve a intentar la próxima vez.
        Abrir(c, e, bien ? [] : [Recien])?.Dispose();
        return bien ? 0 : 1;
    }

    internal static EstadoCambio Arreglar(Cambio c, EstadoCambio e) =>
        e is { Paso: PasoCambio.Volviendo, Motivo: MotivoFallo.Ninguno } ? c.Deshacer(e, PasoCambio.Vuelta)
        : c.Deshacer(e with { ConDatos = e.ConDatos || e.Paso == PasoCambio.Probando, Motivo = e.Motivo is MotivoFallo.Ninguno ? e.Paso == PasoCambio.Probando ? MotivoFallo.NoArranca : MotivoFallo.SeCorto : e.Motivo }, PasoCambio.Fallida);

    /// <summary>Verdadero si la nueva está puesta y ha enseñado su ventana. Si no, deja la de antes y la abre.</summary>
    static bool PonerNueva(Cambio c, EstadoCambio e)
    {
        try
        {
            var p = Paquete.Leer(File.ReadAllText(c.Firma), Paquete.Clave);
            if (p is null || p.Version != e.A || !Actualizador.EsPosterior(e.A, e.De)) throw new InvalidDataException();
            c.CopiarDatos(e.Datos.Resolver(c.Raiz));
            e = c.Poner(e, p);
            using var x = Abrir(c, e, [Recien]);
            for (var fin = DateTime.UtcNow.AddSeconds(90); x != null && DateTime.UtcNow < fin; Thread.Sleep(200))
            {
                if (c.Leer()?.Paso == PasoCambio.Hecha) return true;
                if (x.HasExited) break;
            }
            if (c.Leer()?.Paso == PasoCambio.Hecha) return true;
            try { x?.Kill(true); x?.WaitForExit(10000); } catch (Exception k) when (k is InvalidOperationException or Win32Exception) { }
            e = e with { ConDatos = true, Motivo = MotivoFallo.NoArranca };
        }
        catch (InvalidDataException) { e = e with { Motivo = MotivoFallo.NoCoincide }; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { e = e with { Motivo = MotivoFallo.NoDeja }; }
        c.Deshacer(e with { Nuevos = c.Leer()?.Nuevos ?? e.Nuevos }, PasoCambio.Fallida);
        return false;
    }

    static Process? Abrir(Cambio c, EstadoCambio e, string[] mas)
    {
        try { return Process.Start(new ProcessStartInfo(Principal(c), [.. e.Argumentos, .. mas]) { UseShellExecute = false, WorkingDirectory = c.Raiz }); }
        catch (Win32Exception) { return null; }
    }

    static void Esperar(int quien, string programa)
    {
        try
        {
            using var p = Process.GetProcessById(quien);
            // Windows reutiliza los números: si ya es de otro programa, no hay nada que esperar.
            if (string.Equals(Ruta(p), programa, StringComparison.OrdinalIgnoreCase)) p.WaitForExit(60000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
    }
}
