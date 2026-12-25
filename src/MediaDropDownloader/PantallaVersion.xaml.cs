using System.Windows.Controls;
using System.Windows.Data;

namespace MediaDropDownloader;

public partial class PantallaVersion : UserControl
{
    public PantallaVersion() => InitializeComponent();
    void AlAnunciar(object s, DataTransferEventArgs e) => PantallaDescargar.Anunciar(s);
}
