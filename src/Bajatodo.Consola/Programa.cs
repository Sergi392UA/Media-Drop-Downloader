using System.Globalization;
using System.Text;
using Bajatodo.Nucleo;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");

if (args.Length < 2 || args[0] is not ("analizar" or "descargar" or "probar"))
{
    Console.WriteLine("""
        Bajatodo, consola de pruebas. No usa ninguna sesión.

          analizar <enlace>             enseña qué ve cada motor en el enlace
          descargar <enlace> [carpeta]  descarga con el primer motor que funcione
          probar <archivo> [carpeta]    prueba con todos los motores una lista de enlaces, uno por línea,
                                        y escribe una tabla de resultados
        """);
    return 2;
}

using var ctrlC = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; ctrlC.Cancel(); };

Ubicaciones sitio;
try { sitio = Ubicaciones.Buscar(); }
catch (FileNotFoundException e) { Console.WriteLine(e.Message); return 1; }
CarpetaTemporal.LimpiarRestos(sitio.Temporal);
var motores = new Motores(sitio);
string destino = Path.GetFullPath(args.Length > 2 ? args[2] : "descargas");

try
{
    if (args[0] == "probar") return await Probar(args[1]);
    if (Redes.LeerEnlace(args[1]) is not { } enlace) { Console.WriteLine("Eso no parece un enlace."); return 2; }
    return args[0] == "analizar" ? await Analizar(enlace) : await Descargar(enlace);
}
catch (OperationCanceledException) { Console.WriteLine("\nCancelado."); return 130; }

async Task<int> Analizar(Uri enlace)
{
    var red = Redes.Identificar(enlace);
    bool alguno = false;
    foreach (var m in red.Motores)
    {
        var a = await motores.Analizar(m, enlace, ctrlC.Token);
        alguno |= a.Fallo == Fallo.Ninguno;
        Ensenar(red, a);
    }
    return alguno ? 0 : 1;
}

async Task<int> Descargar(Uri enlace)
{
    var red = Redes.Identificar(enlace);
    string carpeta = Path.Combine(destino, Nombres.Seguro(red.Nombre));
    foreach (var m in red.Motores)
    {
        var a = await motores.Analizar(m, enlace, ctrlC.Token);
        Ensenar(red, a);
        if (a.Fallo != Fallo.Ninguno) continue;
        var d = await motores.Descargar(a, enlace, carpeta, p => Console.Write($"\r  {p}        "), ctrlC.Token);
        Console.WriteLine();
        if (d.Fallo != Fallo.Ninguno) { Console.WriteLine($"  {Fallos.Explicar(d.Fallo, red.Nombre)}\n  {d.Detalle}"); continue; }
        foreach (var f in d.Archivos)
        {
            var (bien, contenido) = await motores.Comprobar(f);
            Console.WriteLine($"  {(bien ? "correcto" : "DAÑADO")}  {f}  ({contenido}, {Tamano(new FileInfo(f).Length)})");
        }
        return 0;
    }
    return 1;
}

async Task<int> Probar(string lista)
{
    var filas = new StringBuilder("| Red | Enlace | Motor | Resultado | Detalle |\n|---|---|---|---|---|\n");
    foreach (var linea in File.ReadAllLines(lista).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
    {
        if (Redes.LeerEnlace(linea) is not { } enlace) { Console.WriteLine($"No es un enlace: {linea}"); continue; }
        var red = Redes.Identificar(enlace);
        Console.WriteLine($"\n{red.Nombre}: {enlace}");
        foreach (var m in red.Motores)
        {
            var a = await motores.Analizar(m, enlace, ctrlC.Token);
            Ensenar(red, a);
            string resultado = a.Fallo.ToString(), detalle = Fallos.Explicar(a.Fallo, red.Nombre);
            if (a.Fallo == Fallo.Ninguno)
            {
                var d = await motores.Descargar(a, enlace, Path.Combine(destino, Nombres.Seguro(red.Nombre)), cancelar: ctrlC.Token);
                resultado = d.Fallo == Fallo.Ninguno ? "Descargado" : "Falla al descargar: " + d.Fallo;
                detalle = Fallos.Explicar(d.Fallo, red.Nombre);
                if (d.Fallo != Fallo.Ninguno) Console.WriteLine("  " + d.Detalle);
                var piezas = new List<string>();
                foreach (var f in d.Archivos)
                {
                    var (bien, contenido) = await motores.Comprobar(f);
                    if (!bien) resultado = "Descargado, pero DAÑADO";
                    piezas.Add($"{Path.GetExtension(f)[1..]}: {contenido}");
                }
                if (piezas.Count > 0) detalle = string.Join("; ", piezas.GroupBy(p => p).Select(g => (g.Count() > 1 ? g.Count() + " × " : "") + g.Key));
            }
            Console.WriteLine($"  => {resultado}. {detalle}");
            filas.Append($"| {red.Nombre} | {enlace} | {m} | {resultado} | {detalle.Replace("|", "/")} |\n");
        }
        await Task.Delay(TimeSpan.FromSeconds(3), ctrlC.Token); // Sin prisas, para no provocar bloqueos.
    }
    Directory.CreateDirectory(destino);
    string informe = Path.Combine(destino, "resultados.md");
    File.WriteAllText(informe, filas.ToString());
    Console.WriteLine($"\nTabla guardada en {informe}");
    return 0;
}

static void Ensenar(Red red, Analisis a)
{
    Console.WriteLine($"  [{a.Motor}] {Fallos.Explicar(a.Fallo, red.Nombre)}");
    if (a.Fallo != Fallo.Ninguno) { Console.WriteLine("    " + a.Detalle.Replace("\n", "\n    ")); return; }
    Console.WriteLine($"    {a.Autor ?? "(sin autor)"} - {a.Titulo ?? "(sin título)"}");
    if (a.Directo) Console.WriteLine("    En directo");
    if (a.Segundos is { } s) Console.WriteLine($"    Duración {TimeSpan.FromSeconds(Math.Round(s))}");
    if (a.Elementos > 1) Console.WriteLine($"    {a.Elementos} elementos");
    if (a.Calidades.Count > 0)
        Console.WriteLine("    " + string.Join(", ", a.Calidades.Select(c => $"{c.Alto}p ({(c.Bytes is { } b ? Tamano(b) : "tamaño desconocido")})")));
}

static string Tamano(long b) => b < 1024 * 1024 ? $"{b / 1024.0:0} KB" : b < 1L << 30 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";
