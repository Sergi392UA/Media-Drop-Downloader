using System.Diagnostics;
using System.Text.Json;
using MediaDropDownloader.Core;

/// <summary>La fase A de la 1.3: leer una lista de Spotify, buscar sus canciones y ver cuántas acierta. No descarga nada.</summary>
static class Spotify
{
    sealed record Guardado(ListaSpotify Lista, List<Encontrada> Encontradas, double Segundos);
    static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> Leer(Motores motores, Uri enlace, string[] opciones, CancellationToken cancelar)
    {
        var (lista, fallo, detalle) = await LectorSpotify.Leer(enlace, cancelar);
        if (lista is null) { var m = LectorSpotify.Explicar(fallo); Console.WriteLine($"{m.QueHaPasado} {m.QueHacer}\n  {fallo} {detalle}"); return 1; }
        Console.WriteLine($"{lista.Tipo}: {lista.Titulo}{(lista.Autor is { } a ? ", de " + a : "")}. {lista.Canciones.Count} canciones.");
        if (lista.PuedeHaberMas) Console.WriteLine($"Spotify enseña {LectorSpotify.Tope} como mucho: puede haber más. Divide la lista en varias para leerla entera.");
        if (opciones.Contains("--solo-leer")) { foreach (var c in lista.Canciones) Console.WriteLine($"{c.Posicion,4}. {c.Titulo} — {c.Artista}, {Hora(c.Segundos)}{(c.Podcast ? " (pódcast)" : "")}"); return 0; }

        int desde = Numero(opciones, "--desde") ?? 1, cuantas = Numero(opciones, "--cuantas") ?? int.MaxValue;
        var reloj = Stopwatch.StartNew();
        var hechas = new List<Encontrada>();
        Guardado Hasta() { lock (hechas) return new(lista, [.. hechas.OrderBy(e => e.Pedida.Posicion)], reloj.Elapsed.TotalSeconds); }
        // Se guarda aunque se cancele o falle a medias.
        void Guardar() { if (Array.IndexOf(opciones, "--guardar") is >= 0 and var i) File.WriteAllText(opciones[i + 1], JsonSerializer.Serialize(Hasta(), Formato)); }
        Fallo parada;
        try { parada = await new BuscadorMusica(motores).Buscar(lista.Canciones.Skip(desde - 1).Take(cuantas), e => { lock (hechas) { hechas.Add(e); Pintar(e); } }, cancelar); }
        finally { Guardar(); }
        if (parada != Fallo.Ninguno) { var m = Fallos.Explicar(parada, "YouTube"); Console.WriteLine($"\nParado: {m.QueHaPasado} {m.QueHacer}"); }
        Resumir(Hasta());
        return parada == Fallo.Ninguno ? 0 : 1;
    }

    /// <summary>Vuelve a puntuar lo que se guardó, sin pedir nada a internet.</summary>
    public static int Repasar(string archivo)
    {
        var g = JsonSerializer.Deserialize<Guardado>(File.ReadAllText(archivo))!;
        g = g with { Encontradas = [.. g.Encontradas.Select(e => BuscadorMusica.Decidir(e.Pedida, e.Candidatas.Select(v => v.Candidata)))] };
        foreach (var e in g.Encontradas) Pintar(e);
        Resumir(g);
        return 0;
    }

    static int? Numero(string[] o, string cual) => Array.IndexOf(o, cual) is >= 0 and var i ? int.Parse(o[i + 1]) : null;
    static string Hora(double? s) => s is { } n ? $"{(int)n / 60}:{(int)n % 60:00}" : "?";

    static void Pintar(Encontrada e)
    {
        Console.WriteLine($"{e.Pedida.Posicion,4}. [{e.Estado}] {e.Pedida.Titulo} — {e.Pedida.Artista}, {Hora(e.Pedida.Segundos)}");
        foreach (var v in e.Candidatas.Take(e.Estado == Coincidencia.Segura ? 1 : 4))
            Console.WriteLine($"        {v.Nota,5} {v.Candidata.Titulo} | {(v.Candidata.Artistas.Count > 0 ? string.Join(", ", v.Candidata.Artistas) : v.Candidata.Canal)}, {Hora(v.Candidata.Segundos)}"
                + (v.Candidata.Album is { } a ? $" | {a} ({v.Candidata.Ano})" : "") + (v.Reparos.Count > 0 ? " | " + string.Join(", ", v.Reparos) : "") + $" | {v.Candidata.Id}");
    }

    static void Resumir(Guardado g)
    {
        int De(Coincidencia c) => g.Encontradas.Count(e => e.Estado == c);
        Console.WriteLine($"\n{g.Encontradas.Count} canciones en {g.Segundos:0} s. Seguras: {De(Coincidencia.Segura)}. Dudosas: {De(Coincidencia.Dudosa)}. No encontradas: {De(Coincidencia.NoEncontrada)}.");
    }
}
