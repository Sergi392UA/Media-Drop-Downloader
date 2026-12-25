using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

public enum Fallo
{
    Ninguno, RequiereSesion, Privado, Eliminado, LimiteEdad, BloqueoPais, DemasiadasPeticiones, Robot,
    SinEspacio, SinConexion, Drm, FormatoNoDisponible, NoCompatible, SinContenido, TiempoAgotado, SinPermiso, EsLista, FaltaMotor, CookiesIlegibles, SinEmitir, PaginaCambiada, Desconocido
}

/// <summary>Lo que puede hacer el botón que acompaña al error.</summary>
public enum Remedio { Ninguno, Reintentar, UsarSesion, CambiarFormato, CambiarCarpeta, ActualizarMotores }

public sealed record Mensaje(string QueHaPasado, string QueHacer, Remedio Remedio);

public static partial class Fallos
{
    /// <summary>Con el tiempo, con otra carpeta o con la sesión puede ir bien. Lo demás (borrado, privado...) fallaría igual.</summary>
    public static bool TieneArreglo(Fallo f) => f is Fallo.SinConexion or Fallo.TiempoAgotado or Fallo.DemasiadasPeticiones or Fallo.Robot or Fallo.SinEspacio or Fallo.SinPermiso
        or Fallo.RequiereSesion or Fallo.CookiesIlegibles or Fallo.FaltaMotor;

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

    /// <summary>
    /// La red había dado la dirección del archivo y luego la rechaza, sin decir que falte permiso. A YouTube le pasa al azar:
    /// la siguiente que da suele servir.
    /// </summary>
    public static bool DireccionRechazada(string errores) => Clasificar(errores) == Fallo.Desconocido && Regex.IsMatch(errores, @"\b403\b");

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
        string donde = navegador ?? "";
        return sesion switch
        {
            EstadoSesion.Disponible => m with { QueHacer = archivo ? Tr("Tienes la sesión de {0} en tu archivo de cookies. Se puede volver a intentar con ella, si tu cuenta tiene permiso para verlo.", red)
                : Tr("Tienes la sesión de {0} en {1}. Se puede volver a intentar con ella, si tu cuenta tiene permiso para verlo.", red, donde) },
            EstadoSesion.Posible => m with { QueHacer = archivo ? Tr("Si la cuenta de ese archivo de cookies tiene la sesión iniciada en {0}, se puede volver a intentar con ella.", red)
                : Tr("Si has iniciado sesión en {0} con {1}, se puede volver a intentar con ella.", red, donde) },
            EstadoSesion.NoHay => m with { QueHacer = archivo ? Tr("En tu archivo de cookies no hay una sesión de {0}. Elige otro en Ajustes.", red)
                : Tr("No hay ninguna sesión de {0} en {1}. Inicia sesión en {0} con {1} y pulsa «Reintentar».", red, donde), Remedio = Remedio.Reintentar },
            EstadoSesion.Apagada => m with { QueHacer = Tr("Si tienes cuenta, activa la sesión del navegador en Ajustes, o elige allí un archivo de cookies."), Remedio = Remedio.Reintentar },
            EstadoSesion.Protegida => m with { QueHacer = Tr("Tienes la sesión en {0}, pero {0} la protege para que otros programas no la lean. Elige Firefox en Ajustes, o exporta desde {0} un archivo de cookies.", donde), Remedio = Remedio.Reintentar },
            EstadoSesion.EnUso => m with { QueHacer = Tr("{0} no deja mirar su sesión mientras está abierto. Ciérralo del todo y pulsa «Reintentar».", donde), Remedio = Remedio.Reintentar },
            _ => new((f == Fallo.RequiereSesion, archivo) switch
                {
                    (true, true) => Tr("{0} no ha aceptado la sesión de tu archivo de cookies.", red), (true, false) => Tr("{0} no ha aceptado la sesión de {1}.", red, donde),
                    (false, true) => Tr("Tampoco se puede ver con la sesión de tu archivo de cookies."), _ => Tr("Tampoco se puede ver con la sesión de {0}.", donde)
                },
                archivo ? Tr("Abre el enlace en el navegador. Si allí no se ve, tu cuenta no tiene permiso; si pide entrar, la sesión ha caducado.")
                    : Tr("Abre el enlace en {0}. Si allí no se ve, tu cuenta no tiene permiso; si pide entrar, la sesión ha caducado.", donde), Remedio.Reintentar)
        };
    }

    static Mensaje Explicar(Fallo f, string red) => f switch
    {
        Fallo.Ninguno => new(Tr("Todo ha ido bien."), "", Remedio.Ninguno),
        Fallo.RequiereSesion => new(Tr("{0} solo enseña esto con la sesión iniciada.", red),
            Tr("Si tienes cuenta en {0}, puedes usar la sesión de tu navegador.", red), Remedio.UsarSesion),
        Fallo.Privado => new(Tr("La publicación es privada."),
            Tr("Solo se puede descargar si tu cuenta de {0} tiene permiso para verla.", red), Remedio.UsarSesion),
        Fallo.Eliminado => new(Tr("La publicación no existe o se ha eliminado."),
            Tr("Abre el enlace en el navegador para comprobarlo."), Remedio.Ninguno),
        Fallo.LimiteEdad => new(Tr("Tiene límite de edad y {0} pide iniciar sesión.", red),
            Tr("Puedes usar la sesión de tu navegador si tu cuenta tiene acceso."), Remedio.UsarSesion),
        Fallo.BloqueoPais => new(Tr("No está disponible en tu país."),
            Tr("Lo ha decidido quien lo publicó. Desde aquí no se puede descargar."), Remedio.Ninguno),
        Fallo.DemasiadasPeticiones => new(Tr("{0} ha recibido demasiadas peticiones y ha pedido parar.", red),
            Tr("Las descargas de {0} se detienen unos {1} minutos. Prueba después.", red, FrenoRedes.Espera.TotalMinutes), Remedio.Reintentar),
        Fallo.Robot => new(Tr("{0} quiere comprobar que no eres un robot.", red),
            Tr("Espera un rato antes de volver a intentarlo."), Remedio.Reintentar),
        Fallo.SinEspacio => new(Tr("No queda espacio en el disco."),
            Tr("Libera espacio o elige otra carpeta y reintenta."), Remedio.CambiarCarpeta),
        Fallo.SinPermiso => new(Tr("No se puede guardar en la carpeta elegida."),
            Tr("Elige otra carpeta en la que puedas escribir."), Remedio.CambiarCarpeta),
        Fallo.SinConexion => new(Tr("No se ha podido conectar con {0}.", red),
            Tr("Revisa tu internet y reintenta."), Remedio.Reintentar),
        Fallo.TiempoAgotado => new(Tr("{0} ha tardado demasiado en contestar.", red),
            Tr("Reintenta dentro de un momento."), Remedio.Reintentar),
        Fallo.Drm => new(Tr("Está protegido contra copia (DRM)."),
            Tr("Esta aplicación no descarga contenido protegido."), Remedio.Ninguno),
        Fallo.FormatoNoDisponible => new(Tr("Ese formato no existe en este enlace."),
            Tr("Elige otro formato; MP4 es el más seguro."), Remedio.CambiarFormato),
        Fallo.NoCompatible => new(Tr("Esta página no es compatible."),
            Tr("Comprueba que el enlace sea el de una publicación concreta."), Remedio.Ninguno),
        Fallo.SinContenido => new(Tr("No se ha encontrado nada que descargar en el enlace."),
            Tr("Comprueba que la publicación tenga vídeo, audio o fotos propios y no un enlace a otra web."), Remedio.Ninguno),
        Fallo.EsLista => new(Tr("Lleva a otra lista, no a una publicación."),
            Tr("Busca su enlace aparte para elegir qué descargar."), Remedio.Ninguno),
        Fallo.SinEmitir => new(Tr("Ahora mismo no está en directo."),
            Tr("Vuelve a buscar el enlace cuando empiece la emisión."), Remedio.Reintentar),
        Fallo.FaltaMotor => new(Tr("Falta un motor de descarga o Windows no lo ha dejado abrir."),
            Tr("Extrae el ZIP completo y comprueba que el antivirus no haya apartado nada de la carpeta «bin»."), Remedio.ActualizarMotores),
        Fallo.CookiesIlegibles => new(Tr("No se han podido leer las cookies."),
            Tr("Cierra el navegador del todo y reintenta. Si usas un archivo de cookies, comprueba en Ajustes que siga en su sitio."), Remedio.Reintentar),
        Fallo.PaginaCambiada => new(Tr("{0} ha cambiado su página y ya no se puede leer.", red),
            Tr("Hará falta una versión nueva de la aplicación. No depende de tu lista ni de tu cuenta."), Remedio.Ninguno),
        _ => new(Tr("Ha fallado por un motivo que la aplicación no reconoce."),
            Tr("Actualiza los motores de descarga y reintenta. Si sigue igual, copia el detalle técnico."), Remedio.ActualizarMotores)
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
