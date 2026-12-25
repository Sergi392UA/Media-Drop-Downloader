using System.Windows;
using System.Windows.Media;
using MediaDropDownloader.Core;
using Microsoft.Win32;

namespace MediaDropDownloader;

/// <summary>Un tema de color. Los tonos son grados del círculo de color (0 rosa, 60 naranja, 140 verde, 230 azul, 300 violeta).</summary>
/// <param name="Tono">El de los paneles, los bordes y las letras.</param>
/// <param name="Cielo">Los tres del fondo, de arriba a la izquierda a abajo a la derecha.</param>
/// <param name="Accion">Los dos del botón principal.</param>
public sealed record Paleta(string Nombre, double Tono, double[] Cielo, double[] Accion, double Enlace)
{
    public string Texto => Tr(Nombre);
    public override string ToString() => Texto;
    /// <summary>La muestra que se ve en Ajustes.</summary>
    public Brush Muestra => Tema.Gradiente(Cielo is [] ? [Color.FromRgb(0x17, 0x2B, 0x32), Color.FromRgb(0x2F, 0x55, 0x62), Color.FromRgb(0xFF, 0xB2, 0x6B)]
        : [Tema.Oklch(.48, .15, Cielo[0]), Tema.Oklch(.58, .16, Cielo[1]), Tema.Oklch(.78, .15, Accion[0])]);
}

/// <summary>
/// Cambia los colores de toda la aplicación sin reiniciarla. Los del diseño están en Themes/Oscuro.xaml y Claro.xaml;
/// los demás temas se calculan a partir de ellos cambiando el tono y conservando la claridad, para que se lean igual.
/// </summary>
public static class Tema
{
    public static IReadOnlyList<Paleta> Todos { get; } =
    [
        new(Frase("Original"), 0, [], [], 0),
        new(Frase("Atardecer"), 350, [300, 5, 50], [60, 15], 40),
        new(Frase("Aurora"), 200, [165, 215, 295], [165, 200], 185),
        new(Frase("Océano"), 240, [275, 240, 200], [205, 235], 220),
        new(Frase("Galaxia"), 300, [270, 305, 345], [325, 295], 315),
        new(Frase("Bosque"), 150, [175, 145, 115], [125, 100], 150),
        new(Frase("Cereza"), 10, [345, 10, 30], [10, 350], 5)
    ];

    static (string, bool)? puesto;

    public static void Poner(Ajustes a)
    {
        bool claro = a.Aspecto == Aspecto.Claro || a.Aspecto == Aspecto.Windows && WindowsEnClaro();
        if (puesto == (a.Tema, claro)) return;
        puesto = (a.Tema, claro);
        Application.Current.Resources.MergedDictionaries[0] = Colores(a.Tema, claro);
    }

    public static Paleta De(string nombre) => Todos.FirstOrDefault(p => p.Nombre == nombre) ?? Todos[0];

    public static ResourceDictionary Colores(string nombre, bool claro)
    {
        var d = new ResourceDictionary { Source = new Uri($"/MediaDropDownloader;component/Themes/{(claro ? "Claro" : "Oscuro")}.xaml", UriKind.Relative) };
        var p = De(nombre);
        if (p.Cielo is []) return d;
        var nuevo = new ResourceDictionary();
        foreach (string k in d.Keys)
        {
            var c = ((SolidColorBrush)d[k]).Color;
            var (l, croma, _) = LeerOklch(c);
            nuevo[k] = k switch
            {
                "Ventana" => Gradiente([.. p.Cielo.Select((t, i) => claro ? Oklch(.93 - i * .012, .045, t) : Oklch(.25 + i * .02, .075, t))]),
                "Accion" => Gradiente([.. p.Accion.Select((t, i) => Oklch(.82 - i * .05, .145, t))]),
                "Barra" => Gradiente([.. p.Accion.Select((t, i) => claro ? Oklch(.62 - i * .05, .16, t) : Oklch(.82 - i * .05, .145, t))]),
                "AccionTexto" => Fijo(Oklch(.21, .05, p.Accion[0])),
                "Marca" => Fijo(claro ? Oklch(.5, .15, p.Accion[0]) : Oklch(.84, .13, p.Accion[0])),
                "Enlace" => Fijo(claro ? Oklch(.45, .13, p.Enlace) : Oklch(.84, .09, p.Enlace)),
                // Lo elegido en los filtros también lleva color; en el original es casi blanco o casi negro.
                "TipoOn" or "Seleccion" or "Resalte" => Fijo(Oklch(l, claro && k != "TipoOn" ? .06 : .1, p.Tono)),
                // El panel deja ver un poco el fondo. Los menús flotan sobre cualquier cosa y tienen que ser opacos.
                "Panel" => Fijo(Oklch(l, claro ? 0 : .04, p.Tono), .78),
                // Los avisos conservan su color, que ya significa algo.
                _ when k.StartsWith("Aviso") || k.StartsWith("Bien") || k.StartsWith("Duda") => Fijo(c),
                _ => Fijo(Oklch(l, Math.Min(croma * 1.7, .06), p.Tono))
            };
        }
        return nuevo;
    }

    static SolidColorBrush Fijo(Color c, double opaco = 1) { c.A = (byte)Math.Round(255 * opaco); var b = new SolidColorBrush(c); b.Freeze(); return b; }

    internal static Brush Gradiente(IReadOnlyList<Color> c)
    {
        var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
        for (int i = 0; i < c.Count; i++) b.GradientStops.Add(new(c[i], i / (double)(c.Count - 1)));
        b.Freeze();
        return b;
    }

    // ---------- OKLCH: claridad, viveza y tono, tal como los percibe el ojo ----------

    internal static Color Oklch(double l, double c, double tono)
    {
        // Si la pantalla no puede dar un color tan vivo, se baja la viveza sin tocar la claridad.
        for (; ; c -= .004)
        {
            double a = c * Math.Cos(tono * Math.PI / 180), b = c * Math.Sin(tono * Math.PI / 180);
            double x = Math.Pow(l + .3963377774 * a + .2158037573 * b, 3), y = Math.Pow(l - .1055613458 * a - .0638541728 * b, 3), z = Math.Pow(l - .0894841775 * a - 1.2914855480 * b, 3);
            double[] rgb = [4.0767416621 * x - 3.3077115913 * y + .2309699292 * z, -1.2684380046 * x + 2.6097574011 * y - .3413193965 * z, -.0041960863 * x - .7034186147 * y + 1.7076147010 * z];
            if (c > 0 && rgb.Any(v => v is < -.0005 or > 1.0005)) continue;
            byte B(double v) { v = Math.Clamp(v, 0, 1); return (byte)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055)); }
            return Color.FromRgb(B(rgb[0]), B(rgb[1]), B(rgb[2]));
        }
    }

    static (double L, double C, double Tono) LeerOklch(Color k)
    {
        static double F(byte v) { double x = v / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
        double r = F(k.R), g = F(k.G), b = F(k.B);
        double x = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b), y = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b), z = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        double l = .2104542553 * x + .7936177850 * y - .0040720468 * z, a2 = 1.9779984951 * x - 2.4285922050 * y + .4505937099 * z, b2 = .0259040371 * x + .7827717662 * y - .8086757660 * z;
        return (l, Math.Sqrt(a2 * a2 + b2 * b2), Math.Atan2(b2, a2) * 180 / Math.PI);
    }

    static bool WindowsEnClaro() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;
}
