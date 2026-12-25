using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MediaDropDownloader.Core;

/// <summary>Firma las versiones. La clave privada no se enseña, no se copia y no puede estar dentro del repositorio.</summary>
static class Firma
{
    public static int Crear(string privada, string publica)
    {
        if (File.Exists(privada)) return No("Ya hay una clave ahí. No se toca: con otra, las versiones instaladas no aceptarían las nuevas.");
        if (EnRepositorio(privada)) return No("La clave privada no puede estar dentro de un repositorio.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(privada))!);
        using var clave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using (var f = new StreamWriter(new FileStream(privada, FileMode.CreateNew))) f.Write(clave.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(publica, Convert.ToBase64String(clave.ExportSubjectPublicKeyInfo()) + "\n");
        Console.WriteLine("Clave creada. Guarda una copia de la privada en otro sitio.");
        return 0;
    }

    public static int Firmar(string zip, string privada, string novedades, string? publica)
    {
        if (EnRepositorio(privada)) return No("La clave privada no puede estar dentro de un repositorio.");
        List<ArchivoPaquete> archivos = [];
        byte[] programa = [];
        using (var z = ZipFile.OpenRead(zip))
            foreach (var e in z.Entries)
            {
                if (!e.FullName.StartsWith(Paquete.Carpeta)) return No("Hay algo fuera de su carpeta: " + e.FullName);
                using var s = e.Open();
                if (e.Name == Paquete.Programa) { using var m = new MemoryStream(); using (var x = e.Open()) x.CopyTo(m); programa = m.ToArray(); }
                archivos.Add(new(e.FullName[Paquete.Carpeta.Length..], e.Length, Convert.ToHexStringLower(SHA256.HashData(s))));
            }
        // Si WPF o las licencias cambian de archivos, hay que decirlo en Paquete.Propios: de ahí sale lo que se guarda para volver atrás.
        if (!archivos.Select(a => a.Nombre).Order().SequenceEqual(Paquete.Propios.Order())) return No("Los archivos del ZIP no son los de Paquete.Propios.");
        // Lo que se compila para probar una actualización no puede acabar publicado: ni su GitHub de mentira ni su clave.
        string lleva = publica is null ? Paquete.Clave : File.ReadAllText(publica).Trim();
        if (programa.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(lleva)) < 0) return No("El programa del ZIP no lleva esa clave pública.");
        if (publica is null && programa.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("MDD_SERVIDOR")) >= 0) return No("Ese programa es el de las pruebas.");
        string nombre = Path.GetFileName(zip), version = nombre.Split('-') is { Length: > 3 } p ? p[3] : "";
        var paquete = new Paquete(Idiomas.Aplicacion, version, nombre, new FileInfo(zip).Length, Paquete.SumaDe(zip), archivos)
        { Novedades = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(novedades))! };
        using var clave = ECDsa.Create();
        clave.ImportFromPem(File.ReadAllText(privada));
        string firmado = paquete.Firmar(clave);
        if (Paquete.Leer(firmado, lleva) is null) return No("Esa clave no es la que lleva la aplicación: nadie podría instalar esta versión.");
        File.WriteAllText(zip + ".sig", firmado);
        Console.WriteLine($"Firmada la {version}: {archivos.Count} archivos.");
        return 0;
    }

    static bool EnRepositorio(string f) { for (var d = Directory.GetParent(Path.GetFullPath(f)); d != null; d = d.Parent) if (Path.Exists(Path.Combine(d.FullName, ".git"))) return true; return false; }
    static int No(string por) { Console.Error.WriteLine(por); return 1; }
}
