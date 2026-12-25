using System.Windows.Controls;
using System.Windows.Data;

namespace Bajatodo;

public partial class PantallaAjustes : UserControl
{
    public PantallaAjustes() => InitializeComponent();
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
}
