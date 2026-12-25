using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>
/// Reproduce una vista previa: FFmpeg da las imágenes y el sonido, y aquí se enseñan a su hora. Se usa desde el hilo de la
/// ventana, y en él avisa.
/// </summary>
public sealed class Reproductor(VistaPrevia v, bool conSonido = true) : IDisposable
{
    CancellationTokenSource? tocando;
    readonly CancellationTokenSource fin = new();
    double? pedida;
    bool buscando;

    public double Posicion { get; private set; }
    public double Dura => v.Segundos;
    public bool Sonando => tocando != null;
    /// <summary>Hay otra imagen que enseñar. Solo vale mientras dura la llamada: después esa memoria se usa para la siguiente.</summary>
    public event Action<byte[]>? AlPintar;
    public event Action? Cambio;

    /// <summary>Se para y enseña lo que hay en ese segundo. Si llegan muchos seguidos, como al arrastrar, se salta los de en medio.</summary>
    public async void Ir(double segundo)
    {
        Parar();
        Posicion = Math.Clamp(segundo, 0, v.Segundos);
        Cambio?.Invoke();
        if (!v.HayImagen) return;
        pedida = Posicion;
        if (buscando) return;
        buscando = true;
        try
        {
            while (pedida is { } s && !fin.IsCancellationRequested)
            {
                pedida = null;
                var b = await v.Imagen(s, fin.Token);
                // Si mientras tanto se ha puesto en marcha, esta ya llega tarde.
                if (b != null && !Sonando && !fin.IsCancellationRequested) AlPintar?.Invoke(b);
            }
        }
        catch (OperationCanceledException) { }
        finally { buscando = false; }
    }

    /// <summary>Reproduce desde donde está hasta donde se diga.</summary>
    public async void Tocar(double hasta)
    {
        Parar();
        pedida = null;
        var este = tocando = CancellationTokenSource.CreateLinkedTokenSource(fin.Token);
        Cambio?.Invoke();
        try { await Seguir(Posicion, Math.Min(hasta, v.Segundos), este.Token); }
        catch (OperationCanceledException) { }
        este.Cancel();
        if (tocando != este) return;
        tocando = null;
        Cambio?.Invoke();
    }

    async Task Seguir(double desde, double hasta, CancellationToken t)
    {
        // Unas pocas imágenes por delante. Las que ya se han enseñado se aprovechan: son casi un mega cada una.
        var cola = Channel.CreateBounded<byte[]>(8);
        var imagenes = v.HayImagen ? Task.Run(async () =>
        {
            try { await v.Imagenes(desde, () => ArrayPool<byte>.Shared.Rent(VistaPrevia.Bytes), (b, x) => cola.Writer.WriteAsync(b, x), t); }
            finally { cola.Writer.TryComplete(); }
        }, t) : Task.CompletedTask;
        SalidaAudio? altavoz = null;
        var lista = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sonido = conSonido && v.HaySonido ? Task.Run(async () =>
        {
            using var a = SalidaAudio.Abrir();
            if (a is null) { lista.TrySetResult(); return; }
            altavoz = a;
            try { await v.Sonido(desde, (s, x) => a.Tocar(s, () => lista.TrySetResult(), x), t); }
            finally { altavoz = null; lista.TrySetResult(); }
        }, t) : Task.CompletedTask;
        if (sonido.IsCompleted) lista.TrySetResult();

        try
        {
            if (v.HayImagen) await cola.Reader.WaitToReadAsync(t);
            await lista.Task.WaitAsync(t);
            altavoz?.Empezar();
            var reloj = Stopwatch.StartNew();
            for (long siguiente = 0; ; )
            {
                double va = reloj.Elapsed.TotalSeconds;
                Posicion = Math.Min(desde + va, hasta);
                // De las que ya tocaban, solo se enseña la última.
                byte[]? b = null;
                while (siguiente <= va * VistaPrevia.PorSegundo && cola.Reader.TryRead(out var otra)) { if (b != null) ArrayPool<byte>.Shared.Return(b); b = otra; siguiente++; }
                if (b != null) { AlPintar?.Invoke(b); ArrayPool<byte>.Shared.Return(b); }
                Cambio?.Invoke();
                if (Posicion >= hasta) return;
                await Task.Delay(15, t);
            }
        }
        finally
        {
            // Quien llama cancela enseguida; aquí solo se recoge lo que digan los que estaban leyendo.
            _ = Task.WhenAll(imagenes, sonido).ContinueWith(x => _ = x.Exception, TaskScheduler.Default);
        }
    }

    public void Pausar()
    {
        if (!Sonando) return;
        Parar();
        Cambio?.Invoke();
    }

    void Parar() { tocando?.Cancel(); tocando = null; }

    public void Dispose() { Parar(); fin.Cancel(); v.Dispose(); }
    internal Task Borrada => v.Borrada;
}
