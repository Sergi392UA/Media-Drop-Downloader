using System.Text.RegularExpressions;

namespace Bajatodo.Nucleo;

/// <summary>Lo que se sabe de una descarga para ponerle nombre. Lo que falte va vacío.</summary>
public sealed record DatosNombre(string? Autor, string? Titulo, DateOnly? Publicado, string Red, string Calidad, string Clave, DateTime Descargado);

/// <summary>Un dato que se puede poner en el nombre, como «{título}», y qué es.</summary>
public sealed record DatoNombre(string Dato, string Que);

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
        new("{título}", "El título de la publicación"), new("{autor}", "Quien lo publicó"), new("{fecha}", "Cuándo se publicó; si no se sabe, hoy"),
        new("{red}", "YouTube, Instagram..."), new("{calidad}", "1080p, 320 kbps..."), new("{id}", "El código de la publicación en su red"),
        new("{descargado}", "El día en que lo descargas"), new("{hora}", "La hora en que lo descargas")
    ];
    const char Hueco = '\uFFFF';

    static string Limpio(string dato) => dato.ToLowerInvariant().Replace('í', 'i');

    /// <summary>El primer dato entre llaves que no existe, o null si todo está bien.</summary>
    public static string? Desconocido(string plantilla) =>
        Dato().Matches(plantilla).Select(m => m.Value).FirstOrDefault(v => Datos.All(d => Limpio(d.Dato) != Limpio(v)));

    /// <summary>El nombre sin extensión, listo para Windows. Si no cabe, lo que se acorta es el título.</summary>
    public static string Nombre(string plantilla, DatosNombre d, int maximo = 120)
    {
        if (string.IsNullOrWhiteSpace(plantilla)) plantilla = PorDefecto;
        string p = Limpio(plantilla);
        bool conAutor = p.Contains("{autor}");
        string autor = d.Autor is { Length: > 0 } a ? Nombres.Seguro(a, 40) : "";
        string titulo = d.Titulo?.Trim() is { Length: > 0 } t ? t : conAutor || autor.Length == 0 ? "Sin título" : autor;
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
