using System.Globalization;
using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <summary>Un idioma de la aplicación.</summary>
/// <param name="Codigo">El de su archivo en Languages, como «en».</param>
/// <param name="Nombre">Escrito en ese idioma, para que lo reconozca quien lo habla.</param>
/// <param name="Region">La que se usa para fechas y números si la de Windows es de otro idioma.</param>
public sealed record Idioma(string Codigo, string Nombre, string Region)
{
    public bool DeDerechaAIzquierda => Codigo == "ar";
    public override string ToString() => Nombre;
}

/// <summary>
/// Los textos de la aplicación se escriben en español en el código y pasan por <see cref="Tr"/>, que los busca en
/// Languages/xx.json. Si falta una frase sale en inglés y, si tampoco está, en español; una prueba comprueba que no falte.
/// </summary>
public static class Idiomas
{
    public const string Aplicacion = "Media Drop Downloader";

    public static IReadOnlyList<Idioma> Todos { get; } =
    [
        new("en", "English", "en-US"), new("es", "Español", "es-ES"), new("zh", "简体中文", "zh-CN"), new("hi", "हिन्दी", "hi-IN"), new("ar", "العربية", "ar-EG"),
        new("fr", "Français", "fr-FR"), new("bn", "বাংলা", "bn-BD"), new("pt", "Português", "pt-BR"), new("ru", "Русский", "ru-RU"), new("id", "Bahasa Indonesia", "id-ID")
    ];

    static readonly Dictionary<string, Lazy<IReadOnlyDictionary<string, string>>> textos =
        Todos.ToDictionary(i => i.Codigo, i => new Lazy<IReadOnlyDictionary<string, string>>(() => i.Codigo == "es" ? new Dictionary<string, string>() : Leer(i.Codigo)));
    static readonly CultureInfo deWindows = CultureInfo.CurrentCulture;

    sealed record Puesto(Idioma Idioma, CultureInfo Cultura);
    static Puesto general = new(De("es"), CultureInfo.GetCultureInfo("es-ES"));
    /// <summary>Para las pruebas: cambia el idioma en un hilo sin molestar a las que van a la vez en otros.</summary>
    [ThreadStatic] static Puesto? deEsteHilo;

    public static Idioma Actual => (deEsteHilo ?? general).Idioma;
    /// <summary>Cómo se escriben las fechas y los números.</summary>
    public static CultureInfo Cultura => (deEsteHilo ?? general).Cultura;

    public static Idioma De(string? codigo) => Todos.FirstOrDefault(i => i.Codigo == codigo) ?? Todos[0];

    /// <summary>El de Windows si está entre los traducidos; si no, inglés.</summary>
    public static Idioma DeWindows { get; } = De(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <param name="codigo">Null para el de Windows.</param>
    public static void Poner(string? codigo)
    {
        var i = codigo is null ? DeWindows : De(codigo);
        // Se respeta la región de quien lo usa (inglés de Londres, español de México) si es del mismo idioma. En árabe no:
        // en algunas regiones Windows cuenta los años con el calendario islámico, que no es el que usan las redes.
        bool vale = !i.DeDerechaAIzquierda && deWindows.TwoLetterISOLanguageName == i.Codigo && deWindows.Calendar is GregorianCalendar;
        general = new(i, CifrasNormales(vale ? deWindows : CultureInfo.GetCultureInfo(i.Region)));
    }

    internal static void PonerEnEsteHilo(string? codigo) =>
        deEsteHilo = codigo is null ? null : new(De(codigo), CifrasNormales(CultureInfo.GetCultureInfo(De(codigo).Region)));

    /// <summary>Con las cifras 0-9 en todos: WPF las cambiaría por las árabes o las hindúes, y la letra no tiene su punto decimal.</summary>
    static CultureInfo CifrasNormales(CultureInfo cultura)
    {
        var c = (CultureInfo)cultura.Clone();
        c.NumberFormat.DigitSubstitution = DigitShapes.None;
        return CultureInfo.ReadOnly(c);
    }

    internal static IReadOnlyDictionary<string, string> Leer(string codigo)
    {
        using var f = typeof(Idiomas).Assembly.GetManifestResourceStream($"Languages/{codigo}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(f)!;
    }

    internal static string? Buscar(string codigo, string frase) => codigo == "es" ? frase : textos[codigo].Value.GetValueOrDefault(frase);

    /// <summary>Traduce una frase escrita en español. Los datos van en los huecos {0}, {1}...</summary>
    public static string Tr(string frase, params ReadOnlySpan<object?> datos)
    {
        string t = Buscar(Actual.Codigo, frase) ?? Buscar("en", frase) ?? frase;
        return datos.Length == 0 ? t : string.Format(Cultura, t, datos);
    }

    /// <summary>Marca una frase que se guarda en español y se traduce al enseñarla, para que la prueba la encuentre.</summary>
    public static string Frase(string frase) => frase;

    /// <summary>
    /// Una frase que cambia con el número: {0} es la cantidad. En los archivos está con la forma plural como clave y
    /// las formas de cada idioma separadas por «|»: el ruso tiene tres, el árabe seis y el chino una.
    /// </summary>
    public static string Cuantos(long n, string uno, string varios, params ReadOnlySpan<object?> mas)
    {
        object?[] datos = [n.ToString("N0", Cultura), .. mas];
        string codigo = Actual.Codigo;
        if (codigo != "es" && Buscar(codigo, varios) is null) codigo = Buscar("en", varios) is null ? "es" : "en";
        string t = codigo == "es" ? n == 1 ? uno : varios : Buscar(codigo, varios)!.Split('|') is var formas && formas.Length > 1 ? formas[Forma(codigo, n)] : formas[0];
        return string.Format(Cultura, t, datos);
    }

    internal static int Formas(string codigo) => codigo switch { "zh" or "id" => 1, "ru" => 3, "ar" => 6, _ => 2 };

    /// <summary>Qué forma toca, según las reglas de plural de Unicode (CLDR).</summary>
    internal static int Forma(string codigo, long n) => codigo switch
    {
        "zh" or "id" => 0,
        "ru" => n % 10 == 1 && n % 100 != 11 ? 0 : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? 1 : 2,
        "ar" => n switch { 0 => 0, 1 => 1, 2 => 2, _ => (n % 100) switch { >= 3 and <= 10 => 3, >= 11 => 4, _ => 5 } },
        "fr" or "pt" or "hi" or "bn" => n <= 1 ? 0 : 1,
        _ => n == 1 ? 0 : 1
    };
}
