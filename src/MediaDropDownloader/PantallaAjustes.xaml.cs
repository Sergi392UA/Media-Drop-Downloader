using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MediaDropDownloader.Core;

namespace MediaDropDownloader;

public partial class PantallaAjustes : UserControl
{
    public PantallaAjustes() => InitializeComponent();
    internal void EnfocarIdioma() { CajaIdioma.BringIntoView(); CajaIdioma.Focus(); }
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);

    /// <summary>Escribe el dato donde está el cursor, o en lugar de lo que haya marcado.</summary>
    void AlPonerDato(object s, RoutedEventArgs e)
    {
        string dato = ((DatoNombre)((FrameworkElement)s).DataContext).Texto;
        int i = CajaNombre.SelectionStart;
        CajaNombre.SelectedText = dato;
        CajaNombre.Select(i + dato.Length, 0);
        CajaNombre.Focus();
    }
}
