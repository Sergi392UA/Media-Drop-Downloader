using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

public sealed record Red(string Nombre, IReadOnlyList<string> Motores)
{
    public IReadOnlyList<string> Dominios { get; init; } = [];
    /// <summary>Motores que se prueban con la sesión del usuario, si no son los de siempre.</summary>
    public IReadOnlyList<string>? MotoresConSesion { get; init; }
    /// <summary>Deja grabar un directo desde que empezó, y no solo desde ahora.</summary>
    public bool DirectosDesdeElPrincipio { get; init; }
    /// <summary>Cookies que solo existen con la sesión iniciada. Vacío si no se conocen.</summary>
    public IReadOnlyList<string> CookiesSesion { get; init; } = [];

    /// <summary>Si una cookie de ese dominio es de esta red.</summary>
    public bool EsSuya(string dominio)
    {
        dominio = dominio.TrimStart('.').ToLowerInvariant();
        return dominio.Length > 0 && Dominios.Any(d => dominio == d || dominio.EndsWith("." + d) || EsPadre(dominio, d));
    }

    /// <summary>En «videos.web.es» también valen las cookies de «web.es».</summary>
    static bool EsPadre(string dominio, string d) => dominio.Contains('.') && d.EndsWith("." + dominio);
}

/// <summary>Asocia el dominio y la forma de un enlace con su red y con los motores que hay que probar, en orden.</summary>
public static partial class Redes
{
    sealed record Forma(string Patron, string[] Motores);
    sealed record Fila(string Red, string[] Dominios, string[] Motores, Forma[]? Formas = null, string[]? Sesion = null, string[]? ConSesion = null, bool DesdeElPrincipio = false);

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

    /// <summary>
    /// Si un enlace se puede apuntar para más tarde. No, si lleva dentro una contraseña o una firma: es la dirección directa
    /// de un archivo, que sirve para entrar sin permiso y además caduca.
    /// </summary>
    public static bool SePuedeGuardar(Uri u) => u.UserInfo.Length == 0 && !Firma().IsMatch(u.PathAndQuery);
    [GeneratedRegex(@"[?&/~;](x-(amz|goog|oss)-[\w-]+|x-(expires|signature)|l?sig|signature|sign|hmac|hdn(ts|ea)|(access_|auth_)?token|auth_key|policy|key-pair-id|expires?|exp|oh|oe)=", RegexOptions.IgnoreCase)]
    private static partial Regex Firma();

    static Red Crear(Fila f, string[] motores) => new(f.Red, motores) { Dominios = f.Dominios, MotoresConSesion = f.ConSesion, CookiesSesion = f.Sesion ?? [], DirectosDesdeElPrincipio = f.DesdeElPrincipio };

    /// <summary>Las redes en las que se sabe reconocer una sesión iniciada.</summary>
    public static IReadOnlyList<Red> ConSesion { get; } = [.. Tabla.Where(f => f.Sesion != null).Select(f => Crear(f, f.Motores))];

    /// <summary>La red que tiene ese nombre; en las webs que no están en la tabla, el nombre es su dominio.</summary>
    public static Red DeNombre(string nombre) => Tabla.FirstOrDefault(f => f.Red == nombre) is { } f ? Crear(f, f.Motores) : Identificar(new("https://" + nombre));

    public static Red Identificar(Uri enlace)
    {
        string host = enlace.Host.ToLowerInvariant();
        foreach (var f in Tabla)
            if (f.Dominios.Any(d => host == d || host.EndsWith("." + d)))
                return Crear(f, f.Formas?.FirstOrDefault(x => Regex.IsMatch(enlace.AbsolutePath, x.Patron))?.Motores ?? f.Motores);
        host = host.StartsWith("www.") ? host[4..] : host;
        return new Red(host, ["yt-dlp", "gallery-dl"]) { Dominios = [host] };
    }
}
