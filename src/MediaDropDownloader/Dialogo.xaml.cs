using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MediaDropDownloader;

/// <summary>Un cuadro con los colores de la aplicación: pregunta algo o pide un nombre.</summary>
public partial class Dialogo : Window
{
    public Dialogo(string titulo, string texto, string boton)
    {
        InitializeComponent();
        VentanaPrincipal.PonerIdioma(this);
        Title = Encabezado.Text = titulo;
        Explicacion.Text = texto;
        Explicacion.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Si.Content = boton;
        MouseLeftButtonDown += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
    }

    void AlAceptar(object s, RoutedEventArgs e) => DialogResult = true;
    void AlEscribir(object s, TextChangedEventArgs e) => Si.IsEnabled = Caja.Text.Trim().Length > 0;

    /// <summary>Al borrar, el botón que tiene el foco es «Cancelar»: un Intro sin querer no borra nada.</summary>
    public static bool Preguntar(Window de, string titulo, string texto, string boton)
    {
        var d = new Dialogo(titulo, texto, boton) { Owner = de };
        d.Si.IsDefault = false;
        d.Loaded += (_, _) => d.No.Focus();
        return d.ShowDialog() == true;
    }

    public static string? Pedir(Window de, string titulo, string valor, string boton)
    {
        var d = new Dialogo(titulo, "", boton) { Owner = de };
        d.PonerCaja(valor);
        return d.ShowDialog() == true ? d.Caja.Text : null;
    }

    void PonerCaja(string valor)
    {
        Caja.Visibility = Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(Caja, Tr("Nombre"));
        Caja.Text = valor;
        Si.IsEnabled = valor.Trim().Length > 0;
        Loaded += (_, _) => { Caja.Focus(); Caja.SelectAll(); };
    }
}
