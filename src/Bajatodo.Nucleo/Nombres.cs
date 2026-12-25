using System.Globalization;
using System.Text;

namespace Bajatodo.Nucleo;

public static class Nombres
{
    static readonly HashSet<string> Reservados = new(
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n, "LPT" + n })),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Convierte cualquier título en un nombre de archivo que Windows acepta.</summary>
    public static string Seguro(string? texto, int maximo = 120)
    {
        var sb = new StringBuilder();
        var letras = StringInfo.GetTextElementEnumerator((texto ?? "").Normalize());
        while (letras.MoveNext()) // Por letras completas, para no partir un emoji por la mitad.
        {
            string l = letras.GetTextElement();
            if (l.Length == 1)
            {
                char c = l[0];
                if (char.IsControl(c) || char.IsWhiteSpace(c)) l = " ";
                else if (Path.GetInvalidFileNameChars().Contains(c)) l = "_";
                else if (char.IsSurrogate(c)) l = "_";
            }
            if (l == " " && (sb.Length == 0 || sb[^1] == ' ')) continue;
            if (sb.Length + l.Length > maximo) break;
            sb.Append(l);
        }
        string s = sb.ToString().TrimEnd(' ', '.');
        if (s.Length == 0) return "Sin título";
        return Reservados.Contains(s.Split('.')[0].TrimEnd()) ? "_" + s : s;
    }

    /// <summary>Mueve sin sobrescribir nunca: añade « (2)», « (3)»... (lección 2).</summary>
    public static string MoverSinPisar(string origen, string carpeta, string nombre)
    {
        Directory.CreateDirectory(carpeta);
        string ext = Path.GetExtension(origen);
        for (int n = 1; ; n++)
        {
            string destino = Path.Combine(carpeta, nombre + (n == 1 ? "" : $" ({n})") + ext);
            if (File.Exists(destino)) continue;
            // Si otra descarga crea el mismo nombre justo ahora, Move falla y se prueba el siguiente.
            try { File.Move(origen, destino, overwrite: false); return destino; }
            catch (IOException) when (File.Exists(destino)) { }
        }
    }
}
