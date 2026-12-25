using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Una carpeta nueva con el motor simulado puesto en el lugar de los de verdad.</summary>
public sealed class BancoDePruebas : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("lecciones ñ ").FullName;
    public Motores Motores { get; }
    public string Destino => Path.Combine(raiz, "destino");
    public string Bin => Path.Combine(raiz, "bin");
    /// <summary>Navegadores inventados: las pruebas nunca miran los de quien las ejecuta.</summary>
    public string Navegadores => Path.Combine(raiz, "navegadores");
    public string Firefox => Path.Combine(Navegadores, "firefox");
    public string Datos => Path.Combine(raiz, "data");

    public BancoDePruebas()
    {
        Directory.CreateDirectory(Bin);
        foreach (var f in Directory.EnumerateFiles(AppContext.BaseDirectory, "FakeEngine.*"))
            File.Copy(f, Path.Combine(Bin, Path.GetFileName(f)));
        foreach (var m in new[] { "yt-dlp", "gallery-dl" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, "FakeEngine.exe"), Path.Combine(Bin, m + ".exe"));
        Motores = new(new Ubicaciones(Bin, Datos), SinPausas());
    }

    public Task<Busqueda> Buscar(string caso) => Motores.Buscar(new Uri("https://falso.test/" + caso));

    /// <summary>Si se pone antes de usar los servicios, de dónde saca la aplicación sus versiones nuevas.</summary>
    public ActualizadorApp? Version { get; init; }
    Servicios? servicios;
    /// <summary>Lo que usan las pantallas. Se crea la primera vez que se pide.</summary>
    public Servicios Servicios => servicios ??= new(new Ubicaciones(Bin, Datos), Destino, carpetaNavegadores: Navegadores, freno: SinPausas(), version: Version);
    static FrenoRedes SinPausas() => new(pausa: TimeSpan.FromMilliseconds(5));

    /// <summary>Como cerrar la aplicación y volver a abrirla, con los mismos datos.</summary>
    public Servicios Reabrir() { servicios?.Motores.Ejecutor.Cerrar().Wait(); servicios?.Dispose(); servicios = null; return Servicios; }

    /// <summary>Pone el motor simulado en el lugar de FFmpeg, que entonces solo copia.</summary>
    public void PonerFfmpeg() => File.Copy(Path.Combine(AppContext.BaseDirectory, "FakeEngine.exe"), Path.Combine(Bin, "ffmpeg.exe"), true);
    public string[] Llamadas() => File.Exists(Path.Combine(Bin, "llamadas.txt")) ? File.ReadAllLines(Path.Combine(Bin, "llamadas.txt")) : [];

    /// <summary>Como al cerrar la aplicación: antes se espera a los motores que sigan leyendo algo.</summary>
    public void Dispose() { servicios?.Motores.Ejecutor.Cerrar().Wait(); servicios?.Dispose(); Directory.Delete(raiz, true); }
}
