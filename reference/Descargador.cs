using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Descargador de YouTube")]
[assembly: AssemblyProduct("Descargador de YouTube")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.7.2")]

static class Programa
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main()
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Ventana());
    }
}

class Ventana : Form
{
    static readonly string[] Formatos = {
        "MP4 (vídeo, el más compatible)", "MKV (vídeo)", "WEBM (vídeo)",
        "MP3 (solo audio)", "M4A (solo audio)", "WAV (solo audio, sin compresión)" };
    static readonly string[] CalidadVideo = {
        "Máxima disponible", "2160p (4K)", "1440p", "1080p", "720p", "480p", "360p" };
    static readonly string[] AlturaVideo = { "", "2160", "1440", "1080", "720", "480", "360" };
    static readonly string[] CalidadMp3 = { "320 kbps", "192 kbps", "128 kbps" };
    static readonly string[] CalidadUnica = { "La del original" };

    readonly string dirBase = AppDomain.CurrentDomain.BaseDirectory;
    readonly string dirBin, motor, ffmpeg, deno, rutaConfig, dirTmp;

    TextBox txtEnlace, txtCarpeta;
    ComboBox cbFormato, cbCalidad;
    Button btnPegar, btnCarpeta, btnDescargar, btnAbrir;
    ProgressBar barra;
    Label lblTitulo, lblEstado;
    LinkLabel lnkActualizar;

    Process proceso;
    bool ocupado, cancelado, cerrarAlTerminar;
    string carpetaTemporal, ultimoArchivo;
    readonly StringBuilder errores = new StringBuilder();

    public Ventana()
    {
        dirBin = Path.Combine(dirBase, "bin");
        motor = Path.Combine(dirBin, "yt-dlp.exe");
        ffmpeg = Path.Combine(dirBin, "ffmpeg.exe");
        deno = Path.Combine(dirBin, "deno.exe");
        dirTmp = Path.Combine(dirBin, "tmp");
        rutaConfig = Path.Combine(dirBase, "config.ini");
        CrearInterfaz();
        CargarConfig();
    }

    // ---------- Interfaz ----------

    void CrearInterfaz()
    {
        SuspendLayout();
        Text = "Descargador de YouTube";
        Font = new Font("Segoe UI", 10f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.White;
        ClientSize = new Size(600, 372);
        MinimumSize = new Size(520, 411);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 12), ColumnCount = 3, RowCount = 10 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        for (int i = 0; i < 9; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        t.Controls.Add(Etiqueta("Enlace del vídeo"), 0, 0);
        txtEnlace = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 6, 10) };
        t.Controls.Add(txtEnlace, 0, 1); t.SetColumnSpan(txtEnlace, 2);
        btnPegar = Boton("Pegar", (s, e) => Pegar());
        t.Controls.Add(btnPegar, 2, 1);

        t.Controls.Add(Etiqueta("Formato"), 0, 2);
        t.Controls.Add(Etiqueta("Calidad"), 1, 2);
        cbFormato = Lista(Formatos);
        cbCalidad = Lista(CalidadVideo);
        cbFormato.SelectedIndexChanged += (s, e) => PonerCalidades();
        t.Controls.Add(cbFormato, 0, 3);
        t.Controls.Add(cbCalidad, 1, 3); t.SetColumnSpan(cbCalidad, 2);

        t.Controls.Add(Etiqueta("Guardar en"), 0, 4);
        txtCarpeta = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(3, 3, 6, 10) };
        t.Controls.Add(txtCarpeta, 0, 5); t.SetColumnSpan(txtCarpeta, 2);
        btnCarpeta = Boton("Cambiar…", (s, e) => ElegirCarpeta());
        t.Controls.Add(btnCarpeta, 2, 5);

        btnDescargar = new Button {
            Text = "Descargar", Dock = DockStyle.Fill, Height = 40, Margin = new Padding(3, 6, 3, 10),
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(24, 95, 165), ForeColor = Color.White,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
        btnDescargar.FlatAppearance.BorderSize = 0;
        btnDescargar.Click += (s, e) => { if (ocupado) Cancelar(); else Descargar(); };
        t.Controls.Add(btnDescargar, 0, 6); t.SetColumnSpan(btnDescargar, 3);

        barra = new ProgressBar { Dock = DockStyle.Fill, Height = 14, Maximum = 1000, Margin = new Padding(3, 3, 3, 6) };
        t.Controls.Add(barra, 0, 7); t.SetColumnSpan(barra, 3);

        lblTitulo = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Height = 22, UseMnemonic = false };
        t.Controls.Add(lblTitulo, 0, 8); t.SetColumnSpan(lblTitulo, 3);

        var pie = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pie.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        pie.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        lblEstado = new Label { Dock = DockStyle.Fill, Text = "Pega un enlace y pulsa Descargar.",
            ForeColor = Color.FromArgb(80, 80, 80), UseMnemonic = false };
        pie.Controls.Add(lblEstado, 0, 0);
        btnAbrir = new Button { Text = "Abrir carpeta", AutoSize = true, Visible = false, UseVisualStyleBackColor = true };
        btnAbrir.Click += (s, e) => AbrirCarpeta();
        pie.Controls.Add(btnAbrir, 1, 0);
        lnkActualizar = new LinkLabel { Text = "Actualizar motor de descarga", AutoSize = true, Margin = new Padding(3, 4, 3, 0),
            Font = new Font("Segoe UI", 9f) };
        lnkActualizar.LinkClicked += (s, e) => Actualizar();
        pie.Controls.Add(lnkActualizar, 0, 1);
        t.Controls.Add(pie, 0, 9); t.SetColumnSpan(pie, 3);

        Controls.Add(t);
        AcceptButton = btnDescargar;
        FormClosing += AlCerrar;
        Shown += (s, e) => { txtEnlace.Focus(); ComprobarPiezas(); };
        ResumeLayout(true);
    }

    static Label Etiqueta(string texto)
    {
        return new Label { Text = texto, AutoSize = true, Margin = new Padding(0, 0, 3, 0) };
    }

    static ComboBox Lista(string[] opciones)
    {
        var c = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 3, 3, 10) };
        c.Items.AddRange(opciones);
        c.SelectedIndex = 0;
        return c;
    }

    static Button Boton(string texto, EventHandler alPulsar)
    {
        var b = new Button { Text = texto, Dock = DockStyle.Top, Height = 28, Margin = new Padding(3, 2, 3, 0), UseVisualStyleBackColor = true };
        b.Click += alPulsar;
        return b;
    }

    void PonerCalidades()
    {
        int f = cbFormato.SelectedIndex;
        cbCalidad.Items.Clear();
        cbCalidad.Items.AddRange(f <= 2 ? CalidadVideo : f == 3 ? CalidadMp3 : CalidadUnica);
        cbCalidad.SelectedIndex = 0;
        cbCalidad.Enabled = cbCalidad.Items.Count > 1;
    }

    void Estado(string texto, bool error = false)
    {
        lblEstado.ForeColor = error ? Color.FromArgb(170, 30, 30) : Color.FromArgb(80, 80, 80);
        lblEstado.Text = texto;
    }

    void Ocupar(bool si)
    {
        ocupado = si;
        txtEnlace.Enabled = btnPegar.Enabled = cbFormato.Enabled = btnCarpeta.Enabled = lnkActualizar.Enabled = !si;
        cbCalidad.Enabled = !si && cbCalidad.Items.Count > 1;
        btnDescargar.Text = si ? "Cancelar" : "Descargar";
        btnDescargar.Enabled = true;
    }

    void Indeterminada(bool si)
    {
        barra.Style = si ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
    }

    // ---------- Acciones ----------

    bool ComprobarPiezas()
    {
        if (File.Exists(motor) && File.Exists(ffmpeg) && File.Exists(deno)) return true;
        Estado("Falta la carpeta «bin». Extrae el ZIP completo y abre el programa desde la carpeta extraída.", true);
        return false;
    }

    void Pegar()
    {
        try { if (Clipboard.ContainsText()) txtEnlace.Text = Clipboard.GetText().Trim(); }
        catch { Estado("No se pudo leer el portapapeles. Prueba con Ctrl+V.", true); }
        txtEnlace.Focus();
    }

    void ElegirCarpeta()
    {
        using (var d = new FolderBrowserDialog { Description = "Elige dónde guardar las descargas", SelectedPath = txtCarpeta.Text })
            if (d.ShowDialog(this) == DialogResult.OK) { txtCarpeta.Text = d.SelectedPath; GuardarConfig(); }
    }

    void AbrirCarpeta()
    {
        try
        {
            if (ultimoArchivo != null && File.Exists(ultimoArchivo))
                Process.Start("explorer.exe", "/select,\"" + ultimoArchivo + "\"");
            else
                Process.Start("explorer.exe", "\"" + txtCarpeta.Text + "\"");
        }
        catch (Exception ex) { Estado("No se pudo abrir la carpeta: " + ex.Message, true); }
    }

    // Devuelve la dirección normalizada del vídeo, o null con el motivo en «problema».
    internal static string LimpiarEnlace(string texto, out string problema)
    {
        problema = "Eso no parece un enlace de YouTube.";
        texto = (texto ?? "").Trim();
        if (texto.Length == 0) { problema = "Pega primero el enlace del vídeo."; return null; }
        if (!Regex.IsMatch(texto, "^https?://", RegexOptions.IgnoreCase)) texto = "https://" + texto;
        Uri u;
        if (!Uri.TryCreate(texto, UriKind.Absolute, out u)) return null;
        string host = u.Host.ToLowerInvariant(), id = null;
        if (host == "youtu.be")
            id = u.AbsolutePath.Trim('/');
        else if (host == "youtube.com" || host.EndsWith(".youtube.com") || host == "www.youtube-nocookie.com")
        {
            var m = Regex.Match(u.AbsolutePath, "^/(shorts|live|embed|v)/([^/]+)");
            if (m.Success) id = m.Groups[2].Value;
            else
            {
                m = Regex.Match(u.Query, "[?&]v=([^&]+)");
                if (m.Success) id = m.Groups[1].Value;
                else { problema = "Ese enlace es de una lista o un canal. Abre un vídeo concreto y copia su enlace."; return null; }
            }
        }
        if (id == null) return null;
        if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]{11}$")) { problema = "El enlace está incompleto o mal copiado."; return null; }
        return "https://www.youtube.com/watch?v=" + id;
    }

    static string OpcionesFormato(int formato, int calidad)
    {
        string alto = formato <= 2 && calidad > 0 ? ":" + AlturaVideo[calidad] : "";
        switch (formato)
        {
            // Se respeta primero la resolución y, a igualdad, se prefiere H.264 + AAC.
            case 0: return "-f \"bv*+ba/b\" -S \"res" + alto + ",fps,vcodec:h264,acodec:aac\" --merge-output-format mp4 --remux-video mp4";
            case 1: return "-f \"bv*+ba/b\" -S \"res" + alto + "\" --merge-output-format mkv --remux-video mkv";
            case 2: return "-f \"bv*[ext=webm]+ba[ext=webm]/b[ext=webm]\" -S \"res" + alto + "\" --merge-output-format webm";
            case 3: return "-f \"ba/b\" -x --audio-format mp3 --audio-quality " + new[] { "320K", "192K", "128K" }[calidad];
            case 4: return "-f \"ba[ext=m4a]/ba/b\" -x --audio-format m4a";
            default: return "-f \"ba/b\" -x --audio-format wav";
        }
    }

    void Descargar()
    {
        btnAbrir.Visible = false;
        lblTitulo.Text = "";
        barra.Value = 0;
        if (!ComprobarPiezas()) return;
        string problema, enlace = LimpiarEnlace(txtEnlace.Text, out problema);
        if (enlace == null) { Estado(problema, true); txtEnlace.Focus(); return; }

        string carpeta = txtCarpeta.Text;
        carpetaTemporal = Path.Combine(carpeta, ".descarga-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            var d = Directory.CreateDirectory(carpetaTemporal);
            d.Attributes |= FileAttributes.Hidden;
        }
        catch { carpetaTemporal = null; Estado("No se puede escribir en esa carpeta. Elige otra.", true); return; }

        GuardarConfig();
        ultimoArchivo = null;
        bool esVideo = cbFormato.SelectedIndex <= 2;

        // Se descarga dentro de la carpeta temporal y el resultado se mueve al final. Si el motor viera
        // descargas anteriores del mismo vídeo, las reutilizaría o las borraría al convertir.
        string args = "--ignore-config --no-playlist --newline --color never --encoding utf-8 --no-mtime --windows-filenames"
            + " --ffmpeg-location \"" + ffmpeg + "\" --js-runtimes \"deno:" + deno + "\""
            + " --cache-dir \"" + Path.Combine(dirBin, "cache") + "\""
            + " -o \"%(title).150B.%(ext)s\""
            + " --progress --progress-template \"download:@P|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress._speed_str)s|%(progress._eta_str)s|%(info.vcodec)s\""
            + " --progress-template \"postprocess:@C\""
            + " --print \"before_dl:@T|%(title)s\" --print \"after_move:@F|%(filepath)s\""
            + " --embed-metadata " + OpcionesFormato(cbFormato.SelectedIndex, cbCalidad.SelectedIndex)
            + " -- \"" + enlace + "\"";

        Estado("Buscando el vídeo…");
        Lanzar(args, carpetaTemporal, l => LeerLinea(l, esVideo), c => TerminarDescarga(c, carpeta));
    }

    void LeerLinea(string linea, bool esVideo)
    {
        if (cancelado) return;
        if (linea.StartsWith("@T|")) { lblTitulo.Text = linea.Substring(3); return; }
        if (linea.StartsWith("@F|")) { ultimoArchivo = Path.Combine(carpetaTemporal, linea.Substring(3)); return; }
        if (linea.StartsWith("@C")) { Indeterminada(true); Estado("Convirtiendo y guardando…"); return; }
        if (!linea.StartsWith("@P|")) return;

        var p = linea.Split('|');
        if (p.Length < 6) return;
        double hecho, total;
        bool pistaAudio = p[5].Trim() == "none";
        string que = !esVideo || pistaAudio ? "Descargando audio" : "Descargando vídeo";
        if (Numero(p[1], out hecho) && Numero(p[2], out total) && total > 0)
        {
            double r = Math.Min(1, hecho / total);
            // En vídeo hay dos pistas: la imagen ocupa el 90 % de la barra y el sonido el resto.
            double b = !esVideo ? r : pistaAudio ? 0.9 + 0.1 * r : 0.9 * r;
            Indeterminada(false);
            barra.Value = (int)(1000 * b);
            string extra = "";
            if (r < 1 && !p[3].Contains("Unknown") && !p[3].Contains("N/A")) extra += " · " + p[3].Trim();
            if (r < 1 && !p[4].Contains("Unknown") && !p[4].Contains("N/A")) extra += " · quedan " + p[4].Trim();
            Estado(que + ": " + (int)(r * 100) + " %" + extra);
        }
        else { Indeterminada(true); Estado(que + "…"); }
    }

    static bool Numero(string s, out double v)
    {
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    static string MoverSinPisar(string origen, string carpeta)
    {
        string nombre = Path.GetFileNameWithoutExtension(origen), ext = Path.GetExtension(origen);
        string destino = Path.Combine(carpeta, nombre + ext);
        for (int n = 2; File.Exists(destino); n++) destino = Path.Combine(carpeta, nombre + " (" + n + ")" + ext);
        File.Move(origen, destino);
        return destino;
    }

    void TerminarDescarga(int codigo, string carpeta)
    {
        if (!cancelado && codigo == 0 && ultimoArchivo != null)
        {
            try { ultimoArchivo = MoverSinPisar(ultimoArchivo, carpeta); }
            catch (Exception ex)
            {
                // No se borra la carpeta temporal: el vídeo ya está descargado ahí.
                barra.Value = 0;
                Estado("El vídeo se descargó, pero no se pudo mover: " + ex.Message + " Está en " + ultimoArchivo, true);
                return;
            }
        }
        BorrarCarpeta(carpetaTemporal);
        if (cancelado) { barra.Value = 0; lblTitulo.Text = ""; Estado("Descarga cancelada."); }
        else if (codigo == 0 && ultimoArchivo != null)
        {
            barra.Value = barra.Maximum;
            Estado("Listo. Guardado como " + Path.GetFileName(ultimoArchivo));
            btnAbrir.Visible = true;
        }
        else { barra.Value = 0; Estado(ExplicarError(errores.ToString()), true); }
    }

    static string ExplicarError(string e)
    {
        string m = e.ToLowerInvariant();
        if (m.Contains("not a bot")) return "YouTube pide comprobar que no eres un robot. Espera un rato o prueba desde otra red.";
        if (m.Contains("confirm your age")) return "El vídeo tiene restricción de edad y requiere iniciar sesión, así que no se puede descargar.";
        if (m.Contains("private video")) return "El vídeo es privado.";
        if (m.Contains("members-only") || m.Contains("join this channel")) return "El vídeo es solo para miembros del canal.";
        if (m.Contains("drm")) return "El vídeo está protegido contra copia y no se puede descargar.";
        if (m.Contains("not available in your country") || m.Contains("blocked it in your country")) return "El vídeo no está disponible en tu país.";
        if (m.Contains("requested format is not available")) return "Este vídeo no está en ese formato. Prueba con MP4 o, si ya era MP4, actualiza el motor.";
        if (m.Contains("no space left")) return "No queda espacio en el disco.";
        if (m.Contains("getaddrinfo") || m.Contains("failed to resolve") || m.Contains("timed out") || m.Contains("connection refused"))
            return "No hay conexión con YouTube. Revisa tu internet.";
        if (m.Contains("video unavailable") || m.Contains("not available")) return "El vídeo no está disponible o fue eliminado.";
        if (m.Contains("403")) return "YouTube rechazó la descarga. Pulsa «Actualizar motor de descarga» y vuelve a intentarlo.";
        string ultima = "";
        foreach (var l in e.Split('\n')) if (l.StartsWith("ERROR:")) ultima = l.Substring(6).Trim();
        int corte = ultima.IndexOf("; please report");
        if (corte > 0) ultima = ultima.Substring(0, corte);
        if (ultima.Length > 160) ultima = ultima.Substring(0, 160) + "…";
        return "No se pudo descargar. Prueba a actualizar el motor. " + ultima;
    }

    void Actualizar()
    {
        if (ocupado || !ComprobarPiezas()) return;
        btnAbrir.Visible = false;
        lblTitulo.Text = "";
        Estado("Buscando actualizaciones…");
        bool yaEstaba = false;
        Lanzar("--ignore-config --color never --encoding utf-8 -U", dirBase,
            l => { if (l.Contains("is up to date")) yaEstaba = true; },
            codigo => {
                if (cancelado) Estado("Actualización cancelada.");
                else if (codigo != 0) Estado("No se pudo actualizar. Revisa tu internet e inténtalo más tarde.", true);
                else Estado(yaEstaba ? "El motor ya está en la última versión." : "Motor actualizado.");
            });
    }

    // ---------- Proceso externo ----------

    void Lanzar(string args, string carpeta, Action<string> alLeer, Action<int> alTerminar)
    {
        cancelado = false;
        errores.Length = 0;
        var psi = new ProcessStartInfo(motor, args) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = carpeta,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        try
        {
            // Los temporales se quedan dentro de la carpeta portable.
            Directory.CreateDirectory(dirTmp);
            psi.EnvironmentVariables["TEMP"] = dirTmp;
            psi.EnvironmentVariables["TMP"] = dirTmp;
            psi.EnvironmentVariables["DENO_DIR"] = Path.Combine(dirBin, "cache", "deno");
        }
        catch { }

        Process p;
        try { p = Process.Start(psi); }
        catch (Exception ex)
        {
            BorrarCarpeta(carpetaTemporal);
            Estado("Windows no dejó arrancar el motor de descarga: " + ex.Message, true);
            return;
        }
        proceso = p;
        Ocupar(true);
        Indeterminada(true);

        var hiloErrores = new Thread(() => {
            string l;
            while ((l = p.StandardError.ReadLine()) != null) lock (errores) errores.Append(l).Append('\n');
        }) { IsBackground = true };
        hiloErrores.Start();

        new Thread(() => {
            string l;
            while ((l = p.StandardOutput.ReadLine()) != null) { string linea = l; EnVentana(() => alLeer(linea)); }
            p.WaitForExit();
            hiloErrores.Join(3000);
            int codigo = p.ExitCode;
            EnVentana(() => {
                proceso = null;
                Indeterminada(false);
                Ocupar(false);
                alTerminar(codigo);
                BorrarCarpeta(dirTmp);
                if (cerrarAlTerminar) Close();
            });
        }) { IsBackground = true }.Start();
    }

    void EnVentana(Action a)
    {
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void Cancelar()
    {
        var p = proceso;
        if (p == null || cancelado) return;
        cancelado = true;
        btnDescargar.Enabled = false;
        Estado("Cancelando…");
        // El motor abre procesos hijos (conversor incluido): hay que cerrar todo el árbol.
        try
        {
            Process.Start(new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { try { p.Kill(); } catch { } }
    }

    void AlCerrar(object s, FormClosingEventArgs e)
    {
        if (!ocupado) { GuardarConfig(); return; }
        if (e.CloseReason == CloseReason.UserClosing && !cerrarAlTerminar &&
            MessageBox.Show(this, "Hay una descarga en marcha. ¿Cancelarla y salir?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        { e.Cancel = true; return; }
        if (!ocupado) return;
        e.Cancel = e.CloseReason == CloseReason.UserClosing;
        cerrarAlTerminar = true;
        Cancelar();
    }

    static void BorrarCarpeta(string ruta)
    {
        for (int i = 0; ruta != null && i < 10; i++)
        {
            try { if (Directory.Exists(ruta)) Directory.Delete(ruta, true); return; }
            catch { Thread.Sleep(150); }
        }
    }

    // ---------- Configuración (junto al .exe) ----------

    void CargarConfig()
    {
        var v = new Dictionary<string, string>();
        try
        {
            foreach (var l in File.ReadAllLines(rutaConfig))
            {
                int i = l.IndexOf('=');
                if (i > 0) v[l.Substring(0, i)] = l.Substring(i + 1);
            }
        }
        catch { }
        string x; int n;
        if (v.TryGetValue("formato", out x) && int.TryParse(x, out n) && n >= 0 && n < cbFormato.Items.Count) cbFormato.SelectedIndex = n;
        if (v.TryGetValue("calidad", out x) && int.TryParse(x, out n) && n >= 0 && n < cbCalidad.Items.Count) cbCalidad.SelectedIndex = n;
        if (v.TryGetValue("carpeta", out x) && Directory.Exists(x)) { txtCarpeta.Text = x; return; }

        string casa = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string descargas = Path.Combine(casa, "Downloads");
        txtCarpeta.Text = Directory.Exists(descargas) ? descargas : casa;
    }

    void GuardarConfig()
    {
        try
        {
            File.WriteAllLines(rutaConfig, new[] {
                "carpeta=" + txtCarpeta.Text, "formato=" + cbFormato.SelectedIndex, "calidad=" + cbCalidad.SelectedIndex });
        }
        catch { }
    }
}
