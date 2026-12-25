using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bajatodo.Nucleo;

public sealed record Red(string Nombre, IReadOnlyList<string> Motores);

/// <summary>Asocia el dominio y la forma de un enlace con su red y con los motores que hay que probar, en orden.</summary>
public static class Redes
{
    sealed record Forma(string Patron, string[] Motores);
    sealed record Fila(string Red, string[] Dominios, string[] Motores, Forma[]? Formas = null);

    static readonly Fila[] Tabla = Cargar();

    static Fila[] Cargar()
    {
        using var s = typeof(Redes).Assembly.GetManifestResourceStream("redes.json")!;
        return JsonSerializer.Deserialize<Fila[]>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>Solo se admiten direcciones web completas; devuelve null si el texto no lo es.</summary>
    public static Uri? LeerEnlace(string? texto)
    {
        texto = (texto ?? "").Trim();
        if (texto.Length == 0 || texto.Any(char.IsWhiteSpace)) return null;
        if (!texto.Contains("://")) texto = "https://" + texto;
        return Uri.TryCreate(texto, UriKind.Absolute, out var u)
            && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)
            && u.Host.Contains('.') ? u : null;
    }

    /// <summary>
    /// Saca los enlaces de un texto, sin repetir. Cada línea puede ser un enlace, aunque le falte https://,
    /// o una frase que lleve alguno dentro, como las que copian las aplicaciones del móvil.
    /// </summary>
    public static IReadOnlyList<Uri> LeerEnlaces(string? texto) =>
        [.. (texto ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).SelectMany(l => LeerEnlace(l) is { } u ? [u]
            : Regex.Matches(l, @"https?://[^\s<>""]+").Select(m => LeerEnlace(m.Value.TrimEnd('.', ',', ')', ';'))).OfType<Uri>()).Distinct()];

    /// <summary>El enlace sin lo que cambia al compartirlo: «www», «m.», la barra final y los parámetros de seguimiento.</summary>
    public static string Normalizar(Uri u)
    {
        string host = Regex.Replace(u.Host.ToLowerInvariant(), @"^(www|m|mobile|old)\.", "");
        var quedan = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Regex.IsMatch(p, @"^(utm_\w+|si|igsh|igshid|fbclid|feature|share_id|ref|ref_src|ref_url|s|t|_r|_t|mibextid)=", RegexOptions.IgnoreCase)).Order();
        string q = string.Join('&', quedan);
        return host + u.AbsolutePath.TrimEnd('/') + (q.Length > 0 ? "?" + q : "");
    }

    public static Red Identificar(Uri enlace)
    {
        string host = enlace.Host.ToLowerInvariant();
        foreach (var f in Tabla)
            if (f.Dominios.Any(d => host == d || host.EndsWith("." + d)))
                return new Red(f.Red, f.Formas?.FirstOrDefault(x => Regex.IsMatch(enlace.AbsolutePath, x.Patron))?.Motores ?? f.Motores);
        return new Red(host.StartsWith("www.") ? host[4..] : host, ["yt-dlp", "gallery-dl"]);
    }
}
