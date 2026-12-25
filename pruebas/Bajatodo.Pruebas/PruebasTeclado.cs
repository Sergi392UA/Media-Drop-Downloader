using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Bajatodo.Pruebas;

public sealed class PruebasTeclado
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
        Assert.True(hilo.Join(TimeSpan.FromSeconds(15)), "Se ha quedado en: " + paso);
        Assert.True(fallo is null, fallo?.ToString());
    }

    static string paso = "";

    static async Task Recorrer()
    {
        using var banco = new BancoDePruebas();
        // La clase App abriría su propia ventana: aquí solo hacen falta los estilos.
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Resources =
            (ResourceDictionary)Application.LoadComponent(new Uri("/Bajatodo;component/Estilos.xaml", UriKind.Relative));
        var m = new ModeloDescargar(banco.Motores, banco.Destino, () => "https://falso.test/completo\nhttps://falso.test/fotos");
        var v = new VentanaPrincipal(m) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        v.Show();
        paso = "buscar";
        await m.Lanzar();
        m.Actual!.SoloFragmento = true;
        m.Descargar.Execute(null);
        paso = "descargar";
        while (m.Cola.HayActivas) await Task.Delay(50);
        await v.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

        paso = "recorrer";
        var vistos = new List<FrameworkElement>();
        v.Pantalla.Enfocar();
        for (int i = 0; i < 60 && Keyboard.FocusedElement is FrameworkElement f && !vistos.Contains(f); i++)
        {
            vistos.Add(f);
            f.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        string Nombre(FrameworkElement f) => UIElementAutomationPeer.CreatePeerForElement(f)?.GetName() ?? "";
        string lista = string.Join("\n", vistos.Select(f => $"{f.GetType().Name}: {Nombre(f)}"));
        Assert.All(vistos, f => Assert.True(Nombre(f).Length > 0 || f is ListBoxItem, "Sin nombre:\n" + lista));

        // Todo botón, campo, casilla o desplegable visible tiene que haber salido en el recorrido.
        var deben = Hijos(v.Pantalla).OfType<Control>().Where(c => c.IsVisible && c.IsEnabled && c.Focusable && c.IsTabStop
            && c is Button or TextBox or CheckBox or ComboBox && c.TemplatedParent is null or ContentPresenter).ToArray();
        Assert.True(deben.Length >= 12, lista);
        Assert.All(deben, c => Assert.True(vistos.Contains(c), $"No se llega a «{Nombre(c)}»:\n{lista}"));
        // De cada lista se entra en lo elegido; el resto se recorre con las flechas.
        Assert.Equal(2, vistos.OfType<ListBoxItem>().Count(x => x.IsSelected));

        paso = "cerrar";
        await m.Cola.Cerrar();
        paso = "cerrar ventana";
        v.Close();
        paso = "esperar";
        await Task.Delay(300);
        paso = "borrar";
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
