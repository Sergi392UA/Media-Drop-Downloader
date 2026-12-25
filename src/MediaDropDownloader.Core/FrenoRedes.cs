using System.Collections.Concurrent;

namespace MediaDropDownloader.Core;

/// <summary>Cuando una red contesta «demasiadas peticiones», no se le pide nada más durante un rato.</summary>
/// <param name="pausa">Lo mínimo entre dos peticiones seguidas de una lista a la misma red.</param>
public sealed class FrenoRedes(TimeProvider? reloj = null, TimeSpan? pausa = null)
{
    public static readonly TimeSpan Espera = TimeSpan.FromMinutes(10);
    readonly TimeProvider reloj = reloj ?? TimeProvider.System;
    readonly ConcurrentDictionary<string, DateTimeOffset> hasta = new();

    readonly TimeSpan pausa = pausa ?? TimeSpan.FromSeconds(2);
    readonly Dictionary<string, DateTimeOffset> turnos = [];
    /// <summary>Lo que se espera antes de volver a pedir lo mismo.</summary>
    public TimeSpan Pausa => pausa;

    /// <summary>Espera el turno para pedir algo a esa red, con un poco de azar para no ir a golpe de reloj.</summary>
    public async Task Turno(string red, CancellationToken cancelar)
    {
        TimeSpan espera;
        lock (turnos)
        {
            var ahora = reloj.GetUtcNow();
            var toca = turnos.TryGetValue(red, out var t) && t > ahora ? t : ahora;
            turnos[red] = toca + pausa * (1 + Random.Shared.NextDouble() / 2);
            espera = toca - ahora;
        }
        if (espera > TimeSpan.Zero) await Task.Delay(espera, cancelar);
    }

    public void Anotar(string red, Fallo f)
    {
        if (f == Fallo.DemasiadasPeticiones) hasta[red] = reloj.GetUtcNow() + Espera;
    }

    /// <summary>Lo que falta para poder volver a pedir algo a esa red, o null si no está frenada.</summary>
    public TimeSpan? Queda(string red) =>
        hasta.TryGetValue(red, out var h) && h - reloj.GetUtcNow() is { Ticks: > 0 } q ? q : null;
}
