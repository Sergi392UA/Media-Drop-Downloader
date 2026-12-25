using System.Collections.ObjectModel;
using System.IO;
using Bajatodo.Nucleo;

namespace Bajatodo;

/// <summary>La pantalla Descargar: la caja de enlaces, la ficha y la cola. No sabe nada de ventanas, para poder probarla.</summary>
public sealed class ModeloDescargar : Observable
{
    readonly Motores motores;
    readonly Func<string?> leerPortapapeles;
    CancellationTokenSource? busqueda;
    Opciones preferidas = new() { Alto = 1080 };
    string buscado = "";
    readonly SynchronizationContext? pantalla = SynchronizationContext.Current;

    public ModeloDescargar(Motores motores, string destino, Func<string?> leerPortapapeles)
    {
        this.motores = motores;
        this.leerPortapapeles = leerPortapapeles;
        Destino = destino;
        Cola = new(motores);
        Buscar = new(() => _ = Lanzar());
        Cancelar = new(() => { busqueda?.Cancel(); Fichas = []; Indice = 0; buscado = ""; Avisar(); });
        Reintentar = new(() => { if (Actual is { } f) _ = BuscarFicha(f, busqueda!.Token); });
        CopiarDetalle = new(() => Carpetas.Copiar(Actual?.Detalle ?? ""));
        Anterior = new(() => Indice = Math.Max(0, Indice - 1));
        Siguiente = new(() => Indice = Math.Min(Fichas.Count - 1, Indice + 1));
        Descargar = new(() => { if (Actual is { } f) Anadir([f]); });
        DescargarTodas = new(() =>
        {
            if (Actual is not { SePuede: true } f) return;
            var o = f.Preferencias();
            foreach (var x in Fichas) if (x != f) x.Aplicar(o);
            Anadir(Fichas);
        });
        PausarTodo = new(() =>
        {
            bool pausar = HayParaPausar;
            // Primero las que esperan: si no, irían arrancando según se paran las otras.
            foreach (var t in Tarjetas.OrderBy(t => t.E.Estado != EstadoCola.Esperando).ToArray()) if (pausar) Cola.Pausar(t.E); else if (t.EnPausa) Cola.Continuar(t.E);
        });
        QuitarTerminadas = new(() => { foreach (var t in Tarjetas.Where(t => t.Terminada).ToArray()) t.Quitar.Execute(null); });
    }

    public Cola Cola { get; }
    public string Destino { get; }
    /// <summary>La pone la ventana: abre el cuadro para elegir carpeta.</summary>
    public Func<string?> ElegirCarpeta { get; set; } = () => null;

    public Orden Buscar { get; }
    public Orden Cancelar { get; }
    public Orden Reintentar { get; }
    public Orden CopiarDetalle { get; }
    public Orden Anterior { get; }
    public Orden Siguiente { get; }
    public Orden Descargar { get; }
    public Orden DescargarTodas { get; }
    public Orden PausarTodo { get; }
    public Orden QuitarTerminadas { get; }

    // ---------- Búsqueda ----------
    string texto = "";
    public string Texto { get => texto; set { if (Poner(ref texto, value)) { Aviso = ""; Avisar(nameof(TextoBuscar)); } } }
    /// <summary>Si el usuario ha escrito algo nuevo se busca eso; si no, lo que haya en el portapapeles.</summary>
    bool HayEscrito => texto.Trim().Length > 0 && texto.Trim() != buscado;
    public string TextoBuscar => HayEscrito ? "Buscar" : "Pegar y buscar";
    string aviso = "";
    public string Aviso { get => aviso; private set => Poner(ref aviso, value); }

    public IReadOnlyList<Ficha> Fichas { get; private set; } = [];
    int indice;
    public int Indice { get => indice; private set { indice = value; Avisar(); } }
    public Ficha? Actual => indice < Fichas.Count ? Fichas[indice] : null;
    public bool Vacia => Fichas.Count == 0;
    public bool Varias => Fichas.Count > 1;
    public string Posicion => $"Enlace {indice + 1} de {Fichas.Count}";
    public string TextoDescargarTodas => $"Descargar los {Fichas.Count(f => f.SePuede)}";
    public bool SePuedenTodas => Fichas.Count(f => f.SePuede) > 1 && Actual?.SePuede == true;
    public string SeGuardaEn => Actual is null ? "" : "Se guarda en " + Legible(DestinoDe(Actual.Red));

    public async Task Lanzar()
    {
        string de = HayEscrito ? texto : leerPortapapeles() ?? "";
        var enlaces = Redes.LeerEnlaces(de);
        if (enlaces.Count == 0)
        {
            // No se enseña lo que hubiera en el portapapeles: puede ser algo privado.
            Aviso = HayEscrito ? "Eso no parece un enlace. Cópialo entero desde el navegador o la aplicación." : "No hay ningún enlace copiado. Copia uno y vuelve a pulsar, o escríbelo aquí.";
            return;
        }
        busqueda?.Cancel();
        busqueda = new();
        var testigo = busqueda.Token;
        Poner(ref texto, string.Join("\r\n", enlaces.Select(u => u.OriginalString)), nameof(Texto));
        buscado = texto.Trim();
        Aviso = "";
        Fichas = [.. enlaces.Select(u => new Ficha(u))];
        Indice = 0;
        using var turno = new SemaphoreSlim(2);
        await Task.WhenAll(Fichas.Select(async f =>
        {
            try { await turno.WaitAsync(testigo); } catch (OperationCanceledException) { return; }
            try { await BuscarFicha(f, testigo); } finally { turno.Release(); }
        }));
    }

    async Task BuscarFicha(Ficha f, CancellationToken testigo)
    {
        try { await f.Buscar(motores, preferidas, testigo); } catch (OperationCanceledException) { return; }
        Avisar();
    }

    // ---------- Cola ----------
    public ObservableCollection<TarjetaCola> Tarjetas { get; } = [];
    public bool ColaVacia => Tarjetas.Count == 0;
    bool HayParaPausar => Tarjetas.Any(t => t.SePuedePausar);
    public string TextoPausarTodo => HayParaPausar ? "Pausar todo" : Tarjetas.Any(t => t.EnPausa) ? "Continuar todo" : "";
    public bool HayTerminadas => Tarjetas.Any(t => t.Terminada);
    string confirmacion = "";
    /// <summary>Lo que lee el lector de pantalla al añadir algo a la cola.</summary>
    public string Confirmacion { get => confirmacion; private set => Poner(ref confirmacion, value); }

    string DestinoDe(string red) => Path.Combine(Destino, Nombres.Seguro(red));

    static string Legible(string ruta)
    {
        string descargas = Carpetas.Descargas();
        return (ruta.StartsWith(descargas, StringComparison.OrdinalIgnoreCase) ? "Descargas" + ruta[descargas.Length..] : ruta).Replace("\\", " / ");
    }

    void Anadir(IEnumerable<Ficha> fichas)
    {
        int n = 0;
        foreach (var f in fichas.Where(f => f.SePuede && f.ErrorFragmento.Length == 0))
        {
            preferidas = f.Preferencias();
            n++;
            var e = Cola.Anadir(f.Busqueda!, f.Opciones(), DestinoDe(f.Red));
            e.Cambio += () => { if (pantalla is null) AvisarCola(); else pantalla.Post(_ => AvisarCola(), null); };
            Tarjetas.Add(new TarjetaCola(Cola, e, t => { Tarjetas.Remove(t); AvisarCola(); }, () => ElegirCarpeta()));
        }
        if (n == 0) return;
        Cola.Arrancar();
        AvisarCola();
        Confirmacion = "";
        Confirmacion = n == 1 ? "Añadido a la cola" : $"{n} añadidos a la cola";
    }

    string resumen = "";
    void AvisarCola()
    {
        // Lo terminado baja al final, para que siempre se vea lo que está en marcha.
        for (int i = 0, fin = Tarjetas.Count; i < fin;)
            if (Tarjetas[i].Terminada && Tarjetas.Skip(i).Any(t => !t.Terminada)) { Tarjetas.Move(i, Tarjetas.Count - 1); fin--; }
            else i++;
        // El avance llega varias veces por segundo; la cabecera solo cambia cuando cambia algún estado.
        string r = $"{ColaVacia}{TextoPausarTodo}{HayTerminadas}";
        if (r == resumen) return;
        resumen = r;
        Avisar(nameof(ColaVacia));
        Avisar(nameof(TextoPausarTodo));
        Avisar(nameof(HayTerminadas));
    }
}
