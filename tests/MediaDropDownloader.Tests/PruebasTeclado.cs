using MediaDropDownloader.Core;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MediaDropDownloader.Tests;

public sealed partial class PruebasTeclado
{
    /// <summary>Abre la pantalla fuera de la vista y la recorre con el tabulador.</summary>
    [Fact]
    public void Todo_se_alcanza_con_el_tabulador_y_tiene_nombre()
    {
        Exception? fallo = null;
        paso = "abrir";
        var hilo = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                try { await Recorrer(); } catch (Exception e) { fallo = e; }
                paso += ", apagar " + (fallo?.Message ?? "");
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        hilo.IsBackground = true;
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        Assert.True(hilo.Join(TimeSpan.FromSeconds(90)), "Se ha quedado en: " + paso);
        Assert.True(fallo is null, fallo?.ToString());
    }

    static string paso = "";
    const string Spotify = "https://open.spotify.com/playlist/AAAAAAAAAAAAAAAAAAAAAA";

    static async Task Recorrer()
    {
        using var banco = new BancoDePruebas();
        // La clase App abriría su propia ventana: aquí solo hacen falta los estilos.
        var recursos = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Resources;
        foreach (var r in new[] { "Themes/Oscuro", "Estilos" })
            recursos.MergedDictionaries.Add(new() { Source = new Uri($"/MediaDropDownloader;component/{r}.xaml", UriKind.Relative) });
        var p = new ModeloPrincipal(banco.Servicios, () => "https://falso.test/completo\nhttps://falso.test/fotos");
        var m = p.Descargar;
        var v = new VentanaPrincipal(p) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        // Un error al dibujar no llega a quien espera: sin esto, la prueba seguiría como si nada.
        var alDibujar = new List<string>();
        v.Dispatcher.UnhandledException += (_, x) => { x.Handled = true; alDibujar.Add($"{paso}: {x.Exception}"); };
        v.Show();
        paso = "buscar";
        await m.Lanzar();
        m.Actual!.SoloFragmento = true;
        m.Descargar.Execute(null);
        paso = "descargar";
        while (m.Cola.HayActivas) await Task.Delay(50);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        // De cada lista se entra en lo elegido; el resto se recorre con las flechas.
        Assert.Equal(2, RecorrerPantalla("descargar", v.Pantalla, v.Pantalla.Enfocar, 12));

        p.EnHistorial = true;
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(2, RecorrerPantalla("historial", v.PHistorial, () => v.PHistorial.Caja.Focus(), 3));

        // Una colección de música a la que le faltan canciones, y la vista por días.
        var h = p.Historial;
        var c = banco.Servicios.Historial.Abrir(new(TipoColeccion.Lista, "Noches de carretera", new("https://falso.test/noches"), "YouTube"));
        for (int i = 1; i <= 3; i++)
            banco.Servicios.Historial.Meter(c.Id, banco.Servicios.Historial.Anadir(new() { Fecha = DateTime.Now, Red = "YouTube", Titulo = "Canción " + i, Autor = "Autora", Enlace = "https://falso.test/ok/" + i, Clave = "n" + i, Formato = "M4A", Archivos = [$@"C:\no\{i}.m4a"], Segundos = 200, Origen = c.Id }).Id, i);
        for (int i = 4; i <= 7; i++) banco.Servicios.Historial.AnotarFalta(c.Id, new("f" + i, i, "Canción " + i, "", "https://falso.test/ok/" + i, "Eliminado"));
        h.Refrescar();
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        RecorrerPantalla("historial con colecciones", v.PHistorial, () => v.PHistorial.Caja.Focus(), 5);
        h.AbrirColeccion(c.Id);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        RecorrerPantalla("colección", v.PHistorial, () => v.PHistorial.BotonVolver.Focus(), 14);
        h.Etiquetas.Modo = h.Etiquetas.Modos[1];
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        RecorrerPantalla("colección entera", v.PHistorial, () => v.PHistorial.BotonVolver.Focus(), 13);
        // En la ventana más pequeña no caben la tabla y el panel: al pedirlo desde el menú, ocupa su sitio, y al cerrarlo vuelve la tabla.
        var (an, al) = (v.Width, v.Height);
        (v.Width, v.Height) = (v.MinWidth, v.MinHeight);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.False(v.PHistorial.CabePanel);
        h.SoloEtiquetas = true;
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(v.PHistorial.Detalle.ActualHeight > 150 && !v.PHistorial.Galeria.IsVisible && v.PHistorial.GuardarEtiquetas.IsVisible);
        Fotografiar(v, "es-etiquetas-minima");
        RecorrerPantalla("etiquetas en la ventana mínima", v.PHistorial, () => v.PHistorial.BotonVolver.Focus(), 8);
        v.PHistorial.CerrarDetalle.Command.Execute(null);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(v.PHistorial.Galeria.IsVisible && h.HayElegida);
        (v.Width, v.Height) = (an, al);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        h.Volver.Execute(null);
        h.Vista = h.Vistas[1];
        h.Elegida = h.Entradas.First(t => !t.EsMonton);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(3, RecorrerPantalla("historial por día", v.PHistorial, () => ((ListBoxItem)v.PHistorial.Fotos.ItemContainerGenerator.ContainerFromItem(h.Elegida)).Focus(), 6));

        p.EnAjustes = true;
        for (int i = 0; i < 100 && p.Ajustes.Motores.Any(f => !f.Leida); i++) await Task.Delay(100);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var version = p.Ajustes.Version;
        var nueva = PruebasActualizar.Hacer("1.4.0", PruebasActualizar.Zip("1.4.0")) with { Novedades = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(EnElProyecto("portable/news.json")))! };
        var hecho = new EstadoCambio("1.2.0", "1.3.0", PasoCambio.Hecha) { Datos = new("", null) };
        // Las cuatro tarjetas de la versión, además de la de siempre.
        (string Nombre, Action Poner)[] tarjetasVersion = [("versión nueva", () => version.Ensenar(nueva, null)), ("actualizando", () => version.Ensenar(nueva, null, true)), ("actualizada", () => version.Ensenar(null, hecho)), ("fallo al actualizar", () => version.Ensenar(nueva, hecho with { Paso = PasoCambio.Fallida, Motivo = MotivoFallo.NoArranca })), ("ajustes", () => version.Ensenar(null, null))];
        foreach (var (nombre, poner) in tarjetasVersion)
        {
            poner();
            await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            RecorrerPantalla(nombre, v.PAjustes, () => Hijos(v.PAjustes).OfType<Button>().First(b => b.IsVisible).Focus(), 12);
        }

        p.EnDescargar = true;
        m.Texto = "https://falso.test/lista";
        await m.Lanzar();
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        RecorrerPantalla("lista", v.Pantalla.PLista, () => v.Pantalla.PLista.Vuelta.Focus(), 7);

        banco.Servicios.Motores.RedDePrueba = new PruebasCanciones.Pagina(PruebasCanciones.DeLista("Canción", "Dudosa", "Inexistente", "Rara"));
        m.Texto = Spotify;
        await m.Lanzar();
        while (m.CancionesAbiertas!.Buscando) await Task.Delay(50);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(3, RecorrerPantalla("Spotify", v.Pantalla.PSpotify, () => v.Pantalla.PSpotify.Vuelta.Focus(), 8)); // El filtro, la canción y lo encontrado.

        // Los temas calculados y los del diseño, en claro y en oscuro, tienen que poder leerse.
        paso = "temas";
        var malos = new List<string>();
        foreach (var t in MediaDropDownloader.Tema.Todos) foreach (bool claro in new[] { false, true }) Contraste(t.Nombre, claro, malos);
        Assert.True(malos.Count == 0, string.Join("\n", malos));

        // El menú del botón derecho del historial.
        paso = "menú";
        p.EnHistorial = true;
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var menu = new ContextMenu();
        v.PHistorial.Rellenar(menu.Items, p.Historial.Elegida!);
        Assert.Equal(["Abrir", "Ver en su carpeta", "Descargar en otro formato", "Añadir a una colección", "Copiar los archivos", "Copiar el enlace", "Ver la publicación en el navegador", "Quitar del historial, sin borrar", "Borrar los archivos"],
            menu.Items.OfType<MenuItem>().Select(i => (i.Header as TextBlock)?.Text ?? (string)i.Header));
        v.PHistorial.RellenarColeccion(menu.Items, h.Colecciones.Single());
        Assert.Equal(["Abrir", "Escuchar en orden", "Buscar canciones nuevas", "Ver en su carpeta", "Lista de reproducción (.m3u8)", "Copiar el enlace", "Ver la lista original en el navegador", "Cambiar nombre", "Deshacer colección"],
            menu.Items.OfType<MenuItem>().Select(i => (i.Header as TextBlock)?.Text ?? (string)i.Header));
        // Se abre con la tecla de menú, que sigue el mismo camino que el clic derecho: WPF no deja fingir dónde está el ratón.
        var lista = v.PHistorial.Fotos;
        bool TeclaMenu(UIElement en)
        {
            en.Focus();
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(v), Environment.TickCount, Key.Apps) { RoutedEvent = Keyboard.KeyUpEvent });
            bool abierto = lista.ContextMenu.IsOpen;
            lista.ContextMenu.IsOpen = false;
            return abierto;
        }
        Assert.True(TeclaMenu(Hijos(lista).OfType<ListBoxItem>().First(x => x.DataContext is TarjetaHistorial { EsMonton: false })));
        Assert.Equal(9, lista.ContextMenu.Items.OfType<MenuItem>().Count());

        // El aspecto claro tiene los mismos colores que el oscuro: si falta uno, el control se queda sin él.
        ResourceDictionary Tema(string t) => new() { Source = new Uri($"/MediaDropDownloader;component/Themes/{t}.xaml", UriKind.Relative) };
        Assert.Equal(Tema("Oscuro").Keys.Cast<string>().Order(), Tema("Claro").Keys.Cast<string>().Order());
        // Un estilo con el nombre de un color lo tapa, y al dibujar con ese color se rompe la ventana.
        Assert.Empty(new ResourceDictionary { Source = new("/MediaDropDownloader;component/Estilos.xaml", UriKind.Relative) }.Keys.OfType<string>().Intersect(Tema("Oscuro").Keys.Cast<string>()));

        // La misma ventana en cada idioma: se vuelve a crear, conserva lo que había y no corta ningún botón.
        p.EnDescargar = true;
        m.CancionesAbiertas!.Volver.Execute(null);
        m.Texto = "https://falso.test/lista\nhttps://falso.test/completo\n" + Spotify;
        await m.Lanzar();
        m.AbrirLista.Execute(null);
        int fichas = m.Fichas.Count, tarjetas = m.Tarjetas.Count;
        var cortados = new List<string>();
        async Task Revisar(string idioma, string nombre)
        {
            // Nada de lo que ya estaba escrito se queda en el idioma anterior.
            foreach (var t in idioma == "es" ? [] : Hijos(v).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0 && !Inventado().IsMatch(t.Text)))
                if (Idiomas.Leer(idioma).FirstOrDefault(f => f.Key.Split('{')[0] is { Length: > 5 } c && t.Text.StartsWith(c) && !f.Value.StartsWith(c)).Key != null) cortados.Add($"{idioma}, {nombre}, sin traducir: {t.Text}");
            // En las tarjetas de la versión las columnas miden casi lo mismo en los dos: con uno basta.
            foreach (int ancho in tarjetasVersion[..^1].Any(t => t.Nombre == nombre) ? [1280] : new[] { 760, 1280 })
            {
                v.Width = ancho;
                await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                foreach (var t in Hijos(v).OfType<TextBlock>().Where(t => t.IsVisible && t.TextWrapping == TextWrapping.NoWrap && t.TextTrimming == TextTrimming.None && t.Text.Length > 0))
                    if (Recortado(t)) cortados.Add($"{idioma}, {nombre}, {ancho}: {t.Text}");
                Fotografiar(v, $"{idioma}-{nombre}-{ancho}");
            }
        }
        foreach (var i in Idiomas.Todos)
        {
            paso = "idioma " + i.Codigo;
            Idiomas.PonerEnEsteHilo(i.Codigo);
            System.Globalization.CultureInfo.CurrentCulture = Idiomas.Cultura; // Como hace App: WPF la usa para dibujar las cifras.
            v = v.Rehacer();
            Assert.Equal((fichas, tarjetas, i.DeDerechaAIzquierda), (m.Fichas.Count, m.Tarjetas.Count, v.FlowDirection == FlowDirection.RightToLeft));
            foreach (var (nombre, poner) in ((string, Action)[])[("lista", () => p.EnDescargar = true), ("aviso", () => m.ListaAbierta!.Volver.Execute(null)), ("descargar", () => m.Siguiente.Execute(null)), ("spotify", () => { m.Siguiente.Execute(null); m.AbrirLista.Execute(null); }), ("por día", () => p.EnHistorial = true), ("historial", () => h.Vista = h.Vistas[0]), ("colección", () => h.AbrirColeccion(c.Id)), ("colección entera", () => h.Etiquetas.Modo = h.Etiquetas.Modos[1]), ("versión nueva", () => { p.EnAjustes = true; tarjetasVersion[0].Poner(); }), .. tarjetasVersion[1..]])
            {
                poner();
                await Revisar(i.Codigo, nombre);
            }
            h.Volver.Execute(null);
            h.Vista = h.Vistas[1];
            p.EnDescargar = true;
            m.CancionesAbiertas!.Volver.Execute(null);
            m.Anterior.Execute(null);
            m.Anterior.Execute(null);
            m.AbrirLista.Execute(null);
        }
        Idiomas.PonerEnEsteHilo(null);

        // Lo que quedó a medias la última vez: la pregunta, y la lista desplegada con una ya hecha y otra que ha fallado.
        paso = "recuperar";
        v = v.Rehacer();
        p.EnDescargar = true;
        m.Cancelar.Execute(null);
        m.QuitarTerminadas.Execute(null);
        using (var antes = new Historial(new Ubicaciones(banco.Bin, banco.Datos)))
        {
            void Dejar(string caso, long coleccion, int n, string titulo, bool hecho = false)
            {
                var u = new Uri("https://falso.test/" + caso);
                var o = new Opciones { Tipo = coleccion > 0 ? TipoDescarga.Audio : TipoDescarga.Video, Alto = coleccion > 0 ? null : 1080 };
                long id = antes.Guardar(Pendiente.De(new(u, Redes.Identificar(u), new("yt-dlp", Fallo.Ninguno, "") { Titulo = titulo, TieneVideo = true, TieneAudio = true }, []), o,
                    banco.Servicios.Guardada(banco.Destino), coleccion > 0 ? [new(n, ClaseElemento.Audio) { Titulo = titulo, Clave = "r" + n }] : [], n == 5) with { Coleccion = coleccion });
                if (hecho) antes.PendienteHecho(id, coleccion);
            }
            Dejar("privado/1", c.Id, 2, "Canción 2");
            Dejar("lento/2", c.Id, 3, "Canción 3 con un nombre bastante más largo que el sitio que tiene");
            Dejar("ok/3", c.Id, 1, "Canción 1", hecho: true);
            Dejar("ok/4", 0, 5, "Título ñ de prueba");
        }
        m.Recuperar();
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(m.Preguntando && m.Filas.Count == 2);
        var grupo = (TarjetaLista)m.Filas[0];
        grupo.Desplegar.Execute(null);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        // Continuar, dejar en pausa y descartar; y en la cola, los de la lista, los de cada canción y los de la suelta.
        RecorrerPantalla("pregunta", v.Pantalla, v.Pantalla.Enfocar, 12);
        foreach (var i in Idiomas.Todos)
        {
            paso = "recuperar en " + i.Codigo;
            Idiomas.PonerEnEsteHilo(i.Codigo);
            System.Globalization.CultureInfo.CurrentCulture = Idiomas.Cultura;
            v = v.Rehacer();
            await Revisar(i.Codigo, "recuperar");
        }
        Idiomas.PonerEnEsteHilo(null);
        v = v.Rehacer();
        m.Cola.ALaVez = 1;
        grupo.Continuar.Execute(null);
        while (!grupo.HayFallidas || grupo.Piezas[1].E.Avance is null) await Task.Delay(50);
        foreach (var i in Idiomas.Todos)
        {
            paso = "lista en marcha en " + i.Codigo;
            Idiomas.PonerEnEsteHilo(i.Codigo);
            System.Globalization.CultureInfo.CurrentCulture = Idiomas.Cultura;
            v = v.Rehacer();
            await Revisar(i.Codigo, "lista en la cola");
        }
        Idiomas.PonerEnEsteHilo(null);
        v = v.Rehacer();
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(m.Preguntando && m.Recuperadas.Count == 1); // La suelta sigue sin decidir.
        RecorrerPantalla("lista en la cola", v.Pantalla, v.Pantalla.Enfocar, 14);

        // Elegir un fragmento. Con el motor simulado la vista previa falla, así que también se mira el aviso.
        paso = "fragmento";
        await m.BuscarEnlace("https://falso.test/completo");
        m.ElegirFragmento.Execute(null);
        var trozo = m.FragmentoAbierto!;
        while (trozo.Preparando) await Task.Delay(50);
        (trozo.Inicio, trozo.Fin) = (2.5, 6);
        trozo.Otro.Execute(null);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        // Volver, entero, reintentar, inicio, final, tres tiradores, dos horas, calidad, formato, quitar, descargar y otro.
        RecorrerPantalla("fragmento", v.Pantalla.PFragmento, () => v.Pantalla.PFragmento.Vuelta.Focus(), 15);
        foreach (var i in Idiomas.Todos)
        {
            paso = "fragmento en " + i.Codigo;
            Idiomas.PonerEnEsteHilo(i.Codigo);
            System.Globalization.CultureInfo.CurrentCulture = Idiomas.Cultura;
            v = v.Rehacer();
            await Revisar(i.Codigo, "fragmento");
        }
        Idiomas.PonerEnEsteHilo(null);
        trozo.Volver.Execute(null);
        paso = "cerrar";
        await m.Cola.Cerrar();
        paso = "cerrar ventana";
        v.Close();
        paso = "esperar";
        await Task.Delay(300);
        paso = "borrar";
        // Al final: si fallan antes de cerrar, el banco espera a la ventana, la ventana al banco, y no se llega a ver por qué.
        Assert.True(cortados.Count == 0, string.Join("\n", cortados));
        Assert.True(alDibujar.Count == 0, string.Join("\n\n", alDibujar.Take(3)));
    }

    /// <summary>Los nombres de mentira que empiezan como un texto de la aplicación.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^(Título ñ|Canción \d)")] private static partial System.Text.RegularExpressions.Regex Inventado();

    /// <summary>Si a un texto de una sola línea le falta sitio a lo ancho en alguno de sus padres.</summary>
    static string EnElProyecto(string f) { for (var d = new DirectoryInfo(AppContext.BaseDirectory); ; d = d.Parent!) if (File.Exists(Path.Combine(d.FullName, f))) return Path.Combine(d.FullName, f); }

    static bool Recortado(TextBlock t)
    {
        var m = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, Language = t.Language };
        m.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        double falta = m.DesiredSize.Width - 1;
        if (t.ActualWidth < falta) return true;
        for (var o = VisualTreeHelper.GetParent(t) as FrameworkElement; o != null; o = VisualTreeHelper.GetParent(o) as FrameworkElement)
            if (LayoutInformation.GetLayoutClip(o) is { } c && t.TransformToAncestor(o).TransformBounds(new(t.RenderSize)) is var r && (r.Left < c.Bounds.Left - 1 || r.Right > c.Bounds.Right + 1)) return true;
        return false;
    }

    /// <summary>Con la variable IMAGENES puesta en una carpeta, guarda cómo se ve cada pantalla en cada idioma.</summary>
    static void Fotografiar(Window v, string nombre)
    {
        if (Environment.GetEnvironmentVariable("IMAGENES") is not { Length: > 0 } carpeta) return;
        var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)v.ActualWidth, (int)v.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(b) } };
        using var f = File.Create(Path.Combine(carpeta, nombre + ".png"));
        png.Save(f);
    }

    /// <summary>Devuelve cuántos elementos de lista elegidos se han visitado.</summary>
    static int RecorrerPantalla(string cual, FrameworkElement pantalla, Action empezar, int minimo)
    {
        paso = "recorrer " + cual;
        var vistos = new List<FrameworkElement>();
        empezar();
        for (int i = 0; i < 60 && Keyboard.FocusedElement is FrameworkElement f && !vistos.Contains(f); i++)
        {
            vistos.Add(f);
            f.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        string Nombre(FrameworkElement f) => UIElementAutomationPeer.CreatePeerForElement(f)?.GetName() ?? "";
        string lista = cual + "\n" + string.Join("\n", vistos.Select(f => $"{f.GetType().Name}: {Nombre(f)}"));
        Assert.All(vistos, f => Assert.True(FocoEntero(f), $"El marco del foco se corta en «{Nombre(f)}» ({cual})"));
        Assert.All(vistos, f => Assert.True(Nombre(f).Length > 0 || f is ListBoxItem, "Sin nombre:\n" + lista));

        // Todo botón, campo, casilla o desplegable visible tiene que haber salido en el recorrido.
        var deben = Hijos(pantalla).OfType<Control>().Where(c => c.IsVisible && c.IsEnabled && c.Focusable && c.IsTabStop
            && c is Button or TextBox or CheckBox or ComboBox or Slider && c.TemplatedParent is null or ContentPresenter).ToArray();
        Assert.True(deben.Length >= minimo, lista);
        Assert.All(deben, c => Assert.True(vistos.Contains(c), $"No se llega a «{Nombre(c)}»:\n{lista}"));
        return vistos.OfType<ListBoxItem>().Count(x => x.IsSelected);
    }

    /// <summary>El marco del foco sobresale 4 puntos: a los lados no puede cortarlo ningún padre que recorte.</summary>
    static bool FocoEntero(FrameworkElement f)
    {
        for (var o = VisualTreeHelper.GetParent(f); o != null; o = VisualTreeHelper.GetParent(o))
            if (o is ScrollContentPresenter s && s.TemplatedParent is ScrollViewer && f.TransformToAncestor(s).TransformBounds(new(f.RenderSize)) is var r
                && (r.Left < 3.9 || r.Right > s.ActualWidth - 3.9)) return false;
        return true;
    }

    /// <summary>Contraste mínimo de las normas de accesibilidad: 4,5 para el texto y 3 para los marcos.</summary>
    static void Contraste(string tema, bool claro, List<string> malos)
    {
        var d = MediaDropDownloader.Tema.Colores(tema, claro);
        Color[] De(string k) => d[k] is SolidColorBrush s ? [s.Color] : [.. ((GradientBrush)d[k]).GradientStops.Select(g => g.Color)];
        static double Luz(Color c) { static double F(byte v) { double x = v / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } return .2126 * F(c.R) + .7152 * F(c.G) + .0722 * F(c.B); }
        // Un panel que deja ver el fondo se mira sobre cada color del gradiente.
        Color[] Sobre(string k) => [.. De(k).SelectMany(c => c.A == 255 ? [c] : De("Ventana").Select(v => { double a = c.A / 255.0; byte M(byte x, byte y) => (byte)(x * a + y * (1 - a)); return Color.FromRgb(M(c.R, v.R), M(c.G, v.G), M(c.B, v.B)); }))];
        void Mide(double minimo, string letra, params string[] fondos)
        {
            foreach (var f in fondos) foreach (var c in Sobre(f)) foreach (var l in De(letra))
            {
                double x = Luz(l), y = Luz(c), r = (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
                if (r < minimo) malos.Add($"{tema} {(claro ? "claro" : "oscuro")}: {letra} sobre {f} da {r:0.00} y hace falta {minimo}");
            }
        }
        Mide(4.5, "Texto", "Ventana", "Panel", "Menu", "Campo", "Fondo", "Hueco", "Tarjeta", "TarjetaOn", "BotonFondo", "Seleccion", "Resalte", "Aviso");
        Mide(4.5, "Texto2", "Ventana", "Panel", "Menu", "Seleccion"); Mide(4.5, "Texto3", "Panel", "Hueco", "Tarjeta");
        Mide(4.5, "Enlace", "Ventana", "Panel"); Mide(4.5, "AvisoLetra", "Aviso", "Ventana", "Panel", "Seleccion"); Mide(4.5, "AvisoTexto", "AvisoBoton");
        Mide(4.5, "AccionTexto", "Accion"); Mide(4.5, "Guia", "Campo"); Mide(4.5, "SeccionTexto", "Ventana"); Mide(4.5, "SeccionOnTexto", "Seleccion");
        Mide(4.5, "TipoOnTexto", "TipoOn"); Mide(4.5, "ChipTexto", "Chip", "Seleccion"); Mide(4.5, "ChipOnTexto", "ChipOn");
        Mide(4.5, "BienTexto", "BienFondo"); Mide(4.5, "DudaTexto", "DudaFondo");
        Mide(3, "Marca", "Ventana", "Panel", "Menu");
    }

    static IEnumerable<DependencyObject> Hijos(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var h = VisualTreeHelper.GetChild(o, i);
            yield return h;
            foreach (var n in Hijos(h)) yield return n;
        }
    }
}
