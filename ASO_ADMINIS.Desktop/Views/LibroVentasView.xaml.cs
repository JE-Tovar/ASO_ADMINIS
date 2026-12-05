using System.Windows.Controls;
using System.Windows.Data;

namespace ASO_ADMINIS.Desktop.Views;

public partial class LibroVentasView : UserControl
{
    public LibroVentasView()
    {
        InitializeComponent();
        BindingOperations.SetBinding(ColumnaInterno, DataGridColumn.VisibilityProperty,
            new Binding("DataContext.EsGeneral")
            {
                Source = this,
                Converter = new BooleanToVisibilityConverter(),
                FallbackValue = System.Windows.Visibility.Collapsed
            });
    }
}
