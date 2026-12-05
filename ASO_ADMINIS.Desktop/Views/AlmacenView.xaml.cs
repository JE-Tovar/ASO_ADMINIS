using System.Data.Common;
using System.IO;
using System.Windows.Controls;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Desktop.Views;

public partial class AlmacenView : UserControl
{
    public AlmacenView()
    {
        InitializeComponent();
    }

    private void Foto_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is not DataGridRow { Item: Articulo articulo, ToolTip: ToolTip { Content: Image imagen } }
            || DataContext is not AlmacenViewModel vm)
            return;

        try
        {
            imagen.Source = vm.CargarVistaPrevia(articulo);
            e.Handled = imagen.Source is null;
        }
        catch (Exception ex) when (ex is DbException or IOException or FormatException or NotSupportedException
                                       or InvalidOperationException)
        {
            imagen.Source = null;
            e.Handled = true;
            Registro.Error(ex, "No se pudo mostrar la foto del artículo {ArticuloId}", articulo.Id);
        }
    }

    private void Foto_ToolTipClosing(object sender, ToolTipEventArgs e)
    {
        if (sender is DataGridRow { ToolTip: ToolTip { Content: Image imagen } })
            imagen.Source = null;
    }
}
