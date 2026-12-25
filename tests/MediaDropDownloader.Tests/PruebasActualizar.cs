using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MediaDropDownloader.Core;

namespace MediaDropDownloader.Tests;

/// <summary>Actualizar la aplicación, sin red y con archivos de mentira: el «programa» es un texto que dice su versión.</summary>
public sealed class PruebasActualizar : IDisposable
{
    readonly string carpeta = Directory.CreateTempSubdirectory("actualizar ñ ").FullName;
    readonly ECDsa clave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    string Raiz => Path.Combine(carpeta, "Media Drop Downloader");
    string Datos => Path.Combine(Raiz, "data");
    string Publica => Convert.ToBase64String(clave.ExportSubjectPublicKeyInfo());

    public PruebasActualizar()
    {
        Escribir(Raiz, "1.3.0");
        foreach (var (f, t) in Ajenos) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Raiz, f))!); File.WriteAllText(Path.Combine(Raiz, f), t); }
        Directory.CreateDirectory(Datos);
        foreach (var f in new[] { "history.db", "settings.json" }) File.WriteAllText(Path.Combine(Datos, f), "antes");
    }
    public void Dispose() { clave.Dispose(); Directory.Delete(carpeta, true); }

    /// <summary>Lo que no es de la aplicación: ni se cambia ni se borra.</summary>
    static readonly (string, string)[] Ajenos = [("bin/yt-dlp.exe", "motor"), ("downloads/YouTube/vídeo.mp4", "mío"), ("notas.txt", "mías"), ("licenses/mía.txt", "mía"), ("data/tmp/x", "x")];
    static string Contenido(string archivo, string version) => $"{archivo} {version}";
    static void Escribir(string raiz, string version, IEnumerable<string>? cuales = null)
    {
        foreach (var f in cuales ?? Paquete.Propios) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(raiz, f))!); File.WriteAllText(Path.Combine(raiz, f), Contenido(f, version)); }
    }
    static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <summary>La versión nueva quita un .dll y trae otro.</summary>
    internal static readonly string[] DeLaNueva = [.. Paquete.Propios.Where(f => f != "PenImc_cor3.dll"), "Otra_cor3.dll"];
    static byte[] Comprimir(IEnumerable<(string Nombre, string Texto)> archivos)
    {
        using var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var (n, t) in archivos)
            {
                var e = z.CreateEntry(Paquete.Carpeta + n);
                e.LastWriteTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); // Con la hora de ahora, dos ZIP iguales no lo serían.
                using var w = new StreamWriter(e.Open());
                w.Write(t);
            }
        return m.ToArray();
    }
    internal static byte[] Zip(string version) => Comprimir(DeLaNueva.Select(f => (f, Contenido(f, version))));
    internal static Paquete Hacer(string version, byte[] zip) => new(Idiomas.Aplicacion, version, Paquete.NombreZip(version), zip.Length, Sha(zip),
        [.. DeLaNueva.Select(f => new ArchivoPaquete(f, Encoding.UTF8.GetByteCount(Contenido(f, version)), Sha(Encoding.UTF8.GetBytes(Contenido(f, version)))))]) { Novedades = new() { ["es"] = ["Una cosa"], ["en"] = ["One thing"] } };

    // ---------- La firma ----------

    [Fact]
    public void Solo_vale_lo_firmado_y_tal_como_se_firmo()
    {
        string f = Hacer("1.4.0", Zip("1.4.0")).Firmar(clave);
        Assert.Equal("1.4.0", Paquete.Leer(f, Publica)?.Version);
        Assert.Equal(["Una cosa"], Paquete.Leer(f, Publica)!.NovedadesEn("es"));
        Assert.Equal(["One thing"], Paquete.Leer(f, Publica)!.NovedadesEn("ru"));
        Assert.Null(Paquete.Leer(f.Replace("1.4.0", "1.5.0"), Publica));
        Assert.Null(Paquete.Leer(f + " ", Publica));
        Assert.Null(Paquete.Leer(f[(f.IndexOf('\n') + 1)..], Publica));
        Assert.Null(Paquete.Leer("\n" + f, Publica));
        Assert.Null(Paquete.Leer("", Publica));
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Null(Paquete.Leer(Hacer("1.4.0", Zip("1.4.0")).Firmar(otra), Publica));
        Assert.Null(Paquete.Leer(f, Paquete.Clave)); // La clave de verdad no acepta la de las pruebas.
    }

    [Theory]
    [InlineData("bin/yt-dlp.exe")] [InlineData("data/history.db")] [InlineData("downloads/x.txt")] [InlineData("../fuera.txt")] [InlineData("licenses/../../x.txt")] [InlineData("licenses\\x.txt")]
    [InlineData("C:/x.txt")] [InlineData("licenses/a.exe")] [InlineData("otro.exe")] [InlineData("LEEME.txt\n")] [InlineData("licenses/a..txt")] [InlineData("Otra_cor3.dll:x")]
    public void Ni_firmado_se_escribe_fuera_de_los_archivos_del_programa(string nombre)
    {
        var p = Hacer("1.4.0", Zip("1.4.0"));
        Assert.Throws<InvalidOperationException>(() => (p with { Archivos = [.. p.Archivos, new(nombre, 1, new('a', 64))] }).Firmar(clave));
        Assert.False(Paquete.Admitido(nombre));
    }

    // ---------- Buscar ----------

    sealed class Red(Dictionary<string, object> paginas) : HttpMessageHandler
    {
        public List<string> Pedidas { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            string u = r.RequestUri!.AbsoluteUri;
            Pedidas.Add(u);
            return Task.FromResult(paginas.GetValueOrDefault(u) switch
            {
                byte[] b => new HttpResponseMessage { Content = new ByteArrayContent(b) },
                Uri a => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = a } },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        }
    }
    const string Api = "https://api.github.com/repos/Sergi392UA/Media-Drop-Downloader/releases/latest", Almacen = "https://release-assets.githubusercontent.com/";
    static string De(string v) => $"{ActualizadorApp.Pagina}/download/v{v}/{Paquete.NombreZip(v)}";
    static byte[] Etiqueta(string v) => Encoding.UTF8.GetBytes($$"""{"tag_name":"v{{v}}","assets":[]}""");

    /// <summary>GitHub reenvía cada descarga a otro servidor suyo.</summary>
    Dictionary<string, object> Publicada(string v, byte[]? zip = null, string? firma = null) => new()
    {
        [Api] = Etiqueta(v), [De(v) + ".sig"] = new Uri(Almacen + "sig?x=1"), [Almacen + "sig?x=1"] = Encoding.UTF8.GetBytes(firma ?? Hacer(v, Zip(v)).Firmar(clave)),
        [De(v)] = new Uri(Almacen + "zip"), [Almacen + "zip"] = zip ?? Zip(v)
    };

    sealed class DePrueba(string raiz, Red red, string clave) : ActualizadorApp(raiz, red, "1.3.0", clave)
    {
        public bool Funciona = true, Otra;
        public string? Probado;
        protected override bool OtraVentana() => Otra;
        protected override Task<bool> Arranca(string programa, CancellationToken c) { Probado = File.ReadAllText(programa); return Task.FromResult(Funciona); }
    }
    DePrueba Con(Dictionary<string, object> paginas) => new(Raiz, new Red(paginas), Publica);

    [Fact]
    public async Task Encuentra_la_nueva_y_calla_si_no_la_hay()
    {
        var a = Con(Publicada("1.4.0"));
        string f = (await a.Buscar())!;
        Assert.Equal("1.4.0", a.Leer(f)!.Version);
        foreach (var v in new[] { "1.3.0", "1.2.9", "0.9.0", "1.4", "beta" }) // Igual, anteriores y con otra forma: ni se pide la firma.
        {
            var red = new Red(Publicada(v, firma: "da igual"));
            Assert.Null(await new DePrueba(Raiz, red, Publica).Buscar());
            Assert.Equal([Api], red.Pedidas);
        }
    }

    [Fact]
    public async Task No_acepta_firmas_ajenas_ni_versiones_cambiadas_ni_otros_servidores()
    {
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Dictionary<string, object> Cambiada(string donde, object que) { var p = Publicada("1.4.0"); p[donde] = que; return p; }
        string sig = De("1.4.0") + ".sig";
        foreach (var malo in new[]
        {
            Publicada("1.4.0", firma: Hacer("1.4.0", Zip("1.4.0")).Firmar(otra)),
            Publicada("1.4.0", firma: "nada"),
            Publicada("1.5.0", firma: Hacer("1.4.0", Zip("1.4.0")).Firmar(clave)), // Anuncia una y enseña la firma de otra.
            Cambiada(sig, new Uri("https://malo.test/sig")), Cambiada(sig, new Uri("http://github.com/sig")), Cambiada(sig, new Uri("https://github.com.malo.test/sig")), Cambiada(sig, new Uri("https://github.com:8443/sig")),
            Cambiada(sig, new Uri(sig)), // Da vueltas.
            Cambiada(sig, new byte[300 << 10]), Cambiada(sig, "no está"), Cambiada(Api, "no está"), Cambiada(Api, Encoding.UTF8.GetBytes("<html>"))
        })
            await Assert.ThrowsAsync<ErrorActualizacion>(() => Con(malo).Buscar());
        var red = new Red(Cambiada(sig, new Uri("https://malo.test/sig")));
        await Assert.ThrowsAsync<ErrorActualizacion>(() => new DePrueba(Raiz, red, Publica).Buscar());
        Assert.DoesNotContain(red.Pedidas, p => p.Contains("malo.test"));
    }

    // ---------- Preparar ----------

    Task Preparar(ActualizadorApp a, string firmado, Action<PasoActualizar, double>? paso = null, CancellationToken c = default) =>
        a.Preparar(firmado, Datos, f => File.WriteAllText(f, "copia"), ["--idioma", "ar"], paso ?? ((_, _) => { }), c);

    Dictionary<string, string> Foto(string raiz) => Directory.EnumerateFiles(raiz, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(raiz, f)).Where(f => !f.StartsWith("update")).ToDictionary(f => f, f => File.ReadAllText(Path.Combine(raiz, f)));

    [Fact]
    public async Task Prepara_todo_sin_tocar_lo_que_se_usa()
    {
        var antes = Foto(Raiz);
        var a = Con(Publicada("1.4.0"));
        var pasos = new List<PasoActualizar>();
        await Preparar(a, (await a.Buscar())!, (p, _) => pasos.Add(p));
        Assert.Equal(antes, Foto(Raiz));
        Assert.Equal([PasoActualizar.Descargar, PasoActualizar.Comprobar, PasoActualizar.Guardar], pasos.Distinct());
        Assert.Equal(Contenido(Paquete.Programa, "1.4.0"), a.Probado);
        var e = a.Cambio.Leer()!;
        Assert.Equal(("1.3.0", "1.4.0", PasoCambio.Lista, Paquete.Propios.Count), (e.De, e.A, e.Paso, e.Viejos.Count));
        Assert.Equal(["--idioma", "ar"], e.Argumentos);
        Assert.True(a.Cambio.SePuedeVolver(e));
        Assert.Equal("copia", File.ReadAllText(Path.Combine(a.Cambio.CopiaDatos, "history.db")));
        Assert.False(File.Exists(Path.Combine(a.Cambio.Carpeta, "download.zip")));
        // Se cierra aquí mismo, antes de cambiar nada: al volver a abrir no queda ni rastro.
        Assert.Equal(Arranque.Seguir, new Cambio(Raiz).AlArrancar(false));
        Assert.False(Directory.Exists(a.Cambio.Carpeta));
        Assert.Equal(antes, Foto(Raiz));
    }

    [Fact]
    public async Task Si_lo_descargado_no_es_lo_firmado_no_se_cambia_nada()
    {
        var antes = Foto(Raiz);
        var bueno = DeLaNueva.Select(f => (f, Contenido(f, "1.4.0"))).ToArray();
        byte[] deMas = Comprimir([.. bueno, ("bin/deno.exe", "malo")]), cambiado = Comprimir(bueno.Select(x => (x.f, x.f == Paquete.Programa ? x.Item2.Replace("1.4.0", "6.6.6") : x.Item2))),
            fuera = Comprimir([.. bueno.Skip(1), ("../fuera.exe", "malo")]), falta = Comprimir(bueno.Skip(1));
        string Firmado(byte[] zip) => Hacer("1.4.0", zip).Firmar(clave);
        foreach (var (zip, firma) in new[]
        {
            (Zip("1.4.0")[..^10], null), ([.. Zip("1.4.0"), 0], null), (cambiado, null), // No es el ZIP firmado.
            (deMas, Firmado(deMas)), (cambiado, Firmado(cambiado)), (fuera, Firmado(fuera)), (falta, Firmado(falta)), // Lo es, pero no trae lo que dice la lista.
            (new byte[50], (string?)Firmado(new byte[50]))
        })
        {
            var a = Con(Publicada("1.4.0", zip, firma));
            await Assert.ThrowsAsync<ErrorActualizacion>(async () => await Preparar(a, (await a.Buscar())!));
            Assert.Null(a.Cambio.Leer());
            Assert.Equal(antes, Foto(Raiz));
        }
        Assert.False(File.Exists(Path.Combine(carpeta, "fuera.exe")));

        var b = Con(Publicada("1.4.0"));
        string f = (await b.Buscar())!;
        b.Funciona = false;
        await Assert.ThrowsAsync<ErrorActualizacion>(() => Preparar(b, f));
        (b.Funciona, b.Otra) = (true, true);
        await Assert.ThrowsAsync<ErrorActualizacion>(() => Preparar(b, f));
        b.Otra = false;
        using var c = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Preparar(b, f, (p, _) => { if (p == PasoActualizar.Comprobar) c.Cancel(); }, c.Token));
        await Assert.ThrowsAsync<ErrorActualizacion>(() => Preparar(b, f.Replace("1.4.0", "1.4.1")));
        await Assert.ThrowsAsync<ErrorActualizacion>(() => Preparar(b, Hacer("1.3.0", Zip("1.3.0")).Firmar(clave)));
        Assert.Null(b.Cambio.Leer());
        Assert.Equal(antes, Foto(Raiz));
        await Preparar(b, f); // Después de todo eso, sigue pudiendo.
        Assert.Equal(PasoCambio.Lista, b.Cambio.Leer()!.Paso);
    }

    // ---------- Cambiar y volver ----------

    sealed class Corte : Exception;
    /// <summary>Un Cambio que se queda sin luz antes de la operación número n.</summary>
    Cambio QueSeCorta(int n) { int van = 0; return new(Raiz) { Espera = TimeSpan.Zero, Volcar = false, AntesDe = _ => { if (van++ >= n) throw new Corte(); } }; }


    /// <summary>Para que cortar en cada punto no tarde tanto, con unos pocos archivos.</summary>
    static readonly string[] DeMas = ["D3DCompiler_47_cor3.dll", "PresentationNative_cor3.dll", "vcruntime140_cor3.dll", "README.txt", "licenses/GPL-2.0.txt", "licenses/GPL-3.0.txt", "licenses/NET-ThirdParty.txt", "licenses/NET.txt"];
    bool pocos;

    void Tiene(string version, string porque)
    {
        string[] suyos = [.. (version == "1.4.0" ? DeLaNueva : Paquete.Propios).Where(f => !pocos || !DeMas.Contains(f))];
        var hay = Foto(Raiz);
        foreach (var f in suyos) Assert.True(hay.GetValueOrDefault(f.Replace('/', '\\')) == Contenido(f, version), $"{porque}: {f}");
        foreach (var (f, t) in Ajenos) Assert.True(hay[f.Replace('/', '\\')] == t, $"{porque}: {f}");
        Assert.True(hay.Count == suyos.Length + Ajenos.Length + 2, $"{porque}: sobra algo: {string.Join(", ", hay.Keys)}");
    }

    async Task<EstadoCambio> Lista()
    {
        var a = Con(Publicada("1.4.0"));
        await Preparar(a, (await a.Buscar())!);
        return a.Cambio.Leer()!;
    }

    [Fact]
    public async Task Cambia_los_archivos_y_vuelve_a_la_anterior()
    {
        var e = await Lista();
        var c = new Cambio(Raiz) { Volcar = false };
        e = c.Poner(e, Hacer("1.4.0", Zip("1.4.0")));
        Tiene("1.4.0", "nueva");
        Assert.Equal(Arranque.Seguir, c.AlArrancar(true));
        c.Confirmar();
        Assert.Equal(PasoCambio.Hecha, c.Leer()!.Paso);
        File.WriteAllText(Path.Combine(Datos, "history.db"), "con cosas nuevas");
        Assert.Equal(Arranque.Seguir, c.AlArrancar(false));
        Assert.False(Directory.Exists(c.Nueva));
        // A mano, días después: el historial de ahora no se toca.
        Assert.True(c.SePuedeVolver(c.Leer()!));
        c.Deshacer(c.Leer()! with { ConDatos = false }, PasoCambio.Vuelta);
        Tiene("1.3.0", "vuelta");
        Assert.Equal("con cosas nuevas", File.ReadAllText(Path.Combine(Datos, "history.db")));
        Assert.Equal(Arranque.Seguir, c.AlArrancar(false));
        Assert.False(Directory.Exists(c.Anterior));
    }

    [Fact]
    public async Task Una_copia_tocada_no_sirve_para_volver_ni_lo_extraido_para_poner()
    {
        var e = await Lista();
        var c = new Cambio(Raiz) { Espera = TimeSpan.Zero, Volcar = false };
        File.WriteAllText(Path.Combine(c.Nueva, "wpfgfx_cor3.dll"), "cambiado después de comprobarlo");
        Assert.Throws<InvalidDataException>(() => c.Poner(e, Hacer("1.4.0", Zip("1.4.0"))));
        c.Deshacer(c.Leer()!, PasoCambio.Fallida);
        Tiene("1.3.0", "lo extraído no valía");
        File.WriteAllText(Path.Combine(c.Anterior, Paquete.Programa), "otra cosa");
        Assert.False(c.SePuedeVolver(e));
    }

    /// <summary>Lo que hace el programa al abrirse después de un corte.</summary>
    void Abrir(Func<Cambio> con)
    {
        for (int veces = 0; veces < 3; veces++)
        {
            // Pase lo que pase, hay un programa entero que se puede abrir.
            Assert.Contains(File.ReadAllText(Path.Combine(Raiz, Paquete.Programa)), new[] { Contenido(Paquete.Programa, "1.3.0"), Contenido(Paquete.Programa, "1.4.0") });
            var c = con();
            switch (new Cambio(Raiz).AlArrancar(false)) { case Arranque.Seguir: return; case Arranque.Salir: Assert.Fail("No abre"); break; default: Relevo.Arreglar(c, c.Leer()!); break; }
        }
    }

    [Fact]
    public async Task Se_corte_donde_se_corte_siempre_abre_y_queda_una_version_entera()
    {
        var p = Hacer("1.4.0", Zip("1.4.0"));
        int cortes = 0;
        var lo = await Lista();
        pocos = true;
        p = p with { Archivos = [.. p.Archivos.Where(a => !DeMas.Contains(a.Nombre))] };
        foreach (var f in DeMas) foreach (var d in new[] { "", @"update\new", @"update\previous" }) File.Delete(Path.Combine(Raiz, d, f));
        new Cambio(Raiz).Escribir(lo with { Viejos = lo.Viejos.Where(v => !DeMas.Contains(v.Key)).ToDictionary() });
        string molde = carpeta + "\\molde";
        Copiar(Raiz, molde);
        void Copiar(string de, string a) { foreach (var f in Directory.EnumerateFiles(de, "*", SearchOption.AllDirectories)) { string b = Path.Combine(a, Path.GetRelativePath(de, f)); Directory.CreateDirectory(Path.GetDirectoryName(b)!); File.Copy(f, b, true); } }
        void Reponer() { Directory.Delete(Raiz, true); Copiar(molde, Raiz); }

        for (int n = 0, acaba = 0; acaba == 0; n++)
        {
            Reponer();
            var c = QueSeCorta(n);
            try { c.CopiarDatos(Datos); c.Poner(c.Leer()!, p); acaba = 1; } catch (Corte) { }
            var paso = new Cambio(Raiz).Leer()!.Paso;
            if (acaba == 1) { Assert.Equal(PasoCambio.Probando, paso); Tiene("1.4.0", "entera"); break; }
            cortes++;
            Abrir(() => new(Raiz) { Espera = TimeSpan.Zero, Volcar = false });
            Tiene("1.3.0", $"corte {n} al poner");
        }

        // La nueva no arranca: se deshace, también lo que hubiera hecho en los datos, y se corta en cada punto de la vuelta.
        for (int n = 0, acaba = 0; acaba == 0; n++)
        {
            Reponer();
            var c = new Cambio(Raiz) { Volcar = false };
            c.CopiarDatos(Datos);
            c.Poner(c.Leer()!, p);
            File.WriteAllText(Path.Combine(Datos, "history.db"), "estropeado por la nueva");
            File.WriteAllText(Path.Combine(Datos, "history.db-journal"), "a medias");
            try { var d = QueSeCorta(n); d.Deshacer(d.Leer()! with { ConDatos = true, Motivo = MotivoFallo.NoArranca }, PasoCambio.Fallida); acaba = 1; } catch (Corte) { cortes++; }
            if (new Cambio(Raiz).Leer()!.Paso == PasoCambio.Probando) new Cambio(Raiz).AlArrancar(false); // Se cortó antes de apuntarlo: la nueva se prueba una vez más.
            Abrir(() => new(Raiz) { Espera = TimeSpan.Zero, Volcar = false });
            Tiene("1.3.0", $"corte {n} al volver");
            Assert.Equal("antes", File.ReadAllText(Path.Combine(Datos, "history.db")));
            Assert.Equal((PasoCambio.Fallida, MotivoFallo.NoArranca), (new Cambio(Raiz).Leer()!.Paso, new Cambio(Raiz).Leer()!.Motivo));
        }
        Assert.True(cortes > 35, cortes.ToString());
    }

    [Fact]
    public async Task Si_Windows_no_deja_cambiar_uno_vuelven_todos()
    {
        var e = await Lista();
        var c = new Cambio(Raiz) { Espera = TimeSpan.Zero, Volcar = false };
        using (File.Open(Path.Combine(Raiz, "wpfgfx_cor3.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => c.Poner(e, Hacer("1.4.0", Zip("1.4.0"))));
            c.Deshacer(c.Leer()! with { Motivo = MotivoFallo.NoDeja }, PasoCambio.Fallida);
        }
        Tiene("1.3.0", "bloqueado");
    }

    [Fact]
    public async Task La_nueva_tiene_una_oportunidad_de_confirmar_que_funciona()
    {
        var e = await Lista();
        var c = new Cambio(Raiz) { Volcar = false };
        c.Poner(e, Hacer("1.4.0", Zip("1.4.0")));
        using (c.Coger()) Assert.Equal(Arranque.Salir, new Cambio(Raiz).AlArrancar(false)); // Quien la cambia sigue ahí.
        Assert.Equal(Arranque.Seguir, c.AlArrancar(false));
        Assert.Equal(Arranque.Reparar, c.AlArrancar(false));
        c.Confirmar();
        Assert.Equal(Arranque.Seguir, c.AlArrancar(false));
        Assert.Equal(PasoCambio.Hecha, c.Leer()!.Paso);
        // Mientras otra ventana prepara la siguiente, no se le quita nada.
        Directory.CreateDirectory(c.Nueva);
        using (c.Coger("prepare")) Assert.Equal(Arranque.Seguir, new Cambio(Raiz).AlArrancar(false));
        Assert.True(Directory.Exists(c.Nueva));
    }

    // ---------- La tarjeta de Ajustes ----------

    sealed class ConRelevo(string raiz, Red red, string clave) : ActualizadorApp(raiz, red, "1.3.0", clave)
    {
        public List<string> Pedido { get; } = [];
        public bool Deja = true;
        protected override bool OtraVentana() => false;
        protected override Task<bool> Arranca(string programa, CancellationToken c) => Task.FromResult(true);
        public override Task<bool> Relevar(string que) { Pedido.Add(que); return Task.FromResult(Deja); }
    }

    [Fact]
    public async Task Avisa_una_vez_al_dia_se_puede_saltar_y_apagar()
    {
        var red = new Red(Publicada("1.4.0"));
        using var banco = new BancoDePruebas { Version = new ConRelevo(Raiz, red, Publica) };
        var s = banco.Servicios;
        var v = new ModeloVersion(s, () => new Cola(s.Motores), () => false);
        Assert.Equal((EstadoVersion.AlDia, "Versión 1.3", ""), (v.Estado, v.Titulo, v.EstadoCorto));
        v.Avisa = false;
        await v.ComprobarSiToca();
        Assert.Empty(red.Pedidas); // Apagado no se conecta a nada.
        s.Cambiar(a => a with { AvisarVersion = true });
        await v.ComprobarSiToca();
        Assert.Equal((EstadoVersion.HayNueva, "Tienes la 1.3", "La versión 1.4 está lista", "Versión 1.4 disponible"), (v.Estado, v.Arriba, v.Titulo, v.EstadoCorto));
        Assert.Equal(["Una cosa"], v.Novedades);
        int van = red.Pedidas.Count;
        await v.ComprobarSiToca();
        Assert.Equal(van, red.Pedidas.Count);
        // Al volver a abrir se sigue sabiendo, sin preguntar otra vez.
        Assert.True(new ModeloVersion(banco.Reabrir(), () => new Cola(s.Motores), () => false).HayNueva);
        s = banco.Servicios;
        v = new(s, () => new Cola(s.Motores), () => false);
        v.Saltar.Execute(null);
        Assert.Equal((EstadoVersion.AlDia, ""), (v.Estado, v.EstadoCorto));
        await v.Comprobar(callada: true);
        Assert.True(v.AlDia);
        await v.Comprobar(); // Si lo pide el usuario, se la vuelve a enseñar.
        Assert.True(v.HayNueva);
        // Lo guardado se comprueba también al leerlo.
        s.Cambiar(a => a with { VersionNueva = a.VersionNueva!.Replace("Una cosa", "Otra") });
        Assert.False(new ModeloVersion(s, () => new Cola(s.Motores), () => false).HayNueva);
    }

    [Fact]
    public async Task Con_descargas_en_marcha_pregunta_las_pausa_y_si_falla_siguen()
    {
        var a = new ConRelevo(Raiz, new Red(Publicada("1.4.0")), Publica) { Deja = false };
        using var banco = new BancoDePruebas { Version = a };
        var p = new ModeloPrincipal(banco.Servicios, () => null);
        var v = p.Ajustes.Version;
        await v.Comprobar();
        p.Descargar.Texto = "https://falso.test/lento";
        await p.Descargar.Lanzar();
        p.Descargar.Descargar.Execute(null);
        for (int i = 0; i < 200 && !p.Descargar.Cola.HayEnMarcha; i++) await Task.Delay(20);
        Assert.True(p.Descargar.Cola.HayEnMarcha);
        await v.Lanzar(); // Dice que no.
        Assert.True(v.HayNueva && p.Descargar.Cola.HayEnMarcha && a.Pedido.Count == 0);

        bool cerrada = false, enPausa = false;
        v.Confirmar = (t, _, _) => t == "Hay descargas en marcha";
        v.Cerrar = () => cerrada = true;
        v.PropertyChanged += (_, _) => { if (v.Actualizando && !v.SePuedeCancelar) enPausa = !p.Descargar.Cola.HayEnMarcha; };
        await v.Lanzar();
        Assert.Equal((EstadoVersion.Fallo, false, true), (v.Estado, cerrada, enPausa));
        Assert.Contains("No has perdido nada.", v.Texto);
        for (int i = 0; i < 200 && !p.Descargar.Cola.HayEnMarcha; i++) await Task.Delay(20);
        Assert.True(p.Descargar.Cola.HayEnMarcha);
        v.CerrarFallo.Execute(null);
        Assert.True(v.HayNueva);
        a.Deja = true;
        await v.Lanzar();
        Assert.True(cerrada && a.Pedido is [Relevo.Aplicar, Relevo.Aplicar]);
        await p.Cerrar();
    }

    [Theory]
    [InlineData(PasoCambio.Hecha, MotivoFallo.Ninguno, EstadoVersion.Actualizada)] [InlineData(PasoCambio.Fallida, MotivoFallo.NoArranca, EstadoVersion.Fallo)] [InlineData(PasoCambio.Fallida, MotivoFallo.SeCorto, EstadoVersion.Fallo)]
    [InlineData(PasoCambio.Vuelta, MotivoFallo.Ninguno, EstadoVersion.AlDia)] [InlineData(PasoCambio.Probando, MotivoFallo.Ninguno, EstadoVersion.Actualizada)]
    public async Task Al_volver_a_abrir_cuenta_lo_que_ha_pasado(PasoCambio paso, MotivoFallo motivo, EstadoVersion espera)
    {
        var e = await Lista();
        var a = new ConRelevo(Raiz, new Red([]), Publica);
        a.Cambio.Escribir(e with { De = "1.2.0", A = "1.3.0", Paso = paso, Motivo = motivo });
        using var banco = new BancoDePruebas { Version = a };
        var v = new ModeloVersion(banco.Servicios, () => new Cola(banco.Motores), () => false) { Confirmar = (_, _, _) => true };
        v.YaFunciona();
        Assert.Equal(espera, v.Estado);
        Assert.Equal(paso switch { PasoCambio.Probando => "Ya tienes la 1.3", PasoCambio.Fallida => "No se ha podido actualizar", _ => "" }, v.EstadoCorto);
        if (paso is PasoCambio.Vuelta) Assert.Equal(("1.3.0", false), (banco.Servicios.Ajustes.VersionSaltada, Directory.Exists(a.Cambio.Carpeta)));
        if (espera == EstadoVersion.Actualizada)
        {
            Assert.Equal(("Ya tienes la 1.3", "Volver a la 1.2"), (v.Titulo, v.TextoVolver));
            v.Volver.Execute(null);
            Assert.Equal([Relevo.Volver], a.Pedido);
            v.BorrarCopia.Execute(null);
            Assert.True(v.AlDia && !Directory.Exists(a.Cambio.Carpeta));
        }
        if (espera == EstadoVersion.Fallo) { v.CerrarFallo.Execute(null); Assert.True(v.AlDia && a.Cambio.Leer() is null); }
    }
}
