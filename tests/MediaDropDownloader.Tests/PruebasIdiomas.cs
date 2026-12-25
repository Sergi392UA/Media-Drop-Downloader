using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

public sealed partial class PruebasIdiomas : IDisposable
{
    public void Dispose() => Idiomas.PonerEnEsteHilo(null);

    static readonly string[] Codigos = [.. Idiomas.Todos.Select(i => i.Codigo).Where(c => c != "es")];
    static string En(string codigo, Func<string> texto) { Idiomas.PonerEnEsteHilo(codigo); try { return texto(); } finally { Idiomas.PonerEnEsteHilo(null); } }

    /// <summary>Las frases que hay escritas en el código y en las pantallas. Si tienen plural, con su singular.</summary>
    static Dictionary<string, string?> Frases([CallerFilePath] string aqui = "")
    {
        var r = new Dictionary<string, string?>();
        string src = Path.Combine(Path.GetDirectoryName(aqui)!, "..", "..", "src");
        foreach (var f in new[] { "MediaDropDownloader", "MediaDropDownloader.Core" }.SelectMany(p => Directory.EnumerateFiles(Path.Combine(src, p))))
        {
            string s = File.ReadAllText(f);
            if (f.EndsWith(".xaml")) foreach (Match m in EnXaml().Matches(s)) r.TryAdd(m.Groups[1].Value, null);
            if (!f.EndsWith(".cs")) continue;
            s = Comentario().Replace(s, "");
            foreach (Match m in EnCodigo().Matches(s)) r.TryAdd(Regex.Unescape(m.Groups[1].Value), null);
            foreach (Match m in ConPlural().Matches(s)) r[Regex.Unescape(m.Groups[2].Value)] = Regex.Unescape(m.Groups[1].Value);
        }
        return r;
    }

    [Fact]
    public void Todas_las_frases_estan_en_todos_los_idiomas()
    {
        var frases = Frases();
        Assert.True(frases.Count > 400, $"Solo se han encontrado {frases.Count}");
        Assert.True(frases.Values.Count(v => v != null) > 15);
        string[] Huecos(string t) => [.. Hueco().Matches(t).Select(m => m.Value).Distinct().Order()];
        var mal = new List<string>();
        foreach (var c in Codigos)
        {
            var t = Idiomas.Leer(c);
            mal.AddRange(frases.Keys.Where(f => !t.ContainsKey(f)).Select(f => $"{c}: falta «{f}»"));
            mal.AddRange(t.Keys.Where(f => !frases.ContainsKey(f)).Select(f => $"{c}: sobra «{f}»"));
            if (t[", "] != "，" && !t[", "].EndsWith(' ')) mal.Add($"{c}: la coma va pegada");
            foreach (var (f, uno) in frases)
            {
                if (!t.TryGetValue(f, out var v)) continue;
                var formas = v.Split('|');
                if (formas.Length != (uno is null ? 1 : Idiomas.Formas(c))) mal.Add($"{c}: {formas.Length} formas en «{f}»");
                // En singular se puede decir «una» en lugar de {0}, pero los demás datos no pueden faltar.
                foreach (var x in formas)
                    if (string.IsNullOrWhiteSpace(x) || Huecos(x).Except(Huecos(f)).Any() || Huecos(f).Except(Huecos(x)).Any(h => uno is null || h != "{0}")) mal.Add($"{c}: datos distintos en «{f}» → «{x}»");
            }
        }
        Assert.True(mal.Count == 0, string.Join("\n", mal.Take(60)));
    }

    [Theory]
    [InlineData("en", 0, 1)] [InlineData("en", 1, 0)] [InlineData("fr", 0, 0)] [InlineData("fr", 2, 1)] [InlineData("zh", 5, 0)]
    [InlineData("ru", 1, 0)] [InlineData("ru", 21, 0)] [InlineData("ru", 11, 2)] [InlineData("ru", 3, 1)] [InlineData("ru", 13, 2)] [InlineData("ru", 5, 2)] [InlineData("ru", 0, 2)]
    [InlineData("ar", 0, 0)] [InlineData("ar", 1, 1)] [InlineData("ar", 2, 2)] [InlineData("ar", 7, 3)] [InlineData("ar", 11, 4)] [InlineData("ar", 99, 4)] [InlineData("ar", 100, 5)] [InlineData("ar", 103, 3)]
    public void Elige_la_forma_del_plural(string codigo, long n, int forma) => Assert.Equal(forma, Idiomas.Forma(codigo, n));

    [Fact]
    public void Cuenta_y_escribe_fechas_en_cada_idioma()
    {
        Assert.Equal("1 file", En("en", () => Textos.Archivos(1)));
        Assert.Equal("1,200 files", En("en", () => Textos.Archivos(1200)));
        Assert.Equal("5.2 MB", En("en", () => Textos.Tamano(5.2 * 1048576)));
        var hoy = new DateTime(2026, 12, 25, 18, 0, 0);
        Assert.Equal("Tuesday, December 22", En("en", () => Textos.Dia(new(2026, 12, 22), hoy)));
        // En todos se puede escribir cualquier fecha, y el año es el de las redes, no el islámico ni el budista.
        foreach (var c in Codigos) Assert.Contains("2025", En(c, () => Textos.Dia(new(2025, 1, 3), hoy)));
        Assert.Equal("English", En("en", () => Textos.NombreIdioma(new("en", "x", false))));
        Assert.Equal("Español", Textos.NombreIdioma(new("es", "Spanish", false)));
    }

    [Fact]
    public void Un_nombre_a_medida_vale_en_cualquier_idioma()
    {
        var d = new DatosNombre("Ana", "Pan", new(2026, 12, 20), "YouTube", "1080p", "abc", new(2026, 12, 25, 9, 5, 0)) { Album = "Mapas", Pista = "03", Lista = "Viaje", Posicion = "07" };
        string todo = string.Join(" - ", Plantilla.Datos.Select(x => x.Dato)), esperado = Plantilla.Nombre(todo, d);
        foreach (var c in Codigos)
        {
            string suya = En(c, () => Plantilla.EnPantalla(todo));
            Assert.Null(Plantilla.Desconocido(suya));
            Assert.Equal(todo, Plantilla.Canonica(suya));
            Assert.Equal(esperado, Plantilla.Nombre(suya, d));
        }
        Assert.Equal("{author} - {title}", En("en", () => Plantilla.EnPantalla(Plantilla.PorDefecto)));
        // Lo que no es un dato se queda como estaba.
        Assert.Equal("{nada} {título}", Plantilla.Canonica("{nada} {title}"));
    }

    [Fact]
    public void Al_cambiar_de_idioma_se_conserva_lo_elegido()
    {
        using var banco = new BancoDePruebas();
        var p = new ModeloPrincipal(banco.Servicios, () => null);
        banco.Servicios.Cambiar(a => a with { Nombre = "{fecha} {título}", Tema = "Océano", Idioma = "en" });
        Assert.Equal("en", new ArchivoAjustes(new Ubicaciones(banco.Bin, banco.Datos)).Leer().Idioma);
        Idiomas.PonerEnEsteHilo("en");
        p.CambiarIdioma();
        Assert.Equal(("{date} {title}", "Ocean", "Language", "English"), (p.Ajustes.PlantillaNombre, p.Ajustes.Tema.ToString(), p.Ajustes.TituloIdioma, p.Ajustes.Idioma.ToString()));
        p.Ajustes.PlantillaNombre = "{author} {title}";
        // En los ajustes se guarda siempre igual, esté como esté la pantalla.
        Assert.Equal(("{autor} {título}", "Océano"), (banco.Servicios.Ajustes.Nombre, banco.Servicios.Ajustes.Tema));
        Idiomas.PonerEnEsteHilo(null);
    }

    [Fact]
    public void Conserva_los_datos_de_la_version_1_1()
    {
        using var banco = new BancoDePruebas();
        string programa = Path.GetDirectoryName(banco.Bin)!, viejos = Path.Combine(programa, "datos");
        using (var h = new Historial(new Ubicaciones(banco.Bin, viejos))) h.Anadir(new() { Titulo = "Antigua", Red = "YouTube", Fecha = DateTime.Now, Enlace = "https://falso.test/ok", Archivos = [] });
        new ArchivoAjustes(new Ubicaciones(banco.Bin, viejos)).Guardar(new Ajustes { ALaVez = 3 });
        foreach (var (ahora, antes) in new[] { ("history.db", "historial.db"), ("settings.json", "ajustes.json") }) File.Move(Path.Combine(viejos, ahora), Path.Combine(viejos, antes));
        Directory.Move(Path.Combine(viejos, "thumbnails"), Path.Combine(viejos, "miniaturas"));
        File.WriteAllText(Path.Combine(viejos, "miniaturas", "1.jpg"), "x");
        Directory.CreateDirectory(Path.Combine(banco.Bin, "anterior"));

        var sitio = new Ubicaciones(banco.Bin, banco.Datos);
        sitio.PasarNombresAntiguos();
        sitio.PasarNombresAntiguos(); // La segunda vez no hace nada.
        Assert.Equal(3, new ArchivoAjustes(sitio).Leer().ALaVez);
        using var nuevo = new Historial(sitio);
        Assert.Equal("Antigua", Assert.Single(nuevo.Buscar()).Titulo);
        Assert.True(File.Exists(nuevo.Miniatura(1)));
        Assert.True(Directory.Exists(Path.Combine(banco.Bin, "previous")));
        Assert.False(Directory.Exists(viejos));
    }

    [GeneratedRegex(@"(?m)^\s*///.*$")] private static partial Regex Comentario();
    [GeneratedRegex(@"\{b:(?:T|Con) '([^']*)'\}")] private static partial Regex EnXaml();
    [GeneratedRegex(@"\b(?:Tr|Frase)\(""((?:[^""\\]|\\.)*)""")] private static partial Regex EnCodigo();
    [GeneratedRegex(@"\bCuantos\((?:[^,()""]|\((?:[^()]|\([^()]*\))*\))+,\s*""((?:[^""\\]|\\.)*)"",\s*""((?:[^""\\]|\\.)*)""")] private static partial Regex ConPlural();
    [GeneratedRegex(@"\{\d[^}]*\}")] private static partial Regex Hueco();
}
