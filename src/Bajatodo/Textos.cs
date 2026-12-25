using System.Globalization;
using Bajatodo.Nucleo;

namespace Bajatodo;

/// <summary>Cómo se escriben tamaños, tiempos y nombres en pantalla.</summary>
public static class Textos
{
    static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    public static string Tamano(double b) => b switch
    {
        < 1024 * 1024 => string.Create(Es, $"{Math.Max(1, b / 1024):0} KB"),
        < 100 * 1048576.0 => string.Create(Es, $"{b / 1048576:0.#} MB"),
        < 1073741824.0 => string.Create(Es, $"{b / 1048576:0} MB"),
        _ => string.Create(Es, $"{b / 1073741824:0.#} GB")
    };

    public static string Duracion(double segundos)
    {
        var t = TimeSpan.FromSeconds(Math.Round(segundos));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string Queda(TimeSpan t) =>
        t.TotalSeconds < 60 ? $"{Math.Max(1, t.TotalSeconds):0} s" : t.TotalMinutes < 60 ? $"{t.TotalMinutes:0} min" : $"{(int)t.TotalHours} h {t.Minutes} min";

    /// <summary>«Hoy», «Ayer» o «Lunes, 22 de diciembre».</summary>
    public static string Dia(DateTime f, DateTime ahora)
    {
        int dias = (ahora.Date - f.Date).Days;
        if (dias is 0 or 1) return dias == 0 ? "Hoy" : "Ayer";
        string t = f.ToString(f.Year == ahora.Year ? "dddd, d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", Es);
        return char.ToUpper(t[0], Es) + t[1..];
    }

    /// <summary>Una carpeta escrita para leerla: «Descargas / Bajatodo / YouTube».</summary>
    public static string Ruta(string ruta, string separador = " / ")
    {
        string d = Carpetas.Descargas();
        return (ruta.StartsWith(d, StringComparison.OrdinalIgnoreCase) ? "Descargas" + ruta[d.Length..] : ruta).Replace("\\", separador);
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

    public static string Idioma(Subtitulo s)
    {
        bool original = s.Idioma.EndsWith("-orig");
        string codigo = original ? s.Idioma[..^5] : s.Idioma, nombre = s.Nombre;
        try
        {
            var c = CultureInfo.GetCultureInfo(codigo, predefinedOnly: true);
            string n = NombreEs(c);
            if (n.Length > 0) nombre = n;
        }
        catch (CultureNotFoundException) { }
        nombre = nombre.Length > 0 ? char.ToUpper(nombre[0], Es) + nombre[1..] : codigo;
        return nombre + (original ? " original" : "") + (s.Automatico ? ", automáticos" : ", del autor");
    }

    // DisplayName sale en el idioma de la interfaz, que App fija en español.
    static string NombreEs(CultureInfo c)
    {
        var antes = CultureInfo.CurrentUICulture;
        try { CultureInfo.CurrentUICulture = Es; return c.DisplayName; }
        finally { CultureInfo.CurrentUICulture = antes; }
    }

    public static string Contenido(Analisis a) =>
        a.EsLista ? $"lista de {a.Elementos} elementos"
        : a.Directo ? "en directo"
        : a.Elementos > 1 ? $"{a.Elementos} {(!a.TieneImagenes || a.SoloFotos.Count == 0 && a.TieneVideo ? "vídeos" : a.TieneVideo ? "fotos y vídeos" : "fotos")}"
        : a.SoloFotos.Count > 0 || a is { TieneVideo: false, TieneAudio: false } ? "foto"
        : (a.TieneVideo ? "vídeo" : "audio") + (a.Segundos is > 0 and { } s ? " de " + Duracion(s) : "");
}
