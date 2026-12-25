using System.Globalization;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

/// <summary>Cómo se escriben tamaños, tiempos y nombres en pantalla.</summary>
public static class Textos
{
    public static string Tamano(double b) => b switch
    {
        < 1024 * 1024 => Tr("{0:0} KB", Math.Max(1, b / 1024)),
        < 100 * 1048576.0 => Tr("{0:0.#} MB", b / 1048576),
        < 1073741824.0 => Tr("{0:0} MB", b / 1048576),
        _ => Tr("{0:0.#} GB", b / 1073741824)
    };

    public static string Duracion(double segundos)
    {
        var t = TimeSpan.FromSeconds(Math.Round(segundos));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>Como «3:15», y si no es un segundo justo, con su décima: «3:15,4».</summary>
    public static string HoraExacta(double segundos)
    {
        double s = Math.Round(segundos, 1), entero = Math.Floor(s);
        int decima = (int)Math.Round((s - entero) * 10);
        return Duracion(entero) + (decima == 0 ? "" : Cultura.NumberFormat.NumberDecimalSeparator + decima);
    }

    public static string Queda(TimeSpan t) =>
        t.TotalSeconds < 60 ? Tr("{0:0} s", Math.Max(1, t.TotalSeconds)) : t.TotalMinutes < 60 ? Tr("{0:0} min", t.TotalMinutes) : Tr("{0} h {1} min", (int)t.TotalHours, t.Minutes);

    /// <summary>«Hoy», «Ayer» o «Lunes, 22 de diciembre».</summary>
    public static string Dia(DateTime f, DateTime ahora)
    {
        int dias = (ahora.Date - f.Date).Days;
        if (dias is 0 or 1) return dias == 0 ? Tr("Hoy") : Tr("Ayer");
        return Mayuscula(f.ToString(f.Year == ahora.Year ? Tr("dddd, d 'de' MMMM") : Tr("d 'de' MMMM 'de' yyyy"), Cultura));
    }

    public static string Hora(DateTime f) => f.ToString("t", Cultura);
    public static string Mayuscula(string t) => t.Length == 0 ? t : char.ToUpper(t[0], Cultura) + t[1..];
    /// <summary>En mitad de una frase: los días, meses e idiomas van en minúscula en español, pero no en inglés.</summary>
    public static string EnFrase(string t) => t.Length > 0 && (Actual.Codigo is "es" or "fr" or "pt" or "ru" || t == Tr("Hoy") || t == Tr("Ayer")) ? char.ToLower(t[0], Cultura) + t[1..] : t;
    /// <summary>Varios datos seguidos, con la coma de cada idioma. Los vacíos se saltan.</summary>
    public static string Unir(params IEnumerable<string> partes) => string.Join(Tr(", "), partes.Where(p => p.Length > 0));

    /// <summary>Una carpeta escrita para leerla: «Descargas / Media Drop Downloader / YouTube».</summary>
    public static string Ruta(string ruta, string separador = " / ")
    {
        string d = Carpetas.Descargas();
        return (ruta.StartsWith(d, StringComparison.OrdinalIgnoreCase) ? Tr("Descargas") + ruta[d.Length..] : ruta).Replace("\\", separador);
    }

    /// <summary>Entiende «90», «1:30» y «1:02:03», con decimales en los segundos.</summary>
    public static TimeSpan? LeerHora(string? texto)
    {
        var p = (texto ?? "").Trim().Replace(',', '.').Split(':');
        if (p.Length > 3) return null;
        double total = 0;
        for (int i = 0; i < p.Length; i++)
        {
            bool ultimo = i == p.Length - 1;
            if (!double.TryParse(p[i], ultimo ? NumberStyles.AllowDecimalPoint : NumberStyles.None, CultureInfo.InvariantCulture, out double v)
                || (i > 0 && v >= 60) || v > 1e6) return null;
            total = total * 60 + v;
        }
        return TimeSpan.FromSeconds(total);
    }

    public static string Idioma(Subtitulo s) => (s.Idioma.EndsWith("-orig"), s.Automatico) switch
    {
        (true, true) => Tr("{0} original, automáticos", NombreIdioma(s)),
        (true, false) => Tr("{0} original, del autor", NombreIdioma(s)),
        (false, true) => Tr("{0}, automáticos", NombreIdioma(s)),
        _ => Tr("{0}, del autor", NombreIdioma(s))
    };

    public static string NombreIdioma(Subtitulo s)
    {
        bool original = s.Idioma.EndsWith("-orig");
        string codigo = original ? s.Idioma[..^5] : s.Idioma, nombre = s.Nombre;
        try
        {
            var c = CultureInfo.GetCultureInfo(codigo, predefinedOnly: true);
            string n = Traducido(c);
            if (n.Length > 0) nombre = n;
        }
        catch (CultureNotFoundException) { }
        return nombre.Length > 0 ? Mayuscula(nombre) : codigo;
    }

    // DisplayName sale en el idioma de la interfaz, así que se pone la nuestra un momento.
    static string Traducido(CultureInfo c)
    {
        var antes = CultureInfo.CurrentUICulture;
        try { CultureInfo.CurrentUICulture = Cultura; return c.DisplayName; }
        finally { CultureInfo.CurrentUICulture = antes; }
    }

    public static string Contenido(Analisis a) =>
        a.EsLista ? Tr("varias publicaciones")
        : a.Directo ? Tr("en directo")
        : a.Elementos > 1 ? !a.TieneImagenes || a.SoloFotos.Count == 0 && a.TieneVideo ? Cuantos(a.Elementos, "{0} vídeo", "{0} vídeos")
            : a.TieneVideo ? Cuantos(a.Elementos, "{0} foto o vídeo", "{0} fotos y vídeos") : Fotos(a.Elementos)
        : a.SoloFotos.Count > 0 || a is { TieneVideo: false, TieneAudio: false } ? Tr("foto")
        : a.Segundos is > 0 and { } s ? a.TieneVideo ? Tr("vídeo de {0}", Duracion(s)) : Tr("audio de {0}", Duracion(s))
        : a.TieneVideo ? Tr("vídeo") : Tr("audio");

    // ---------- Colecciones ----------
    /// <summary>«Lista de YouTube», «Álbum de Nadir», «Hecha por ti».</summary>
    public static string Origen(Coleccion c) => c.Tipo switch
    {
        TipoColeccion.Lista => Tr("Lista de {0}", c.Red),
        TipoColeccion.Album => Tr("Álbum de {0}", c.Autor.Length > 0 ? c.Autor : c.Red),
        TipoColeccion.Perfil => Tr("Perfil de {0}", c.Red),
        _ => Tr("Hecha por ti")
    };

    /// <summary>«39 de 42 canciones», «8 vídeos, 20 fotos», «31 publicaciones».</summary>
    public static string Contar(Coleccion c, int faltan)
    {
        if (c.Cuantas + faltan == 0) return Tr("vacía");
        if (faltan > 0 && c.Cuantas + faltan is var t) return c.EsMusica ? Cuantos(t, "{1} de {0} canción", "{1} de {0} canciones", c.Cuantas) : Cuantos(t, "{1} de {0} publicación", "{1} de {0} publicaciones", c.Cuantas);
        if (c.Tipo == TipoColeccion.Perfil && !c.EsMusica) return Cuantos(c.Cuantas, "{0} publicación", "{0} publicaciones");
        return Unir(new[] { (Clase.Musica, c.Musica), (Clase.Video, c.Videos), (Clase.Foto, c.Fotos) }.Where(x => x.Item2 > 0).Select(x => Piezas(x.Item1, x.Item2)));
    }

    public static string Piezas(Clase c, int n) => c switch { Clase.Musica => Cuantos(n, "{0} canción", "{0} canciones"), Clase.Video => Cuantos(n, "{0} vídeo", "{0} vídeos"), _ => Fotos(n) };
    public static string Faltan(Coleccion c, int n) => n == 0 ? "" : c.EsMusica ? Cuantos(n, "Falta {0} canción", "Faltan {0} canciones") : Cuantos(n, "Falta {0} publicación", "Faltan {0} publicaciones");

    public static string Fotos(int n) => Cuantos(n, "{0} foto", "{0} fotos");
    public static string Archivos(int n) => Cuantos(n, "{0} archivo", "{0} archivos");
}
