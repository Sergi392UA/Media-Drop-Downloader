using System.Runtime.InteropServices;
using System.Text;

namespace MediaDropDownloader.Core;

public sealed class ErrorSqlite(int codigo, string mensaje) : IOException($"SQLite {codigo}: {mensaje}")
{
    /// <summary>El archivo no es una base de datos o está dañado.</summary>
    public bool Estropeada => (codigo & 0xFF) is 11 or 26;
}

/// <summary>Lo justo para usar el SQLite que ya trae Windows (winsqlite3.dll), sin añadir bibliotecas.</summary>
sealed class Sqlite : IDisposable
{
    const string Dll = "winsqlite3.dll";
    [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] archivo, out nint db, int opciones, nint vfs);
    [DllImport(Dll)] static extern int sqlite3_close_v2(nint db);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport(Dll)] static extern nint sqlite3_errmsg(nint db);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(nint db, byte[] sql, int largo, out nint orden, nint resto);
    [DllImport(Dll)] static extern int sqlite3_bind_text(nint orden, int i, byte[] texto, int largo, nint liberar);
    [DllImport(Dll)] static extern int sqlite3_bind_int64(nint orden, int i, long valor);
    [DllImport(Dll)] static extern int sqlite3_step(nint orden);
    [DllImport(Dll)] static extern int sqlite3_finalize(nint orden);
    [DllImport(Dll)] static extern nint sqlite3_column_text(nint orden, int i);
    [DllImport(Dll)] static extern int sqlite3_column_bytes(nint orden, int i);
    [DllImport(Dll)] static extern long sqlite3_column_int64(nint orden, int i);
    [DllImport(Dll)] static extern long sqlite3_last_insert_rowid(nint db);

    const int Fila = 100, Hecho = 101, LeerEscribirCrear = 6;
    static readonly nint Copiar = -1; // SQLite se queda su propia copia del texto.
    readonly Lock cerrojo = new();
    nint db;
    bool enBloque;

    public Sqlite(string archivo) : this(archivo, LeerEscribirCrear) { }

    /// <summary>Abre sin bloquear ni crear nada al lado. Solo vale si nadie está escribiendo en él.</summary>
    public static Sqlite SoloLeer(string archivo) => new(new Uri(archivo).AbsoluteUri + "?immutable=1", 1 | 0x40);

    Sqlite(string archivo, int opciones)
    {
        int c = sqlite3_open_v2(Utf8(archivo), out db, opciones, 0);
        if (c != 0) { var e = Error(c); Dispose(); throw e; }
        sqlite3_busy_timeout(db, 3000); // Por si hay otra ventana abierta.
    }

    static byte[] Utf8(string t) => Encoding.UTF8.GetBytes(t + "\0");
    ErrorSqlite Error(int c) => new(c, Marshal.PtrToStringUTF8(sqlite3_errmsg(db)) ?? "");

    /// <summary>Los valores van siempre como parámetros (?), nunca dentro del texto de la orden.</summary>
    public List<T> Pedir<T>(string sql, Func<Lector, T> leer, params object?[] valores)
    {
        lock (cerrojo)
        {
            if (db == 0) throw new ErrorSqlite(21, "cerrada");
            int c = sqlite3_prepare_v2(db, Utf8(sql), -1, out nint o, 0);
            if (c != 0) throw Error(c);
            try
            {
                for (int i = 0; i < valores.Length; i++)
                {
                    if (valores[i] is null) continue; // Lo que no se rellena es NULL.
                    if (valores[i] is string s) { var b = Encoding.UTF8.GetBytes(s); c = sqlite3_bind_text(o, i + 1, b.Length == 0 ? [0] : b, b.Length, Copiar); }
                    else c = sqlite3_bind_int64(o, i + 1, Convert.ToInt64(valores[i]));
                    if (c != 0) throw Error(c);
                }
                var r = new List<T>();
                while ((c = sqlite3_step(o)) == Fila) r.Add(leer(new Lector(o)));
                return c == Hecho ? r : throw Error(c);
            }
            finally { sqlite3_finalize(o); }
        }
    }

    public void Hacer(string sql, params object?[] valores) => Pedir(sql, _ => 0, valores);

    public long Insertar(string sql, params object?[] valores)
    {
        lock (cerrojo) { Hacer(sql, valores); return sqlite3_last_insert_rowid(db); }
    }

    /// <summary>O se hace todo o no se hace nada, y de paso es mucho más rápido.</summary>
    public void EnBloque(Action hacer)
    {
        lock (cerrojo)
        {
            if (enBloque) { hacer(); return; } // Dentro de otro: acaba con él.
            Hacer("BEGIN IMMEDIATE");
            enBloque = true;
            try { hacer(); Hacer("COMMIT"); }
            catch { try { Hacer("ROLLBACK"); } catch (ErrorSqlite) { } throw; }
            finally { enBloque = false; }
        }
    }

    public void Dispose() { lock (cerrojo) { if (db != 0) sqlite3_close_v2(db); db = 0; } }

    public readonly struct Lector(nint o)
    {
        public long Numero(int i) => sqlite3_column_int64(o, i);
        public string? Texto(int i)
        {
            nint p = sqlite3_column_text(o, i);
            return p == 0 ? null : Marshal.PtrToStringUTF8(p, sqlite3_column_bytes(o, i));
        }
    }
}
