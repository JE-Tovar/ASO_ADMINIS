using System.Windows;
using System.Windows.Controls;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Desktop.Views;

public partial class AdministracionView : UserControl
{
    public AdministracionView()
    {
        InitializeComponent();
    }

    private void GuardarClaveVentas_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdministracionViewModel vm)
            return;
        var dialogos = new ServicioDialogo();
        try
        {
            vm.Organizacion.GuardarClaveVentas(ClaveVentasNueva.Password, ClaveVentasConfirmacion.Password);
            dialogos.Informar("Clave actualizada", "La clave maestra de ventas se guardó.");
        }
        catch (Exception ex)
        {
            dialogos.Informar("No se pudo guardar la clave maestra", ex.Message);
        }
        finally
        {
            ClaveVentasNueva.Clear();
            ClaveVentasConfirmacion.Clear();
        }
    }
}
