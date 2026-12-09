using System.Windows;
using System.Windows.Controls;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Desktop.Views;

public partial class OrdenesCasheaView : UserControl
{
    public OrdenesCasheaView() => InitializeComponent();

    private void CopiarNumero(object sender, RoutedEventArgs e)
    {
        NumeroFiscal.Focus();
        NumeroFiscal.SelectAll();
        NumeroFiscal.Copy();
    }

    private void AlCargar(object sender, RoutedEventArgs e)
    {
        if (DataContext is OrdenesCasheaViewModel vm)
            vm.TomarClave = () =>
            {
                var clave = Clave.Password;
                Clave.Clear();
                return clave;
            };
    }

    private void AlDescargar(object sender, RoutedEventArgs e)
    {
        if (DataContext is OrdenesCasheaViewModel vm)
            vm.TomarClave = null;
        Clave.Clear();
    }
}
