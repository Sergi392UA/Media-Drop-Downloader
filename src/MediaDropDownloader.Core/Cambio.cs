using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MediaDropDownloader.Core;

/// <summary>
/// Por dónde va. Hasta <see cref="Lista"/> no se ha tocado nada; en <see cref="Cambiando"/> y <see cref="Volviendo"/> puede haber
/// archivos de las dos versiones; en <see cref="Probando"/> está la nueva, pero todavía no se sabe si arranca.
/// </summary>
public enum PasoCambio { Lista, Cambiando, Probando, Volviendo, Hecha, Fallida, Vuelta }

/// <summary>
/// Se guarda en update/state.json. Lo leen y lo escriben las dos versiones: solo se le pueden añadir datos, nunca cambiar los que hay.
/// </summary>
public sealed record EstadoCambio(string De, string A, PasoCambio Paso)
{
    /// <summary>Lo guardado de la versión anterior, con su suma SHA-256.</summary>
    public Dictionary<string, string> Viejos { get; init; } = [];
    public List<string> Nuevos { get; init; } = [];
    public required RutaGuardada Datos { get; init; }
    /// <summary>Con qué se abrió la aplicación, para volver a abrirla igual.</summary>
    public List<string> Argumentos { get; init; } = [];
    /// <summary>Cuántas veces se ha abierto la nueva sin que llegara a confirmar que funciona.</summary>
    public int Intentos { get; init; }
    /// <summary>La nueva no ha llegado a funcionar: se deshace también lo que hubiera hecho en el historial y los ajustes.</summary>
    public bool ConDatos { get; init; }
    public MotivoFallo Motivo { get; init; }
}

public enum MotivoFallo { Ninguno, NoArranca, NoDeja, NoCoincide, SeCorto }

public enum Arranque { Seguir, Salir, Reparar }

/// <summary>
/// Cambia los archivos del programa por los de otra versión, y al revés. Cada archivo se cambia de golpe, y antes de empezar se apunta
/// lo que se va a hacer: se corte donde se corte, el programa se puede abrir y sabe volver a la versión anterior.
/// </summary>
/// <param name="raiz">La carpeta del programa.</param>
public sealed partial class Cambio(string raiz)
{
    public string Raiz { get; } = Path.GetFullPath(raiz);
    public string Carpeta => Path.Combine(Raiz, "update");
    public string Nueva => Path.Combine(Carpeta, "new");
    public string Anterior => Path.Combine(Carpeta, "previous");
    /// <summary>El historial y los ajustes de antes de actualizar.</summary>
    public string CopiaDatos => Path.Combine(Carpeta, "previous-data");
    public string Firma => Path.Combine(Carpeta, "new.sig");
    string Archivo => Path.Combine(Carpeta, "state.json");
    static readonly string[] DeDatos = ["history.db", "settings.json"];

    static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Solo en las pruebas: se llama antes de cada paso que toca el disco, para cortar ahí.</summary>
    internal Action<string>? AntesDe { get; set; }
    internal TimeSpan Espera { get; set; } = TimeSpan.FromMilliseconds(250);
    /// <summary>Esperar a que cada archivo llegue al disco. Las pruebas no cortan la luz de verdad y van mucho más rápido sin ello.</summary>
    internal bool Volcar { get; set; } = true;

    public EstadoCambio? Leer()
    {
        try { return JsonSerializer.Deserialize<EstadoCambio>(File.ReadAllText(Archivo), Formato); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void Escribir(EstadoCambio e)
    {
        Directory.CreateDirectory(Carpeta);
        AntesDe?.Invoke("apuntar " + e.Paso);
        using (var f = new FileStream(Archivo + ".new", FileMode.Create)) { JsonSerializer.Serialize(f, e, Formato); f.Flush(Volcar); }
        Reemplazar(Archivo + ".new", Archivo);
    }

    // ---------- Preparar ----------

    /// <summary>Guarda el programa que hay ahora. Lo que no es suyo no se mira, salvo que la versión nueva vaya a poner algo con el mismo nombre.</summary>
    public Dictionary<string, string> GuardarPrograma(IEnumerable<string> nuevos)
    {
        // Lo primero, dejar de contar con la copia de la vez anterior: si se corta aquí, al abrir se tira todo y ya está.
        AntesDe?.Invoke("quitar state.json");
        Insistir(() => File.Delete(Archivo));
        Borrar(CopiaDatos);
        Borrar(Anterior);
        var r = new Dictionary<string, string>();
        foreach (var n in Paquete.Propios.Union(nuevos, StringComparer.OrdinalIgnoreCase).Where(n => File.Exists(Path.Combine(Raiz, n))))
        {
            string suma = Paquete.SumaDe(Path.Combine(Raiz, n));
            Copiar(Path.Combine(Raiz, n), Path.Combine(Anterior, n));
            if (Paquete.SumaDe(Path.Combine(Anterior, n)) != suma) throw new IOException("La copia no ha salido igual: " + n);
            r[n] = suma;
        }
        return r;
    }

    /// <summary>Si la versión guardada sigue entera y se puede volver a ella.</summary>
    public bool SePuedeVolver(EstadoCambio e) => e.Viejos.ContainsKey(Paquete.Programa) && e.Viejos.All(v => Paquete.Admitido(v.Key) && File.Exists(Path.Combine(Anterior, v.Key)) && Paquete.SumaDe(Path.Combine(Anterior, v.Key)) == v.Value);

    /// <summary>Con la aplicación cerrada: es la última foto de los datos.</summary>
    public void CopiarDatos(string datos)
    {
        // Con un diario al lado, la base no está cerrada: vale la copia que se hizo antes, con la aplicación abierta.
        if (new FileInfo(Path.Combine(datos, "history.db-journal")) is { Exists: true, Length: > 0 }) return;
        foreach (var f in DeDatos.Where(f => File.Exists(Path.Combine(datos, f))))
        {
            Copiar(Path.Combine(datos, f), Path.Combine(CopiaDatos, f + ".new"));
            Reemplazar(Path.Combine(CopiaDatos, f + ".new"), Path.Combine(CopiaDatos, f));
        }
    }

    // ---------- Cambiar ----------

    /// <summary>Pone la versión nueva. Lo que falle se lanza como excepción, y entonces hay que llamar a <see cref="Deshacer"/>.</summary>
    public EstadoCambio Poner(EstadoCambio e, Paquete p)
    {
        Escribir(e = e with { Paso = PasoCambio.Cambiando, Nuevos = [.. p.Archivos.Select(a => a.Nombre)] });
        // El programa, el último: hasta entonces el que se abre es el que sabe volver atrás.
        foreach (var a in p.Archivos.OrderBy(a => a.Nombre == Paquete.Programa)) Traer(Nueva, a.Nombre, a.Sha256);
        foreach (var n in e.Viejos.Keys.Except(e.Nuevos, StringComparer.OrdinalIgnoreCase)) Quitar(n);
        Escribir(e = e with { Paso = PasoCambio.Probando });
        return e;
    }

    /// <summary>Vuelve a la versión guardada, desde cualquier punto. Se puede cortar y repetir.</summary>
    public EstadoCambio Deshacer(EstadoCambio e, PasoCambio acaba)
    {
        Escribir(e = e with { Paso = PasoCambio.Volviendo });
        foreach (var (n, suma) in e.Viejos.OrderBy(v => v.Key == Paquete.Programa)) Traer(Anterior, n, suma);
        foreach (var n in e.Nuevos.Where(Paquete.Admitido).Except(e.Viejos.Keys, StringComparer.OrdinalIgnoreCase)) Quitar(n);
        // Lo que se quedó preparado al lado cuando se cortó.
        foreach (var n in e.Viejos.Keys.Union(e.Nuevos.Where(Paquete.Admitido))) Quitar(AlLado(n));
        if (e.ConDatos) RestaurarDatos(e.Datos.Resolver(Raiz));
        Escribir(e = e with { Paso = acaba });
        return e;
    }

    void RestaurarDatos(string datos)
    {
        foreach (var f in DeDatos.Where(f => File.Exists(Path.Combine(CopiaDatos, f))))
        {
            string a = Path.Combine(datos, f);
            Copiar(Path.Combine(CopiaDatos, f), a + ".new");
            // Un diario a medias es de la otra base: aplicado a esta, la estropearía.
            if (f == "history.db") foreach (var x in new[] { "-journal", "-wal", "-shm" }) { AntesDe?.Invoke("quitar " + f + x); File.Delete(a + x); }
            Reemplazar(a + ".new", a);
        }
    }

    /// <summary>El archivo se prepara al lado y se pone de golpe en el sitio del otro. Lo que ya está bien no se toca.</summary>
    void Traer(string de, string nombre, string suma)
    {
        string a = Path.Combine(Raiz, nombre), medio = AlLado(a);
        if (File.Exists(a) && Paquete.SumaDe(a) == suma) return;
        Copiar(Path.Combine(de, nombre), medio);
        if (Paquete.SumaDe(medio) != suma) throw new InvalidDataException("No coincide: " + nombre);
        Reemplazar(medio, a);
    }

    // Acaba en .exe para que, en un disco sin cambios de golpe (un USB en FAT), haya siempre algo que se pueda abrir.
    static string AlLado(string a) => a[..^Path.GetExtension(a).Length] + ".new" + Path.GetExtension(a);

    void Quitar(string nombre) { AntesDe?.Invoke("quitar " + nombre); Insistir(() => File.Delete(Path.Combine(Raiz, nombre))); }

    void Copiar(string de, string a)
    {
        AntesDe?.Invoke("copiar " + Path.GetFileName(a));
        Directory.CreateDirectory(Path.GetDirectoryName(a)!);
        Insistir(() =>
        {
            using var x = new FileStream(de, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var y = new FileStream(a, FileMode.Create);
            AntesDe?.Invoke("a medias " + Path.GetFileName(a));
            x.CopyTo(y, 1 << 20);
            y.Flush(Volcar); // Hasta el disco: si se va la luz, lo que está en su sitio está entero.
        });
    }

    void Reemplazar(string de, string a)
    {
        AntesDe?.Invoke("poner " + Path.GetFileName(a));
        Insistir(() =>
        {
            if (File.Exists(a) && File.GetAttributes(a).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(a, FileAttributes.Normal);
            if (!MoveFileExW(de, a, Volcar ? 1u | 8 : 1)) throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message);
        });
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string de, string a, uint como);

    /// <summary>El antivirus puede tener cogido un momento lo que se acaba de escribir.</summary>
    void Insistir(Action hacer)
    {
        for (int i = 0; ; i++)
        {
            try { hacer(); return; }
            catch (Exception e) when (i < 40 && e is IOException or UnauthorizedAccessException && e is not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(Espera); }
        }
    }

    // ---------- Al abrir ----------

    /// <summary>Mientras alguien tiene abierta «swap», se están cambiando los archivos. Mientras tiene «prepare», una ventana la está bajando.</summary>
    public FileStream? Coger(string cual = "swap")
    {
        try { Directory.CreateDirectory(Carpeta); return new(Path.Combine(Carpeta, cual + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool Cogida(string cual) => File.Exists(Path.Combine(Carpeta, cual + ".lock"));

    /// <summary>Lo primero que hace el programa. Decide si puede seguir o antes hay que arreglar un cambio que se cortó.</summary>
    /// <param name="recien">Lo ha abierto quien hace el cambio, para ver si funciona.</param>
    public Arranque AlArrancar(bool recien)
    {
        if (!Directory.Exists(Carpeta)) return Arranque.Seguir;
        if (recien) return Arranque.Seguir;
        using (var c = Coger()) if (c is null && Cogida("swap")) return Arranque.Salir; // Se está cambiando ahora mismo.
        using (var c = Coger("prepare")) if (c is null && Cogida("prepare")) return Arranque.Seguir; // Otra ventana la está bajando.
        var e = Leer();
        bool puede = e != null && File.Exists(Path.Combine(Anterior, Paquete.Programa));
        switch (e?.Paso)
        {
            case PasoCambio.Cambiando or PasoCambio.Volviendo when puede: return Arranque.Reparar;
            case PasoCambio.Probando when puede:
                if (e.Intentos > 0) return Arranque.Reparar;
                Escribir(e with { Intentos = 1 });
                return Arranque.Seguir;
            case PasoCambio.Hecha or PasoCambio.Probando: Borrar(Nueva); break;
            // Ya está puesta la de siempre: su copia no hace falta. Lo que pasó se sigue pudiendo contar.
            case PasoCambio.Fallida or PasoCambio.Vuelta: Borrar(Nueva); Borrar(Anterior); Borrar(CopiaDatos); break;
            default: Borrar(Carpeta); break; // Se cortó antes de tocar nada.
        }
        return Arranque.Seguir;
    }

    /// <summary>La versión nueva ya ha enseñado su ventana.</summary>
    public void Confirmar() { if (Leer() is { Paso: PasoCambio.Probando } e) Escribir(e with { Paso = PasoCambio.Hecha }); }

    /// <summary>Quita la copia de la versión anterior y todo lo apuntado.</summary>
    public void Olvidar() => Borrar(Carpeta);

    static void Borrar(string carpeta)
    {
        for (int i = 0; i < 8; i++)
        {
            try { if (Directory.Exists(carpeta)) Directory.Delete(carpeta, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}
