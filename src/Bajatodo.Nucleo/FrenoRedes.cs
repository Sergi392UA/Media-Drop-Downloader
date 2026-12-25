using System.Collections.Concurrent;

namespace Bajatodo.Nucleo;

/// <summary>Cuando una red contesta «demasiadas peticiones», no se le pide nada más durante un rato.</summary>
public sealed class FrenoRedes(TimeProvider? reloj = null)
{
    public static readonly TimeSpan Espera = TimeSpan.FromMinutes(10);
    readonly TimeProvider reloj = reloj ?? TimeProvider.System;
    readonly ConcurrentDictionary<string, DateTimeOffset> hasta = new();

    public void Anotar(string red, Fallo f)
    {
        if (f == Fallo.DemasiadasPeticiones) hasta[red] = reloj.GetUtcNow() + Espera;
    }

    /// <summary>Lo que falta para poder volver a pedir algo a esa red, o null si no está frenada.</summary>
    public TimeSpan? Queda(string red) =>
        hasta.TryGetValue(red, out var h) && h - reloj.GetUtcNow() is { Ticks: > 0 } q ? q : null;
}
