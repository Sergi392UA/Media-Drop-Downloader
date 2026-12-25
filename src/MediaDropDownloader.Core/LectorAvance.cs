using System.Globalization;

namespace MediaDropDownloader.Core;

/// <summary>Entiende las líneas de progreso, que llevan un prefijo propio (lección 7).</summary>
public static class LectorAvance
{
    public const string Plantilla = "@P|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s" +
        "|%(progress.speed)s|%(progress.eta)s|%(info.vcodec)s|%(info.acodec)s|%(info.ext)s|%(info.playlist_autonumber)s|%(info.n_entries)s";

    public static Avance? Leer(string linea)
    {
        if (linea.StartsWith("@C")) return new(Etapa.Convirtiendo, null);
        var p = linea.Split('|');
        if (p.Length < 8 || p[0] != "@P" || p[7] is "vtt" or "srt" or "ass" or "json3" or "ttml") return null;
        double? f = Numero(p[1]) is { } hecho && Numero(p[2]) is > 0 and { } total ? Math.Min(1, hecho / total) : null;
        // Si imagen y sonido van en pistas separadas, la imagen ocupa el 90 % de la barra.
        if (p[6] == "none") f *= 0.9;
        else if (p[5] == "none" && p[7] is not "mp3") f = 0.9 + 0.1 * f;
        // En una publicación con varios vídeos, el avance es el del conjunto.
        int i = 0;
        if (p.Length >= 10 && Numero(p[8]) is >= 1 and { } cual && Numero(p[9]) is > 1 and { } cuantos)
        {
            i = (int)cual;
            f = Math.Min(1, (cual - 1 + (f ?? 0)) / cuantos);
        }
        return new(Etapa.Descargando, f)
        {
            Hechos = i,
            BytesPorSegundo = Numero(p[3]), Queda = Numero(p[4]) is { } s and < 1e7 ? TimeSpan.FromSeconds(s) : null
        };
    }

    static double? Numero(string t) => double.TryParse(t, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}
