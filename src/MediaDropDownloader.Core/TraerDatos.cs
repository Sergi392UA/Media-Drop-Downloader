using System.Text.Json;

namespace MediaDropDownloader.Core;

/// <param name="EnLaAntigua">Archivos descargados que siguen dentro de la carpeta antigua: si se borra, se pierden.</param>
public sealed record DatosTraidos(int Descargas, int Colecciones, bool Ajustes, int EnLaAntigua);

/// <summary>
/// Suma los datos de otra carpeta de la aplicación, de la 1.1 en adelante. La antigua solo se lee: se trabaja con una copia de su
/// historial, porque al abrirlo se le añade lo que le falta de esta versión.
/// </summary>
public static class TraerDatos
{
    /// <summary>La carpeta de datos que hay en la elegida: el programa, sus datos o la que lo contiene. Null si no hay.</summary>
    public static string? Buscar(string elegida)
    {
        IEnumerable<string> Sitios(string c) => [Path.Combine(c, "data"), Path.Combine(c, "datos"), c];
        try { return Sitios(elegida).Concat(Directory.EnumerateDirectories(elegida).Take(200).SelectMany(d => Sitios(d).Take(2))).FirstOrDefault(EsDeDatos); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    static readonly (string Ahora, string Antes)[] Nombres = [("history.db", "historial.db"), ("settings.json", "ajustes.json")];
    static string? Archivo(string datos, int cual) => new[] { Nombres[cual].Ahora, Nombres[cual].Antes }.Select(n => Path.Combine(datos, n)).FirstOrDefault(File.Exists);
    static bool EsDeDatos(string c) => Archivo(c, 0) != null || Archivo(c, 1) is { } a && File.Exists(a) && Path.GetFileName(c) is "data" or "datos";

    /// <param name="ponerAjustes">Recibe los de la antigua. Las carpetas que dicen ya apuntan a donde están.</param>
    public static DatosTraidos Traer(string elegida, Ubicaciones sitio, Historial historial, Action<Ajustes> ponerAjustes)
    {
        string datos = Buscar(elegida) ?? throw new ErrorActualizacion(Tr("En esa carpeta no hay datos de la aplicación. Elige la carpeta donde está MediaDropDownloader.exe o Bajatodo.exe."));
        if (Path.GetFullPath(datos).TrimEnd('\\').Equals(Path.GetFullPath(sitio.Datos).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new ErrorActualizacion(Tr("Esa es la carpeta que estás usando. Elige la de la otra versión."));
        string programa = Path.GetDirectoryName(Path.GetFullPath(datos))!;
        using var tmp = new CarpetaTemporal(sitio.Temporal);
        var copia = new Ubicaciones(sitio.Motores, Directory.CreateDirectory(Path.Combine(tmp.Ruta, "data")).FullName);
        try
        {
            if (Archivo(datos, 0) is { } h)
                // Con su diario: si la antigua está abierta o se cerró mal, ahí está lo último.
                foreach (var cola in new[] { "", "-journal", "-wal" }) if (File.Exists(h + cola)) Copiar(h + cola, Path.Combine(copia.Datos, "history.db" + cola));
            if (Archivo(datos, 1) is { } a) Copiar(a, Path.Combine(copia.Datos, "settings.json"));

            var r = (Descargas: 0, Colecciones: 0, EnLaAntigua: 0);
            if (File.Exists(Path.Combine(copia.Datos, "history.db")))
            {
                using var vieja = new Historial(copia);
                if (vieja.Recuperado) throw new ErrorActualizacion(Tr("El historial de esa carpeta está estropeado y no se puede leer."));
                r = historial.Sumar(vieja, programa, new[] { "thumbnails", "miniaturas" }.Select(m => Path.Combine(datos, m)).FirstOrDefault(Directory.Exists));
            }
            bool hay = File.Exists(Path.Combine(copia.Datos, "settings.json"));
            if (hay)
            {
                var suyos = new ArchivoAjustes(copia).Leer();
                hay = File.Exists(Path.Combine(copia.Datos, "settings.json")); // Estropeados, se apartan.
                RutaGuardada? Mudar(RutaGuardada? x) => x is null ? null : RutaGuardada.De(x.Resolver(programa), sitio.Programa);
                if (hay) ponerAjustes(suyos with { Carpeta = Mudar(suyos.Carpeta), ArchivoCookies = Mudar(suyos.ArchivoCookies) });
            }
            return new(r.Descargas, r.Colecciones, hay, r.EnLaAntigua);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        { throw new ErrorActualizacion(Tr("No se han podido leer los datos de esa carpeta. Cierra la otra versión y vuelve a intentarlo.")); }
    }

    static void Copiar(string de, string a)
    {
        using var x = new FileStream(de, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var y = File.Create(a);
        x.CopyTo(y);
    }
}

public sealed partial class Historial
{
    /// <summary>Una copia entera y coherente, aunque se esté usando.</summary>
    public void Copiar(string archivo) { File.Delete(archivo); db.Hacer("VACUUM INTO ?", archivo); }

    /// <summary>Añade lo que haya en la otra y falte aquí. Se puede repetir: lo que ya está no se duplica.</summary>
    /// <param name="programa">La carpeta de la que cuelgan sus rutas.</param>
    internal (int Descargas, int Colecciones, int EnLaAntigua) Sumar(Historial otra, string programa, string? miniaturas)
    {
        var (descargas, colecciones) = (new Dictionary<long, long>(), new Dictionary<long, long>());
        int nuevas = 0, nuevasColecciones = 0, dentro = 0;
        string Mudar(string r) => RutaGuardada.De(r, this.programa) is var g ? JsonSerializer.Serialize(g) : "";
        db.EnBloque(() =>
        {
            foreach (var c in otra.db.Pedir("SELECT id, nombre, tipo, enlace, clave, red, autor, total, fecha, conlista, carpeta FROM colecciones ORDER BY id",
                l => (Id: l.Numero(0), Nombre: l.Texto(1)!, Tipo: l.Numero(2), Enlace: l.Texto(3)!, Clave: l.Texto(4), Red: l.Texto(5)!, Autor: l.Texto(6)!, Total: l.Numero(7), Fecha: l.Numero(8), ConLista: l.Numero(9), Carpeta: l.Texto(10))))
            {
                long? hay = c.Clave is null ? DeNombre(c.Nombre) : db.Pedir("SELECT id FROM colecciones WHERE clave = ?", l => (long?)l.Numero(0), c.Clave).FirstOrDefault();
                if (hay is null) nuevasColecciones++;
                colecciones[c.Id] = hay ?? db.Insertar("INSERT INTO colecciones(nombre, busca, tipo, enlace, clave, red, autor, total, fecha, conlista, carpeta) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                    c.Nombre, Libre(c.Nombre, 0), c.Tipo, c.Enlace, c.Clave, c.Red, c.Autor, c.Total, c.Fecha, c.ConLista, c.Carpeta is null ? null : Mudar(JsonSerializer.Deserialize<RutaGuardada>(c.Carpeta)!.Resolver(programa)));
            }
            string raiz = programa.TrimEnd('\\') + "\\";
            foreach (var (e, rutas) in otra.db.Pedir($"SELECT {Columnas} FROM descargas ORDER BY id", l => (otra.Leer(l), l.Texto(10)!)))
            {
                var archivos = JsonSerializer.Deserialize<RutaGuardada[]>(rutas)!.Select(r => r.Resolver(programa)).ToArray();
                dentro += archivos.Count(a => a.StartsWith(raiz, StringComparison.OrdinalIgnoreCase) && File.Exists(a));
                if (db.Pedir("SELECT id FROM descargas WHERE clave = ? AND fecha = ?", l => (long?)l.Numero(0), e.Clave, e.Fecha.ToUniversalTime().Ticks).FirstOrDefault() is { } esta) { descargas[e.Id] = esta; continue; }
                descargas[e.Id] = Anadir(e with { Archivos = archivos, Origen = colecciones.GetValueOrDefault(e.Origen) }).Id;
                nuevas++;
            }
            foreach (var (c, d, sitio, clave) in otra.db.Pedir("SELECT coleccion, descarga, posicion, clave FROM en_coleccion", l => (l.Numero(0), l.Numero(1), (int)l.Numero(2), l.Texto(3)!)))
                if (colecciones.TryGetValue(c, out long cc) && descargas.TryGetValue(d, out long dd) && db.Pedir("SELECT 1 FROM en_coleccion WHERE coleccion = ? AND descarga = ?", _ => 1, cc, dd).Count == 0) Meter(cc, dd, sitio, clave);
            foreach (var (c, f) in otra.db.Pedir("SELECT coleccion, clave, posicion, titulo, autor, enlace, motivo, opciones FROM faltan", l => (l.Numero(0), new object?[] { l.Texto(1), l.Numero(2), l.Texto(3), l.Texto(4), l.Texto(5), l.Texto(6), l.Texto(7) })))
                if (colecciones.TryGetValue(c, out long cc) && db.Pedir("SELECT 1 FROM en_coleccion e JOIN descargas d ON d.id = e.descarga WHERE e.coleccion = ? AND (e.clave = ? OR d.clave = ?)", _ => 1, cc, f[0], f[0]).Count == 0)
                    db.Hacer("INSERT OR IGNORE INTO faltan(coleccion, clave, posicion, titulo, autor, enlace, motivo, opciones) VALUES(?,?,?,?,?,?,?,?)", [cc, .. f]);
        });
        if (miniaturas != null)
            foreach (var (de, a) in descargas.Select(x => (x.Key + ".jpg", Miniatura(x.Value))).Concat(colecciones.Select(x => ("c" + x.Key + ".jpg", Caratula(x.Value)))))
                try { if (Path.Combine(miniaturas, de) is var f && File.Exists(f) && !File.Exists(a)) File.Copy(f, a); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Sin su imagen se ve igual.
        return (nuevas, nuevasColecciones, dentro);
    }
}
