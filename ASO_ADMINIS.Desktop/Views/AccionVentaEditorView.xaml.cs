using System.Windows;
using System.Windows.Controls;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Desktop.Views;

public partial class AccionVentaEditorView : UserControl
{
    public AccionVentaEditorView() => InitializeComponent();

    private void AlCargar(object sender, RoutedEventArgs e)
    {
        if (DataContext is AccionVentaEditorViewModel vm)
            vm.TomarClave = () =>
            {
                var clave = ClaveMaestra.Password;
                ClaveMaestra.Clear();
                return clave;
            };
    }

    private void AlDescargar(object sender, RoutedEventArgs e)
    {
        if (DataContext is AccionVentaEditorViewModel vm)
            vm.TomarClave = null;
        ClaveMaestra.Clear();
    }
}
