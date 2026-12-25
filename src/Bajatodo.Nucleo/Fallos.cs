using System.Text.RegularExpressions;

namespace Bajatodo.Nucleo;

public enum Fallo
{
    Ninguno, RequiereSesion, Privado, Eliminado, LimiteEdad, BloqueoPais, DemasiadasPeticiones, Robot,
    SinEspacio, SinConexion, Drm, FormatoNoDisponible, NoCompatible, SinContenido, TiempoAgotado, Desconocido
}

public static partial class Fallos
{
    // El orden importa: lo más concreto va primero.
    static readonly (Fallo Tipo, string Patron)[] Reglas =
    [
        (Fallo.Robot, "not a bot|captcha"),
        (Fallo.DemasiadasPeticiones, @"\b429\b|too many requests|rate.?limit"),
        (Fallo.LimiteEdad, "confirm your age|age.?restricted|inappropriate for some"),
        (Fallo.Drm, @"\bdrm\b"),
        (Fallo.BloqueoPais, "in your country|geo.?restrict|from your location"),
        (Fallo.Privado, "private video|is private|account is protected|protected tweet"),
        (Fallo.RequiereSesion, @"\b401\b|blocked by network security|log.?in|authrequired|authentication|authorization|--cookies|sign in|account is required"),
        (Fallo.SinEspacio, "no space left|not enough space"),
        (Fallo.SinConexion, "getaddrinfo|failed to resolve|nameresolution|connection refused|network is unreachable|timed out"),
        (Fallo.FormatoNoDisponible, "requested format is not available"),
        (Fallo.NoCompatible, "unsupported url|no suitable extractor|unable to find extractor"),
        (Fallo.SinContenido, "no video|there is no media|no formats found|no results for"),
        (Fallo.Eliminado, @"\b404\b|\b410\b|not found|notfound|unavailable|not available|removed|deleted|does not exist"),
    ];

    public static Fallo Clasificar(string errores)
    {
        // Los avisos (WARNING) no son la causa del fallo; solo cuentan si no hay ningún error.
        // Las líneas [info] y [debug] de gallery-dl son solo informativas.
        var lineas = errores.Split('\n').Where(l => l.Trim().Length > 0 && !l.Contains("][info]") && !l.Contains("][debug]")).ToArray();
        if (lineas.Length == 0) return Fallo.SinContenido;
        var graves = lineas.Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase)).ToArray();
        string t = string.Join('\n', graves.Length > 0 ? graves : lineas);
        foreach (var (tipo, patron) in Reglas)
            if (Regex.IsMatch(t, patron, RegexOptions.IgnoreCase)) return tipo;
        return Fallo.Desconocido;
    }

    public static string Explicar(Fallo f, string red) => f switch
    {
        Fallo.Ninguno => "Funciona.",
        Fallo.RequiereSesion => $"{red} solo enseña esta publicación con la sesión iniciada.",
        Fallo.Privado => "La publicación es privada.",
        Fallo.Eliminado => "La publicación no existe o se ha eliminado.",
        Fallo.LimiteEdad => $"Tiene límite de edad: {red} pide iniciar sesión para comprobarlo.",
        Fallo.BloqueoPais => "No está disponible en tu país.",
        Fallo.DemasiadasPeticiones => $"{red} ha recibido demasiadas peticiones. Espera un rato antes de seguir.",
        Fallo.Robot => $"{red} pide comprobar que no eres un robot. Espera un rato o prueba desde otra conexión.",
        Fallo.SinEspacio => "No queda espacio en el disco.",
        Fallo.SinConexion => $"No se ha podido conectar con {red}. Revisa tu internet.",
        Fallo.Drm => "Está protegido contra copia (DRM) y no se puede descargar.",
        Fallo.FormatoNoDisponible => "Esa calidad o ese formato no existen en este enlace.",
        Fallo.NoCompatible => "Este motor no reconoce el enlace.",
        Fallo.SinContenido => "Este motor no ha encontrado nada que descargar en el enlace.",
        Fallo.TiempoAgotado => $"{red} ha tardado demasiado en contestar.",
        _ => "Ha fallado por un motivo que no reconozco. Mira el detalle técnico."
    };

    /// <summary>
    /// Deja el detalle técnico listo para enseñar o guardar: sin cookies, sin los parámetros de las
    /// direcciones (llevan firmas y claves) y sin el nombre de usuario de Windows.
    /// </summary>
    public static string Limpiar(string texto)
    {
        texto = Cabecera().Replace(texto, "$1: [oculto]");
        texto = Parametros().Replace(texto, "$1?[oculto]");
        string casa = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return casa.Length == 0 ? texto : texto.Replace(casa, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(?im)\b((?:set-)?cookies?|authorization|x-csrf-?token)['""]?\s*[:=].*$")]
    private static partial Regex Cabecera();
    [GeneratedRegex(@"(https?://[^\s?'""<>]+)\?[^\s'""<>]*")]
    private static partial Regex Parametros();
}
