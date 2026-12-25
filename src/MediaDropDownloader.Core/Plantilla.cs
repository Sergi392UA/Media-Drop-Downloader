using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>Lo que se sabe de una descarga para ponerle nombre. Lo que falte va vacío.</summary>
public sealed record DatosNombre(string? Autor, string? Titulo, DateOnly? Publicado, string Red, string Calidad, string Clave, DateTime Descargado)
{
    public string Album { get; init; } = "";
    /// <summary>El número de la canción en su disco.</summary>
    public string Pista { get; init; } = "";
    public string Lista { get; init; } = "";
    /// <summary>Su sitio en la lista, con ceros delante para que Windows las ordene bien.</summary>
    public string Posicion { get; init; } = "";
}

/// <summary>Un dato que se puede poner en el nombre, como «{título}», y qué es.</summary>
public sealed record DatoNombre(string Dato, string Que)
{
    /// <summary>Como se escribe en el idioma de la aplicación.</summary>
    public string Texto => Tr(Dato);
    public string Explicacion => Tr(Que);
}

/// <summary>
/// El nombre de los archivos montado por el usuario: texto suyo mezclado con datos entre llaves, como
/// «{fecha} - {título}». Si un dato falta, se quita junto con el guion o el paréntesis que lo acompañaba.
/// </summary>
public static partial class Plantilla
{
    public const string PorDefecto = "{autor} - {título}";
    /// <summary>Los datos que se pueden poner y qué es cada uno.</summary>
    public static IReadOnlyList<DatoNombre> Datos { get; } =
    [
        new(Frase("{título}"), Frase("El título de la publicación")), new(Frase("{autor}"), Frase("Quien lo publicó")), new(Frase("{fecha}"), Frase("Cuándo se publicó; si no se sabe, hoy")),
        new(Frase("{red}"), "YouTube, Instagram..."), new(Frase("{calidad}"), "1080p, 320 kbps..."), new("{id}", Frase("El código de la publicación en su red")),
        new(Frase("{descargado}"), Frase("El día en que lo descargas")), new(Frase("{hora}"), Frase("La hora en que lo descargas")),
        new(Frase("{álbum}"), Frase("El álbum de la canción, si se sabe")), new(Frase("{pista}"), Frase("El número de la canción en su álbum")),
        new(Frase("{lista}"), Frase("La lista o el perfil del que se descarga")), new(Frase("{posición}"), Frase("El sitio que ocupa en la lista"))
    ];
    const char Hueco = '\uFFFF';

    static string Limpio(string dato) => dato.ToLowerInvariant().Replace('í', 'i').Replace('á', 'a').Replace('ó', 'o');

    // «{title}», «{titre}» o «{título}» valen siempre, esté la aplicación en el idioma que esté: así un nombre sobrevive al cambio.
    static readonly Lazy<Dictionary<string, string>> conocidos = new(() =>
    {
        var r = Datos.ToDictionary(d => Limpio(d.Dato), d => d.Dato);
        foreach (var i in Idiomas.Todos) foreach (var d in Datos) if (Idiomas.Buscar(i.Codigo, d.Dato) is { } t) r.TryAdd(Limpio(t), d.Dato);
        return r;
    });

    /// <summary>La música de una lista lleva su número delante. Si el nombre elegido ya lo pone en algún sitio, se respeta.</summary>
    public static string Numerada(string plantilla) => Canonica(string.IsNullOrWhiteSpace(plantilla) ? PorDefecto : plantilla) is var p && (p.Contains("{posición}") || p.Contains("{pista}")) ? p : "{posición} - " + p;

    /// <summary>El primer dato entre llaves que no existe, o null si todo está bien.</summary>
    public static string? Desconocido(string plantilla) =>
        Dato().Matches(plantilla).Select(m => m.Value).FirstOrDefault(v => !conocidos.Value.ContainsKey(Limpio(v)));

    /// <summary>Los datos con su nombre en español, que es como se guardan.</summary>
    public static string Canonica(string plantilla) => Dato().Replace(plantilla, m => conocidos.Value.GetValueOrDefault(Limpio(m.Value), m.Value));
    /// <summary>Los datos con su nombre en el idioma de la aplicación.</summary>
    public static string EnPantalla(string plantilla) => Dato().Replace(plantilla, m => conocidos.Value.TryGetValue(Limpio(m.Value), out var d) ? Tr(d) : m.Value);

    /// <summary>El nombre sin extensión, listo para Windows. Si no cabe, lo que se acorta es el título.</summary>
    public static string Nombre(string plantilla, DatosNombre d, int maximo = 120)
    {
        if (string.IsNullOrWhiteSpace(plantilla)) plantilla = PorDefecto;
        plantilla = Canonica(plantilla);
        string p = Limpio(plantilla);
        bool conAutor = p.Contains("{autor}");
        string autor = d.Autor is { Length: > 0 } a ? Nombres.Seguro(a, 40) : "";
        string titulo = d.Titulo?.Trim() is { Length: > 0 } t ? t : conAutor || autor.Length == 0 ? Tr("Sin título") : autor;
        // En X el título ya suele empezar por el autor.
        if (conAutor && d.Autor is { Length: > 0 } && titulo.StartsWith(d.Autor + " - ")) titulo = titulo[(d.Autor.Length + 3)..];

        string Montar(string conTitulo)
        {
            string s = Dato().Replace(plantilla, m => (Limpio(m.Value) switch
            {
                "{titulo}" => conTitulo,
                "{autor}" => autor,
                "{fecha}" => $"{d.Publicado ?? DateOnly.FromDateTime(d.Descargado):yyyy-MM-dd}",
                "{red}" => d.Red,
                "{calidad}" => d.Calidad,
                "{id}" => d.Clave,
                "{descargado}" => $"{d.Descargado:yyyy-MM-dd}",
                "{hora}" => $"{d.Descargado:HH.mm}",
                "{album}" => d.Album.Length > 0 ? Nombres.Seguro(d.Album, 60) : "",
                "{pista}" => d.Pista,
                "{lista}" => d.Lista.Length > 0 ? Nombres.Seguro(d.Lista, 60) : "",
                "{posicion}" => d.Posicion,
                _ => m.Value
            }) is { Length: > 0 } v ? v : Hueco.ToString());
            s = EntreParentesis().Replace(s, Hueco.ToString());
            s = AlPrincipio().Replace(s, "");
            return ConSeparador().Replace(s, "").Replace(Hueco.ToString(), "");
        }

        string entero = Nombres.Seguro(Montar(titulo), int.MaxValue);
        if (entero.Length <= maximo) return entero;
        int sobra = entero.Length - maximo, queda = titulo.Length - sobra;
        return Nombres.Seguro(Montar(Nombres.Seguro(titulo, Math.Max(15, queda))), maximo);
    }

    [GeneratedRegex(@"\{[^{}]*\}")] private static partial Regex Dato();
    [GeneratedRegex(@"[(\[]\s*\uFFFF\s*[)\]]")] private static partial Regex EntreParentesis();
    [GeneratedRegex(@"^\s*(\uFFFF[\s\-–—_·,|.]*)+")] private static partial Regex AlPrincipio();
    [GeneratedRegex(@"[\s\-–—_·,|.]*\uFFFF")] private static partial Regex ConSeparador();
}
