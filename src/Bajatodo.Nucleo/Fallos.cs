using System.Text.RegularExpressions;

namespace Bajatodo.Nucleo;

public enum Fallo
{
    Ninguno, RequiereSesion, Privado, Eliminado, LimiteEdad, BloqueoPais, DemasiadasPeticiones, Robot,
    SinEspacio, SinConexion, Drm, FormatoNoDisponible, NoCompatible, SinContenido, TiempoAgotado, SinPermiso, EsLista, FaltaMotor, CookiesIlegibles, SinEmitir, Desconocido
}

/// <summary>Lo que puede hacer el botón que acompaña al error.</summary>
public enum Remedio { Ninguno, Reintentar, UsarSesion, CambiarFormato, CambiarCarpeta, ActualizarMotores }

public sealed record Mensaje(string QueHaPasado, string QueHacer, Remedio Remedio);

public static partial class Fallos
{
    // El orden importa: lo más concreto va primero.
    static readonly (Fallo Tipo, string Patron)[] Reglas =
    [
        (Fallo.FaltaMotor, "motor no disponible"),
        (Fallo.CookiesIlegibles, "no se han podido leer las cookies|could not find (firefox|chrome) cookies|could not copy chrome|unable to find firefox cookies"),
        (Fallo.SinEmitir, "event will begin|premieres in|not currently live|is offline|has not started|live event has ended"),
        (Fallo.Robot, "not a bot|captcha"),
        (Fallo.DemasiadasPeticiones, @"\b429\b|too many requests|rate.?limit"),
        (Fallo.LimiteEdad, "confirm your age|age.?restricted|inappropriate for some"),
        (Fallo.Drm, @"\bdrm\b"),
        (Fallo.BloqueoPais, "in your country|geo.?restrict|from your location|your region"),
        (Fallo.Privado, "private video|is private|account is protected|protected tweet|members.?only|join this channel"),
        (Fallo.RequiereSesion, @"\b401\b|blocked by network security|log.?in|authrequired|authentication|authorization|--cookies|sign in|account is required"),
        (Fallo.SinEspacio, "no space left|not enough space|errno 28"),
        (Fallo.SinConexion, "getaddrinfo|failed to resolve|nameresolution|connection refused|network is unreachable|timed out"),
        (Fallo.FormatoNoDisponible, "requested format is not available|conversion failed|codec not currently supported in container"),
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
        var f = graves.Length > 0 ? Buscar(graves) : Fallo.Desconocido;
        // gallery-dl a veces da el motivo en un aviso («401 Unauthorized») y en el error solo dice que ha fallado.
        return f == Fallo.Desconocido ? Buscar(lineas) : f;

        static Fallo Buscar(string[] lineas)
        {
            string t = string.Join('\n', lineas);
            foreach (var (tipo, patron) in Reglas)
                if (Regex.IsMatch(t, patron, RegexOptions.IgnoreCase)) return tipo;
            return Fallo.Desconocido;
        }
    }

    /// <summary>Qué ha pasado y qué se puede hacer, en palabras corrientes.</summary>
    /// <param name="sesion">Si el fallo se arregla con la sesión iniciada, qué se sabe de ella.</param>
    /// <param name="navegador">El navegador elegido; null si se usa un archivo de cookies.</param>
    public static Mensaje Explicar(Fallo f, string red, EstadoSesion sesion = EstadoSesion.SinMirar, string? navegador = "Firefox")
    {
        var m = Explicar(f, red);
        if (m.Remedio != Remedio.UsarSesion || sesion == EstadoSesion.SinMirar) return m;
        bool archivo = navegador is null;
        string donde = navegador ?? "tu archivo de cookies";
        return sesion switch
        {
            EstadoSesion.Disponible => m with { QueHacer = $"Tienes la sesión de {red} en {donde}. Se puede volver a intentar con ella, si tu cuenta tiene permiso para verlo." },
            EstadoSesion.Posible => m with { QueHacer = $"Si has iniciado sesión en {red} con {(archivo ? "la cuenta de ese archivo de cookies" : donde)}, se puede volver a intentar con ella." },
            EstadoSesion.NoHay => m with { QueHacer = archivo ? $"En tu archivo de cookies no hay una sesión de {red}. Elige otro en Ajustes."
                : $"No hay ninguna sesión de {red} en {donde}. Inicia sesión en {red} con {donde} y pulsa «Reintentar».", Remedio = Remedio.Reintentar },
            EstadoSesion.Apagada => m with { QueHacer = "Si tienes cuenta, activa la sesión del navegador en Ajustes, o elige allí un archivo de cookies.", Remedio = Remedio.Reintentar },
            EstadoSesion.Protegida => m with { QueHacer = $"Tienes la sesión en {donde}, pero {donde} la protege para que otros programas no la lean. Elige Firefox en Ajustes, o exporta desde {donde} un archivo de cookies.", Remedio = Remedio.Reintentar },
            EstadoSesion.EnUso => m with { QueHacer = $"{donde} no deja mirar su sesión mientras está abierto. Ciérralo del todo y pulsa «Reintentar».", Remedio = Remedio.Reintentar },
            _ => new(f == Fallo.RequiereSesion ? $"{red} no ha aceptado la sesión de {donde}." : $"Tampoco se puede ver con la sesión de {donde}.",
                $"Abre el enlace en {(archivo ? "el navegador" : donde)}. Si allí no se ve, tu cuenta no tiene permiso; si pide entrar, la sesión ha caducado.", Remedio.Reintentar)
        };
    }

    static Mensaje Explicar(Fallo f, string red) => f switch
    {
        Fallo.Ninguno => new("Todo ha ido bien.", "", Remedio.Ninguno),
        Fallo.RequiereSesion => new($"{red} solo enseña esto con la sesión iniciada.",
            $"Si tienes cuenta en {red}, puedes usar la sesión de tu navegador.", Remedio.UsarSesion),
        Fallo.Privado => new("La publicación es privada.",
            $"Solo se puede descargar si tu cuenta de {red} tiene permiso para verla.", Remedio.UsarSesion),
        Fallo.Eliminado => new("La publicación no existe o se ha eliminado.",
            "Abre el enlace en el navegador para comprobarlo.", Remedio.Ninguno),
        Fallo.LimiteEdad => new($"Tiene límite de edad y {red} pide iniciar sesión.",
            "Puedes usar la sesión de tu navegador si tu cuenta tiene acceso.", Remedio.UsarSesion),
        Fallo.BloqueoPais => new("No está disponible en tu país.",
            "Lo ha decidido quien lo publicó. Desde aquí no se puede descargar.", Remedio.Ninguno),
        Fallo.DemasiadasPeticiones => new($"{red} ha recibido demasiadas peticiones y ha pedido parar.",
            $"Las descargas de {red} se detienen unos {FrenoRedes.Espera.TotalMinutes} minutos. Prueba después.", Remedio.Reintentar),
        Fallo.Robot => new($"{red} quiere comprobar que no eres un robot.",
            "Espera un rato antes de volver a intentarlo.", Remedio.Reintentar),
        Fallo.SinEspacio => new("No queda espacio en el disco.",
            "Libera espacio o elige otra carpeta y reintenta.", Remedio.CambiarCarpeta),
        Fallo.SinPermiso => new("No se puede guardar en la carpeta elegida.",
            "Elige otra carpeta en la que puedas escribir.", Remedio.CambiarCarpeta),
        Fallo.SinConexion => new($"No se ha podido conectar con {red}.",
            "Revisa tu internet y reintenta.", Remedio.Reintentar),
        Fallo.TiempoAgotado => new($"{red} ha tardado demasiado en contestar.",
            "Reintenta dentro de un momento.", Remedio.Reintentar),
        Fallo.Drm => new("Está protegido contra copia (DRM).",
            "Esta aplicación no descarga contenido protegido.", Remedio.Ninguno),
        Fallo.FormatoNoDisponible => new("Ese formato no existe en este enlace.",
            "Elige otro formato; MP4 es el más seguro.", Remedio.CambiarFormato),
        Fallo.NoCompatible => new("Esta página no es compatible.",
            "Comprueba que el enlace sea el de una publicación concreta.", Remedio.Ninguno),
        Fallo.SinContenido => new("No se ha encontrado nada que descargar en el enlace.",
            "Comprueba que la publicación tenga vídeo, audio o fotos propios y no un enlace a otra web.", Remedio.Ninguno),
        Fallo.EsLista => new("Lleva a otra lista, no a una publicación.",
            "Busca su enlace aparte para elegir qué descargar.", Remedio.Ninguno),
        Fallo.SinEmitir => new("Ahora mismo no está en directo.",
            "Vuelve a buscar el enlace cuando empiece la emisión.", Remedio.Reintentar),
        Fallo.FaltaMotor => new("Falta un motor de descarga o Windows no lo ha dejado abrir.",
            "Extrae el ZIP completo y comprueba que el antivirus no haya apartado nada de la carpeta «bin».", Remedio.ActualizarMotores),
        Fallo.CookiesIlegibles => new("No se han podido leer las cookies.",
            "Cierra el navegador del todo y reintenta. Si usas un archivo de cookies, comprueba en Ajustes que siga en su sitio.", Remedio.Reintentar),
        _ => new("Ha fallado por un motivo que la aplicación no reconoce.",
            "Actualiza los motores de descarga y reintenta. Si sigue igual, copia el detalle técnico.", Remedio.ActualizarMotores)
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
