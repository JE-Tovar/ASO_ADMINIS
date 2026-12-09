using System;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Controls;
using ASO_ADMINIS.Desktop.Navigation;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Ventas · Clientes-Proveedores: el padrón de las dos partes con las que se opera —clientes,
/// a quienes se factura, y proveedores, de quienes se compra—. Son dos páginas completas con
/// su propia barra y listado; arriba se alterna entre una y otra con pestañas, mismo patrón
/// que el conmutador de Banco (RadioButton con el estilo SegmentedTabStyle).
///
/// Implementa <see cref="IPantalla"/> a mano en vez de heredar
/// <see cref="PantallaViewModelBase"/>: el motivo es <see cref="Desconectar"/>, que además de
/// su propia suscripción tiene que dar de baja las de las dos páginas internas (igual que hace
/// <see cref="PantallaCrudViewModel{T, TId}"/> con su copia de estos miembros).
/// </summary>
public sealed class ClientesProveedoresViewModel : ViewModelBase, IPantalla
{
    /// <summary>Las dos secciones comparten la clave del submódulo contenedor. Su Permiso, que
    /// se deriva de la clave, es el de la pantalla completa: ninguna sección se consulta por
    /// separado, y el encabezado de cada página usa el nombre propio ("Clientes",
    /// "Proveedores").</summary>
    private static readonly Submodulo SeccionClientes = new(
        "Ventas.ClientesProveedores", "Clientes",
        "Padrón de clientes con su RIF o cédula, para facturarles.", Iconos.Usuarios);

    private static readonly Submodulo SeccionProveedores = new(
        "Ventas.ClientesProveedores", "Proveedores",
        "Maestro de proveedores de la organización.", Iconos.Proveedor);

    private const string VistaClientes = "Clientes";
    private const string VistaProveedores = "Proveedores";

    public event EventHandler? VolverSolicitado;

    public Modulo Modulo { get; }
    public Submodulo? Submodulo { get; }
    public ICommand VolverCommand { get; }

    public ClientesViewModel Clientes { get; }
    public ProveedoresViewModel Proveedores { get; }

    public ClientesProveedoresViewModel(Modulo modulo, Submodulo submodulo)
    {
        Modulo = modulo;
        Submodulo = submodulo;
        VolverCommand = new RelayCommand(() => VolverSolicitado?.Invoke(this, EventArgs.Empty));
        Clientes = new ClientesViewModel(modulo, SeccionClientes);
        Proveedores = new ProveedoresViewModel(modulo, SeccionProveedores);
    }

    /// <summary>Las dos páginas, aunque solo se vea una: alta o edición en una tiene que
    /// reflejarse al alternar, y el bus de cambios recarga la pantalla entera.</summary>
    public void Recargar()
    {
        Clientes.Recargar();
        Proveedores.Recargar();
    }

    public void Desconectar()
    {
        Clientes.Desconectar();
        Proveedores.Desconectar();
    }

    private string _vistaActual = VistaClientes;
    public string VistaActual
    {
        get => _vistaActual;
        set { if (SetProperty(ref _vistaActual, value)) OnTodasLasPropiedadesCambiaron(); }
    }

    public bool MostrarClientes => VistaActual == VistaClientes;
    public bool MostrarProveedores => VistaActual == VistaProveedores;

    /// <summary>
    /// Las dos pestañas, enlazadas en DOS VÍAS al IsChecked de su botón, como en
    /// <see cref="BancoViewModel"/>. El setter solo actúa al marcar: al desmarcar ya hay otro
    /// botón del grupo encendiéndose.
    /// </summary>
    public bool EsClientes
    {
        get => MostrarClientes;
        set { if (value) VistaActual = VistaClientes; }
    }

    public bool EsProveedores
    {
        get => MostrarProveedores;
        set { if (value) VistaActual = VistaProveedores; }
    }
}
