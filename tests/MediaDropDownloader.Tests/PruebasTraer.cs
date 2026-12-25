using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

public sealed class PruebasTraer : IDisposable
{
    readonly string carpeta = Directory.CreateTempSubdirectory("traer ñ ").FullName;
    public void Dispose() => Directory.Delete(carpeta, true);
    Ubicaciones Sitio(string nombre) { string r = Path.Combine(carpeta, nombre); Directory.CreateDirectory(Path.Combine(r, "data")); Directory.CreateDirectory(Path.Combine(r, "bin")); return new(Path.Combine(r, "bin"), Path.Combine(r, "data")); }

    static Dictionary<string, (string, DateTime)> Foto(string raiz) => Directory.EnumerateFiles(raiz, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))), File.GetLastWriteTimeUtc(f)));

    static Entrada Una(string clave, string archivo, DateTime cuando) => new() { Fecha = cuando, Red = "YouTube", Titulo = "Título " + clave, Autor = "Autora", Enlace = "https://falso.test/" + clave, Clave = clave, Formato = "MP4", Detalle = "Vídeo 1080p, 14:32", Archivos = [archivo], Bytes = 5 };

    /// <summary>Una carpeta como la que deja la 1.2: sin las columnas ni las tablas de la 1.3.</summary>
    string Antigua(string nombre, bool conNombresDeLa11)
    {
        string raiz = Path.Combine(carpeta, nombre), datos = Path.Combine(raiz, conNombresDeLa11 ? "datos" : "data"), mini = Path.Combine(datos, conNombresDeLa11 ? "miniaturas" : "thumbnails"), bajado = Path.Combine(raiz, "downloads", "YouTube", "uno.mp4");
        Directory.CreateDirectory(mini); Directory.CreateDirectory(Path.GetDirectoryName(bajado)!);
        File.WriteAllText(bajado, "vídeo");
        using (var db = new Sqlite(Path.Combine(datos, conNombresDeLa11 ? "historial.db" : "history.db")))
        {
            db.Hacer("CREATE TABLE descargas(id INTEGER PRIMARY KEY AUTOINCREMENT, fecha INTEGER NOT NULL, red TEXT NOT NULL, titulo TEXT NOT NULL, autor TEXT NOT NULL, enlace TEXT NOT NULL, clave TEXT NOT NULL, formato TEXT NOT NULL, detalle TEXT NOT NULL, bytes INTEGER NOT NULL, archivos TEXT NOT NULL, busca TEXT NOT NULL)");
            db.Hacer("CREATE TABLE colecciones(id INTEGER PRIMARY KEY AUTOINCREMENT, nombre TEXT NOT NULL, busca TEXT NOT NULL UNIQUE)");
            db.Hacer("CREATE TABLE en_coleccion(coleccion INTEGER NOT NULL, descarga INTEGER NOT NULL, PRIMARY KEY(coleccion, descarga)) WITHOUT ROWID");
            // La ruta completa ya no vale: la carpeta se movió. La relativa, sí.
            foreach (var (id, clave, ruta) in new[] { (7, "a", @"{""Completa"":""Z:\\no\\uno.mp4"",""Relativa"":""downloads\\YouTube\\uno.mp4""}"), (9, "b", @"{""Completa"":""C:\\otra\\dos.mp4"",""Relativa"":null}") })
                db.Hacer("INSERT INTO descargas VALUES(?,?,?,?,?,?,?,?,?,?,?,?)", id, new DateTime(2026, 5, id, 10, 0, 0, DateTimeKind.Utc).Ticks, "YouTube", "Vídeo " + clave, "Autora", "https://falso.test/" + clave, clave, "MP4", "Vídeo 1080p, 14:32", 5, "[" + ruta + "]", "video " + clave);
            db.Hacer("INSERT INTO colecciones VALUES(3, 'Mías', 'mias')");
            db.Hacer("INSERT INTO en_coleccion VALUES(3, 7)");
        }
        File.WriteAllText(Path.Combine(mini, "7.jpg"), "imagen");
        File.WriteAllText(Path.Combine(datos, conNombresDeLa11 ? "ajustes.json" : "settings.json"), """{"Tema":"Violeta","ALaVez":3,"Aspecto":"Claro","Carpeta":{"Completa":"Z:\\no","Relativa":"downloads\\mías"},"MotoresComprobados":"2020-01-01T00:00:00Z"}""");
        Directory.CreateDirectory(Path.Combine(raiz, "downloads", "mías"));
        return raiz;
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Suma_lo_de_la_antigua_sin_tocarla_y_se_puede_repetir(bool de11)
    {
        string antigua = Antigua("vieja", de11);
        var antes = Foto(antigua);
        var sitio = Sitio("nueva");
        using var h = new Historial(sitio);
        h.Anadir(Una("propia", @"C:\x\mía.mp4", DateTime.Now));
        long mia = h.CrearColeccion("mías")!.Value; // La misma, escrita de otra forma.

        Ajustes? a = null;
        Assert.Equal(new(2, 0, true, 1), TraerDatos.Traer(antigua, sitio, h, x => a = x));
        Assert.Equal(("Violeta", 3, Aspecto.Claro), (a!.Tema, a.ALaVez, a.Aspecto));
        Assert.Equal(Path.Combine(antigua, "downloads", "mías"), a.Carpeta!.Resolver(sitio.Programa));
        Assert.Equal(["propia", "b", "a"], h.Buscar().Select(e => e.Clave));
        var suya = Assert.Single(h.DeColeccion(mia));
        // El archivo sigue donde estaba, y se encuentra.
        Assert.Equal((Path.Combine(antigua, "downloads", "YouTube", "uno.mp4"), 14 * 60 + 32, Clase.Video), (suya.Archivos.Single(), suya.Segundos, suya.Clase));
        Assert.Equal("imagen", File.ReadAllText(h.Miniatura(suya.Id)));
        Assert.Single(h.Buscar("falso.test/a"));

        Assert.Equal(new(0, 0, true, 1), TraerDatos.Traer(antigua, sitio, h, _ => { }));
        Assert.Equal((3, 1), (h.Contar(), h.Colecciones().Count));
        Assert.Equal(antes, Foto(antigua));
        Assert.DoesNotContain(Directory.EnumerateDirectories(sitio.Temporal), _ => true);
    }

    [Fact]
    public void Trae_las_colecciones_de_la_13_con_su_orden_y_lo_que_falta()
    {
        var (uno, dos) = (Sitio("uno"), Sitio("dos"));
        using var de = new Historial(uno);
        var lista = new OrigenColeccion(TipoColeccion.Lista, "Noches", new("https://falso.test/noches"), "YouTube") { Total = 4 };
        var c = de.Abrir(lista);
        de.PonerCarpeta(c.Id, Path.Combine(uno.Programa, "downloads", "Noches"));
        for (int i = 1; i <= 2; i++) de.Meter(c.Id, de.Anadir(Una("n" + i, $@"C:\x\{i}.mp4", new DateTime(2026, 6, i)) with { Origen = c.Id }).Id, i, "s" + i);
        de.AnotarFalta(c.Id, new("n3", 3, "Tres", "", "https://falso.test/n3", "Eliminado") { Opciones = new() { Alto = 720 } });
        de.AnotarFalta(c.Id, new("n4", 4, "Cuatro", "", "https://falso.test/n4", "Privado"));
        File.WriteAllText(de.Caratula(c.Id), "carátula");

        using var a = new Historial(dos);
        a.CrearColeccion("Otra"); // Para que los números no coincidan.
        var ya = a.Abrir(lista with { Nombre = "Con mi nombre" });
        a.Meter(ya.Id, a.Anadir(Una("n4", @"C:\y\4.mp4", new DateTime(2026, 7, 1))).Id, 4); // Aquí esta no falta.

        // La otra está abierta mientras tanto.
        Assert.Equal(new(2, 0, false, 0), TraerDatos.Traer(uno.Programa, dos, a, _ => Assert.Fail("No hay ajustes")));
        Assert.Equal([("n1", 1), ("n2", 2), ("n4", 4)], a.DeColeccion(ya.Id).Select(e => (e.Clave, e.Posicion)));
        Assert.Equal("Con mi nombre", a.Coleccion(ya.Id)!.Nombre);
        Assert.Equal(("n3", 720), (Assert.Single(a.Faltas(ya.Id)).Clave, a.Faltas(ya.Id)[0].Opciones!.Alto));
        Assert.Equal("carátula", File.ReadAllText(a.Caratula(ya.Id)));
        Assert.All(a.DeColeccion(ya.Id).Take(2), e => Assert.Equal(ya.Id, e.Origen));

        using var limpio = new Historial(Sitio("tres"));
        Assert.Equal(new(2, 1, false, 0), TraerDatos.Traer(uno.Programa, Sitio("tres"), limpio, _ => { }));
        Assert.Equal(Path.Combine(uno.Programa, "downloads", "Noches"), limpio.Colecciones().Single().Carpeta);
    }

    [Fact]
    public void Encuentra_los_datos_y_explica_por_que_no_puede()
    {
        string antigua = Antigua("vieja", false), dentro = Antigua(@"fuera\vieja", false);
        var sitio = Sitio("nueva");
        using var h = new Historial(sitio);
        string datos = Path.Combine(antigua, "data");
        Assert.Equal(datos, TraerDatos.Buscar(antigua));
        Assert.Equal(datos, TraerDatos.Buscar(datos));
        Assert.Equal(Path.Combine(dentro, "data"), TraerDatos.Buscar(Path.Combine(carpeta, "fuera")));
        Assert.Null(TraerDatos.Buscar(Directory.CreateDirectory(Path.Combine(carpeta, "nada")).FullName));
        Assert.Null(TraerDatos.Buscar(Path.Combine(carpeta, "no existe")));

        string Dice(string c) => Assert.Throws<ErrorActualizacion>(() => TraerDatos.Traer(c, sitio, h, _ => Assert.Fail("No"))).Message;
        Assert.StartsWith("En esa carpeta no hay datos", Dice(Path.Combine(carpeta, "nada")));
        Assert.StartsWith("Esa es la carpeta que estás usando", Dice(sitio.Programa));
        string rota = Path.Combine(carpeta, "rota", "data");
        Directory.CreateDirectory(rota);
        File.WriteAllText(Path.Combine(rota, "history.db"), new string('x', 5000));
        Assert.StartsWith("El historial de esa carpeta está estropeado", Dice(rota));
        Assert.True(File.Exists(Path.Combine(rota, "history.db")));
        Assert.Single(Directory.EnumerateFiles(rota)); // Ni apartado ni nada nuevo al lado.
        Assert.Equal(0, h.Contar());
    }

    [Fact]
    public void La_copia_del_historial_es_entera_aunque_se_este_usando()
    {
        using var h = new Historial(Sitio("nueva"));
        for (int i = 0; i < 50; i++) h.Anadir(Una("c" + i, @"C:\x.mp4", DateTime.Now));
        string f = Path.Combine(carpeta, "copia ñ.db");
        File.WriteAllText(f, "la de otra vez");
        h.Copiar(f);
        using var db = Sqlite.SoloLeer(f);
        Assert.Equal(50, db.Pedir("SELECT COUNT(*) FROM descargas", l => l.Numero(0)).Single());
    }
}
