using System.Windows;
using System.Windows.Controls;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Desktop.Views;

public partial class VentaDetalleView : UserControl
{
    public VentaDetalleView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => ColumnaIva.Visibility =
            e.NewValue is VentaDetalleViewModel { Documento.EsOrdenEntrega: true }
                ? Visibility.Collapsed : Visibility.Visible;
    }
}
