using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MediaDropDownloader.Core;

/// <summary>Segura se descarga sin preguntar; dudosa espera a que alguien la confirme.</summary>
public enum Coincidencia { Segura, Dudosa, NoEncontrada }

/// <summary>Por qué una candidata puede no ser la canción pedida.</summary>
public enum Reparo { Titulo, Artista, Duracion, Directo, Remix, Version, Karaoke, Instrumental, Acelerada, Canal }

/// <summary>Un resultado de YouTube Music o de YouTube.</summary>
public sealed record Candidata(string Id, string Titulo, string Canal, double? Segundos)
{
    /// <summary>El título en el idioma de la canción, si la búsqueda lo da distinto: «光るなら» y «Hikarunara».</summary>
    public string? OtroTitulo { get; init; }
    public IReadOnlyList<string> Artistas { get; init; } = [];
    public string? Album { get; init; }
    public int? Ano { get; init; }
    /// <summary>Sale del catálogo de canciones de YouTube Music: es el audio que ha entregado la discográfica.</summary>
    public bool DeCatalogo { get; init; }
    public Uri Enlace => new($"https://{(DeCatalogo ? "music" : "www")}.youtube.com/watch?v={Id}");
}

public sealed record Valorada(Candidata Candidata, double Nota, IReadOnlyList<Reparo> Reparos);

/// <param name="Candidatas">De mejor a peor. Vacía si no se ha encontrado nada parecido.</param>
public sealed record Encontrada(CancionPedida Pedida, Coincidencia Estado, IReadOnlyList<Valorada> Candidatas);

/// <summary>
/// Busca en YouTube Music las canciones que se han leído de Spotify. Primero en su catálogo de canciones, que tiene la
/// grabación de estudio con su álbum; lo que no quede claro se busca también en YouTube.
/// </summary>
public sealed class BuscadorMusica(Motores motores, int aLaVez = 3)
{
    const string Red = "YouTube";
    const int Ensenadas = 5;
    static readonly TimeSpan Limite = TimeSpan.FromMinutes(1);

    sealed class Parada(Fallo f) : Exception { public Fallo Fallo => f; }

    /// <summary>Las busca todas, de tres en tres pero con la pausa de siempre entre peticiones. Avisa de cada una desde cualquier hilo.</summary>
    /// <returns>Ninguno, o el motivo por el que se ha parado: con un 429 no se pide nada más.</returns>
    public async Task<Fallo> Buscar(IEnumerable<CancionPedida> canciones, Action<Encontrada> alEncontrar, CancellationToken cancelar = default)
    {
        using var todas = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
        var motivo = Fallo.Ninguno;
        try
        {
            await Parallel.ForEachAsync(canciones, new ParallelOptions { MaxDegreeOfParallelism = aLaVez, CancellationToken = todas.Token }, async (c, t) =>
            {
                try { alEncontrar(await Una(c, t)); }
                catch (Parada p) { motivo = p.Fallo; todas.Cancel(); }
            });
        }
        catch (OperationCanceledException) when (!cancelar.IsCancellationRequested) { }
        return motivo;
    }

    async Task<Encontrada> Una(CancionPedida c, CancellationToken cancelar)
    {
        // En YouTube, un guion pegado a una palabra la excluye: «Beneath the Mask -rain-» no se encontraría.
        string que = Regex.Replace($"{c.Artista} {c.Titulo}", @"(?<!\S)[-–]+(?=\S)", "");
        var idioma = Parecido.Idioma(que);
        // El catálogo solo da título e identificador: de lo que se parece se piden los detalles, que son lo lento.
        var titulos = Leer(await Pedir(motores.Argumentos.BuscarEnCatalogo(que, idioma), cancelar), true);
        // Las que ya en el título dicen ser otra versión van detrás.
        var parecidas = titulos.Where(t => Parecido.Titulo(c, t) >= 0.8).OrderBy(t => Parecido.OtraVersion(c, t)).Take(2).ToArray();
        if (parecidas.Length == 0) parecidas = [.. titulos.Take(1)];
        List<Candidata> hay = parecidas.Length == 0 ? [] : Leer(await Pedir(motores.Argumentos.Detalles(parecidas.Select(p => p.Enlace), idioma), cancelar), true);
        hay = [.. hay.Select(h => titulos.Find(t => t.Id == h.Id) is { } t && t.Titulo != h.Titulo ? h with { OtroTitulo = t.Titulo } : h)];
        var e = Decidir(c, hay);
        if (e.Estado == Coincidencia.Segura) return e;
        hay.AddRange(Leer(await Pedir(motores.Argumentos.BuscarEnYouTube(que), cancelar), false).Where(y => hay.All(x => x.Id != y.Id)));
        return Decidir(c, hay);
    }

    async Task<string> Pedir(IReadOnlyList<string> argumentos, CancellationToken cancelar)
    {
        if (motores.Freno.Queda(Red) != null) throw new Parada(Fallo.DemasiadasPeticiones);
        await motores.Freno.Turno(Red, cancelar);
        // Mientras se esperaba el turno, otra búsqueda puede haber recibido el 429.
        if (motores.Freno.Queda(Red) != null) throw new Parada(Fallo.DemasiadasPeticiones);
        var s = await motores.Lanzar(Argumentos.YtDlp, argumentos, Redes.DeNombre(Red), null, limite: Limite, cancelar: cancelar);
        if (s.Errores.Contains("ERROR"))
        {
            var f = Fallos.Clasificar(s.Errores);
            motores.Freno.Anotar(Red, f);
            // Lo demás (un vídeo retirado, por ejemplo) solo afecta a esa canción.
            if (f is Fallo.DemasiadasPeticiones or Fallo.Robot or Fallo.SinConexion or Fallo.FaltaMotor) throw new Parada(f);
        }
        return s.Texto;
    }

    /// <summary>Un resultado por línea, en JSON.</summary>
    internal static List<Candidata> Leer(string texto, bool catalogo)
    {
        var r = new List<Candidata>();
        foreach (var l in texto.Split('\n').Where(l => l.StartsWith('{')))
            try
            {
                using var doc = JsonDocument.Parse(l);
                var o = doc.RootElement;
                if (LectorAnalisis.Texto(o, "id") is not { } id || LectorAnalisis.Texto(o, "title") is not { } t) continue;
                r.Add(new(id, t, LectorAnalisis.Texto(o, "channel") ?? "", LectorAnalisis.Numero(o, "duration"))
                {
                    DeCatalogo = catalogo, Album = LectorAnalisis.Texto(o, "album"), Ano = LectorAnalisis.Numero(o, "release_year") is > 1900 and < 2200 and var a ? (int)a : null,
                    Artistas = o.TryGetProperty("artists", out var x) && x.ValueKind == JsonValueKind.Array ? [.. x.EnumerateArray().Where(y => y.ValueKind == JsonValueKind.String).Select(y => y.GetString()!)] : []
                });
            }
            catch (JsonException) { }
        return r;
    }

    /// <summary>Ordena las candidatas y dice si hay una segura.</summary>
    public static Encontrada Decidir(CancionPedida c, IEnumerable<Candidata> hay)
    {
        var v = hay.Select(x => Parecido.Valorar(c, x)).OfType<Valorada>().OrderByDescending(x => x.Nota).Take(Ensenadas).ToArray();
        return new(c, v.Length == 0 ? Coincidencia.NoEncontrada : v[0].Reparos.Count == 0 ? Coincidencia.Segura : Coincidencia.Dudosa, v);
    }
}

/// <summary>Compara una canción pedida con un resultado: título, artista, duración y si es otra versión.</summary>
public static partial class Parecido
{
    /// <summary>Lo que puede cambiar la duración de una misma grabación entre un sitio y otro.</summary>
    const double Margen = 3;

    // Los reparos por versión se buscan en lo que sobra del título, para que «Live Forever» no parezca un directo.
    static readonly (Reparo Cual, Regex Patron)[] Versiones =
    [
        (Reparo.Karaoke, Expresion("karaoke|off vocal|backing track|カラオケ")),
        (Reparo.Instrumental, Expresion("instrumental|inst")),
        (Reparo.Acelerada, Expresion("sped up|speed up|spedup|slowed|reverb|nightcore|8d|bass boosted|acelerad[ao]|ralentizad[ao]|(1|10|one) (hours?|horas?)|loop")),
        (Reparo.Directo, Expresion("live|en vivo|(en )?directo|concert|concierto|first take|unplugged|ao vivo|sessions?|sesion(es)?|festival|ライブ")),
        (Reparo.Remix, Expresion("remix(es)?|mashup|bootleg|rework|extended|megamix|mix")),
        (Reparo.Version, Expresion("cover(s|ed)?|covering|version|ver|acoustic|acustic[ao]|piano|orchestral|a ?cappella|demo|maqueta|clean|edit|tv size|reaction|parodia|parody|guitar|drum|歌ってみた"))
    ];
    /// <summary>Si la propia lista pide esa versión: entonces el reparo es que lo encontrado no lo es.</summary>
    public static bool Pide(CancionPedida c, Reparo r) => Versiones.Any(v => v.Cual == r && v.Patron.IsMatch(Llano(c.Titulo)));

    static Regex Expresion(string p) => new($@"(?<![\p{{L}}\p{{N}}])({p})(?![\p{{L}}\p{{N}}])", RegexOptions.CultureInvariant);

    /// <summary>Discos de versiones: «J-Pop Cover Vol. 14», «A Tribute to…».</summary>
    static readonly Regex DeVersiones = Expresion("covers?|tribute|tributo|karaoke|カバー|カラオケ|lullaby renditions|made famous by|in the style of");

    // Lo que se añade a un título sin que cambie la canción.
    static readonly Regex Relleno = Expresion(@"official|oficial|music|video ?clip|video|audio|lyrics?|letras?|visuali[sz]er|hd|hq|4k|m v|mv|remaster(ed|izado)?|mono|stereo|explicit|original (mix|version)|"
        + "(album|single|radio|studio|original|main) (version|edit)|prod(uced)?( by)? .*|from .*|(19|20)\\d\\d|full|opening|ending|op|ed|ost|soundtrack|theme|clip|with|con|y|and|by|the|bonus track");

    /// <summary>En minúsculas, sin tildes, con los símbolos de ancho completo como los normales y sin signos.</summary>
    internal static string Llano(string t)
    {
        var sb = new StringBuilder();
        foreach (char c in t.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            // Las marcas del japonés (か y が) sí distinguen palabras.
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark && c is not ('\u3099' or '\u309A')) continue;
            if (c is '\'' or '’' or 'ʼ' or '´' or '`') continue;
            sb.Append(char.IsLetterOrDigit(c) || c is '\u3099' or '\u309A' ? c : ' ');
        }
        return Espacios().Replace(sb.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
    }
    static string Junto(string llano) => llano.Replace(" ", "");

    /// <summary>El título sin «(feat. …)» ni lo que va entre paréntesis o detrás de un guion, y aparte eso último.</summary>
    static (string[] Nombres, string Anadido) Partir(string titulo)
    {
        string t = Invitados().Replace(titulo.Normalize(NormalizationForm.FormKC), " ");
        var anadido = new List<string>();
        string nucleo = Entre().Replace(t, m => { anadido.Add(m.Groups[1].Value); return " "; });
        var trozos = Guion().Split(nucleo).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        if (trozos.Length == 0) return ([Llano(titulo) is { Length: > 0 } l ? l : titulo.ToLowerInvariant()], "");
        // «オトノケ - Otonoke» es el mismo título en dos alfabetos; «Life - Remix» es otra versión.
        var nombres = new List<string> { Llano(trozos[0]) };
        foreach (var x in trozos.Skip(1)) if (OtroAlfabeto(trozos[0], x)) nombres.Add(Llano(x)); else anadido.Add(x);
        if (trozos.Length > 1) nombres.Add(Llano(string.Join(' ', trozos)));
        nombres.RemoveAll(n => n.Length == 0);
        return nombres.Count > 0 ? ([.. nombres], Llano(string.Join(" ", anadido))) : ([titulo.ToLowerInvariant()], "");
    }

    static bool Latino(string t) => t.Any(char.IsLetter) && t.Where(char.IsLetter).All(c => c < 0x250);
    static bool OtroAlfabeto(string a, string b) => a.Any(char.IsLetter) && b.Any(char.IsLetter) && Latino(a) != Latino(b);

    /// <summary>De 0 a 1.</summary>
    internal static double Titulo(CancionPedida c, Candidata x) => Titulo(Partir(c.Titulo).Nombres, c, x);

    static double Titulo(string[] nombres, CancionPedida c, Candidata x)
    {
        string entero = Llano(Invitados().Replace(x.Titulo.Normalize(NormalizationForm.FormKC), " "));
        // Los trozos del título del vídeo, sin el artista: «LiSA『紅蓮華』-MUSiC CLiP-» tiene tres.
        var trozos = Trozos().Split(x.Titulo.Normalize(NormalizationForm.FormKC)).Select(Llano).Append(entero).Append(SinArtistas(entero, c, x))
            .Select(t => Junto(Relleno.Replace(t, " "))).Concat(Trozos().Split(x.Titulo).Select(t => Junto(Llano(t)))).Where(t => t.Length > 0).DefaultIfEmpty("").ToHashSet(); // Hay títulos que son solo un emoji.
        double mejor = 0;
        foreach (var n in nombres)
        {
            string j = Junto(n), k = Junto(Relleno.Replace(n, " "));
            if (trozos.Contains(j) || k.Length > 0 && trozos.Contains(k)) return 1;
            // En los alfabetos sin espacios no se pueden separar las palabras.
            if (Latino(n) ? $" {entero} ".Contains($" {n} ") : j.Length > 1 && Junto(entero).Contains(j)) mejor = Math.Max(mejor, 0.9);
            else mejor = Math.Max(mejor, trozos.Max(t => Comunes(j, t)) * 0.95);
        }
        return mejor;
    }

    static string SinArtistas(string llano, CancionPedida c, Candidata x)
    {
        foreach (var a in c.Artistas.Concat(x.Artistas).Append(x.Canal).Select(Llano).Where(a => a.Length > 0).OrderByDescending(a => a.Length))
            llano = $" {llano} ".Replace($" {a} ", " ").Trim();
        return llano;
    }

    /// <summary>Cuántas parejas de letras comparten (coeficiente de Dice).</summary>
    static double Comunes(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return a == b ? 1 : 0;
        var deB = Enumerable.Range(0, b.Length - 1).GroupBy(i => b.Substring(i, 2)).ToDictionary(g => g.Key, g => g.Count());
        int iguales = 0;
        for (int i = 0; i < a.Length - 1; i++) if (deB.TryGetValue(a.Substring(i, 2), out int n) && n > 0) { iguales++; deB[a.Substring(i, 2)] = n - 1; }
        return 2.0 * iguales / (a.Length + b.Length - 2);
    }

    static bool EsArtista(CancionPedida c, Candidata x)
    {
        // En el catálogo canta el primero; detrás van quienes la compusieron, que también salen en las versiones de otra gente.
        // En un vídeo cualquiera cuenta además lo que pone en el título.
        var suyos = x.Artistas.Take(1).Append(x.Canal).Concat(x.DeCatalogo ? [] : [x.Titulo]).Select(t => Llano(t)).ToArray();
        return c.Artistas.Select(Llano).Any(a => a.Length > 0 && suyos.Any(s => $" {s} ".Contains($" {a} ") || Junto(a).Length > 3 && Junto(s).Contains(Junto(a)) || s.Length > 3 && $" {a} ".Contains($" {s} ")));
    }

    static bool EsOficial(CancionPedida c, Candidata x)
    {
        if (x.DeCatalogo || x.Canal.EndsWith(" - Topic") || x.Canal.EndsWith(" - トピック") || x.Canal.EndsWith(" - 주제")) return true;
        string canal = Junto(Llano(Canales().Replace(x.Canal, "")));
        return c.Artistas.Select(a => Junto(Llano(a))).Any(a => a.Length > 0 && canal == a);
    }

    /// <summary>Los títulos japoneses y coreanos se piden en su idioma, para poder compararlos.</summary>
    internal static string? Idioma(string t) => t.Any(c => c is >= '\uAC00' and <= '\uD7A3') ? "ko" : t.Any(c => c is >= '\u3041' and <= '\u30FF' or >= '\u4E00' and <= '\u9FFF') ? "ja" : null;

    /// <summary>Null si no se parece en nada.</summary>
    public static Valorada? Valorar(CancionPedida c, Candidata x)
    {
        var v = Con(c, x);
        if (x.OtroTitulo is null || Con(c, x with { Titulo = x.OtroTitulo }) is not { } otro || v?.Nota >= otro.Nota) return v;
        return otro with { Candidata = x };
    }

    static Valorada? Con(CancionPedida c, Candidata x)
    {
        var (nombres, anadido) = Partir(c.Titulo);
        double titulo = Titulo(nombres, c, x), dif = x.Segundos is { } s ? Math.Abs(s - c.Segundos) : double.MaxValue;
        bool artista = EsArtista(c, x);
        bool otroAlfabeto = Latino(c.Titulo) != Latino(x.Titulo);
        // Escritos en alfabetos distintos no se pueden comparar. Si lo demás coincide va la primera, pero hay que confirmarla.
        if (artista && EsOficial(c, x) && dif <= 1.5 && otroAlfabeto) titulo = Math.Max(titulo, 0.8);
        if (!(titulo >= 0.6 && (artista || dif <= 10)) && !(artista && dif <= (otroAlfabeto ? 10 : Margen))) return null;

        var reparos = new List<Reparo>();
        if (titulo < 0.9) reparos.Add(Reparo.Titulo);
        if (!artista) reparos.Add(Reparo.Artista);
        if (dif > Margen) reparos.Add(Reparo.Duracion);
        reparos.AddRange(DeVersion(c, x, nombres, anadido));
        if (!EsOficial(c, x)) reparos.Add(Reparo.Canal);

        double nota = 45 * titulo + (artista ? 25 : 0) + 25 * Math.Max(0, 1 - Math.Max(0, dif - 1) / 20) + (x.DeCatalogo ? 5 : 0)
            - 30 * reparos.Count(r => r is >= Reparo.Directo and <= Reparo.Acelerada) - (reparos.Contains(Reparo.Canal) ? 4 : 0);
        return new(x, Math.Round(nota, 1), reparos);
    }

    internal static bool OtraVersion(CancionPedida c, Candidata x) { var (nombres, anadido) = Partir(c.Titulo); return DeVersion(c, x, nombres, anadido).Count > 0; }

    /// <summary>Si es un directo, un remix, un karaoke... y no se ha pedido, o al revés.</summary>
    static List<Reparo> DeVersion(CancionPedida c, Candidata x, string[] nombres, string anadido)
    {
        var reparos = new List<Reparo>();
        // Lo que sobra a cada uno al quitarle el nombre de la canción.
        string sobra = SinArtistas(Llano(Invitados().Replace(x.Titulo.Normalize(NormalizationForm.FormKC), " ")), c, x);
        foreach (var n in nombres.OrderByDescending(n => n.Length)) sobra = Latino(n) ? $" {sobra} ".Replace($" {n} ", " ").Trim() : sobra.Replace(n, " ");
        sobra = Neutro().Replace(sobra, " ");
        string pedido = Neutro().Replace(anadido, " "), album = x.Album is null ? "" : Llano(x.Album);
        foreach (var (cual, patron) in Versiones)
            if (patron.IsMatch(sobra) != patron.IsMatch(pedido) && !(patron.IsMatch(pedido) && patron.IsMatch(Llano(x.Titulo)))
                || cual == Reparo.Directo && patron.IsMatch(album) && !patron.IsMatch(pedido) && album != nombres[0]) reparos.Add(cual);
        if (DeVersiones.IsMatch(album) && !DeVersiones.IsMatch(pedido) && !reparos.Contains(Reparo.Version)) reparos.Add(Reparo.Version);
        // «Blue Version»: si pide una en concreto, tiene que ponerlo.
        if (reparos.Count == 0 && Relleno.Replace(pedido, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } w && !w.All(p => $" {Llano(x.Titulo)} ".Contains($" {p} "))) reparos.Add(Reparo.Version);
        return reparos;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Espacios();
    [GeneratedRegex(@"[(\[]\s*(?:feat|ft|featuring|with|con)\b[^)\]]*[)\]]|\s(?:feat|ft|featuring)\b\.?[^()\[\]\-|/]*", RegexOptions.IgnoreCase)] private static partial Regex Invitados();
    [GeneratedRegex(@"[(\[【〔「『～]([^()\[\]【】〔〕「」『』～]*)[)\]】〕」』～]")] private static partial Regex Entre();
    [GeneratedRegex(@"\s[-–—]\s?|-(?=[^-]+-$)|-$")] private static partial Regex Guion();
    [GeneratedRegex(@"\s[-–—ー]\s?|[-–—]\s|[/|／｜:：()\[\]【】「」『』〔〕""“”]|-(?=[^-]+-)")] private static partial Regex Trozos();
    [GeneratedRegex(@"(?<!\w)(vevo|official|oficial|channel|canal|youtube|music)(?!\w)|VEVO$", RegexOptions.IgnoreCase)] private static partial Regex Canales();
    [GeneratedRegex(@"(?<!\w)((album|single|studio|original|main) version|original mix|(full|hd|long) ?ver(sion)?)(?!\w)")] private static partial Regex Neutro();
}
