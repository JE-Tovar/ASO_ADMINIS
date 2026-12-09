using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Preferencias de la máquina y de la cuenta.
/// </summary>
public sealed class ConfiguracionViewModel : PantallaViewModelBase
{
    public const string VistaApariencia = "Apariencia";
    public const string VistaCuenta = "Cuenta";
    public const string VistaAplicacion = "Aplicacion";

    public ConfiguracionViewModel(Modulo modulo)
        : base(modulo)
    {
        Apariencia = new AparienciaViewModel();
        Cuenta = new CuentaViewModel(DataSourceFactory.CrearUsuarios(), SesionActual.Instancia);
        Aplicacion = new PreferenciasAppViewModel();
    }

    public AparienciaViewModel Apariencia { get; }
    public CuentaViewModel Cuenta { get; }
    public PreferenciasAppViewModel Aplicacion { get; }

    private string _vistaActual = VistaApariencia;
    public string VistaActual
    {
        get => _vistaActual;
        set
        {
            // Notifica todas: enumerar aqui un OnPropertyChanged por cada Mostrar… es
            // la lista que se queda corta el dia que se agrega una pestanna mas.
            if (SetProperty(ref _vistaActual, value))
                OnTodasLasPropiedadesCambiaron();
        }
    }

    public bool MostrarApariencia => VistaActual == VistaApariencia;
    public bool MostrarCuenta => VistaActual == VistaCuenta;
    public bool MostrarAplicacion => VistaActual == VistaAplicacion;

    /// <summary>
    /// Las pestañas se enlazan en dos vías a IsChecked.
    ///
    /// Antes iban de una sola: la seleccion viajaba de la vista al ViewModel por Command, y el
    /// primer boton llevaba IsChecked="True" escrito a fuego. Si algo cambiaba VistaActual desde
    /// el codigo, los botones seguian marcando la pestana anterior. Escrito asi, el estado vive
    /// en un solo sitio y los dos lados lo leen de ahi.
    ///
    /// El setter solo actua al marcar: al desmarcar ya hay otro boton del grupo encendiendose, y
    /// atender los dos avisos apagaria la pestana recien elegida.
    /// </summary>
    public bool EsApariencia
    {
        get => MostrarApariencia;
        set { if (value) VistaActual = VistaApariencia; }
    }

    public bool EsCuenta
    {
        get => MostrarCuenta;
        set { if (value) VistaActual = VistaCuenta; }
    }

    public bool EsAplicacion
    {
        get => MostrarAplicacion;
        set { if (value) VistaActual = VistaAplicacion; }
    }
}
