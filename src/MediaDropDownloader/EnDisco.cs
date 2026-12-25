using System.IO;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Mantiene al día en data/history.db lo que hay que recordar de una descarga de la cola. Lo llaman desde cualquier hilo.</summary>
sealed class EnDisco(Servicios servicios, ElementoCola e, Pedido p, long coleccion)
{
    readonly Lock cerrojo = new();
    long id = p.Guardado?.Id ?? 0;
    bool esta, quitado, empezado = p.Guardado?.Empezado == true;
    (Busqueda, Opciones, string, bool) puesto;

    Pendiente Datos()
    {
        puesto = (e.Busqueda, e.Opciones, e.Destino, empezado);
        return Pendiente.De(e.Busqueda, e.Opciones, servicios.Guardada(e.Destino), p.Elementos, empezado) with { Id = id, Coleccion = coleccion };
    }

    /// <summary>La primera vez. Va dentro de <see cref="Historial.Junto"/>, con las demás del mismo encargo.</summary>
    /// <param name="imagen">Si se guarda también su miniatura.</param>
    public void Empezar(bool imagen)
    {
        if (p.Guardado is null) { id = servicios.Historial.Guardar(Datos()); if (imagen && p.Miniatura is { } m) Imagenes.GuardarPequena(m, servicios.Historial.MiniaturaPendiente(id)); }
        else Datos();
        esta = true;
    }

    /// <summary>En cada aviso. Casi nunca hay nada que escribir: solo si ha empezado, o han cambiado las opciones o la carpeta.</summary>
    public void AlDia()
    {
        lock (cerrojo)
        {
            if (quitado || e.Estado == EstadoCola.Terminada || !esta && e.Estado != EstadoCola.Esperando) return;
            empezado |= e.Avance != null;
            if (esta && ReferenceEquals(puesto.Item1, e.Busqueda) && ReferenceEquals(puesto.Item2, e.Opciones) && puesto.Item3 == e.Destino && puesto.Item4 == empezado) return;
            Intentar(() => id = servicios.Historial.Guardar(Datos()));
            esta = true;
        }
    }

    /// <summary>Ha terminado, bien o mal. Lo que puede ir bien más adelante se sigue recordando.</summary>
    public void Acabar(Fallo f)
    {
        lock (cerrojo)
        {
            if (quitado || !esta || Fallos.TieneArreglo(f)) return;
            esta = false;
            Intentar(() => { if (f == Fallo.Ninguno) servicios.Historial.PendienteHecho(id, coleccion); else servicios.Historial.QuitarPendiente(id, coleccion); });
            BorrarImagen();
        }
    }

    /// <summary>Se quita de la cola: desde aquí ya no se vuelve a apuntar. Lo borra <see cref="Borrar"/>.</summary>
    public void Soltar() { lock (cerrojo) quitado = true; }

    /// <summary>Después de <see cref="Soltar"/>, junto con las demás que se quiten.</summary>
    public void Borrar() { if (id != 0) servicios.Historial.QuitarPendiente(id, coleccion); BorrarImagen(); }

    void BorrarImagen() { try { File.Delete(servicios.Historial.MiniaturaPendiente(id)); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }

    /// <summary>Que no se pueda apuntar no para la descarga.</summary>
    void Intentar(Action hacer)
    {
        try { hacer(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { servicios.Registro.Anotar("No se ha podido apuntar la cola", x.Message); }
    }
}
