using System.Windows.Input;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class CuentasPorCobrarViewModel : PantallaCrudViewModel<CuentaPorCobrar, int>
{
    private readonly IServicioDialogo _dialogos;
    private readonly ISesionActual _sesion;
    private readonly CuentasPorCobrarService _servicio;
    private string _filtroEstado = "Todas";
    private IReadOnlyDictionary<int, IReadOnlyList<CuotaCredito>> _cuotas = new Dictionary<int, IReadOnlyList<CuotaCredito>>();

    public CuentasPorCobrarViewModel(Modulo modulo, Submodulo submodulo)
        : this(modulo, submodulo, DataSourceFactory.CrearCuentasPorCobrar(),
               DataSourceFactory.CrearServicioCuentasPorCobrar(), new ServicioDialogo(), SesionActual.Instancia)
    {
    }

    internal CuentasPorCobrarViewModel(Modulo modulo, Submodulo submodulo, ICuentaPorCobrarDataSource fuente,
                                      CuentasPorCobrarService servicio, IServicioDialogo dialogos, ISesionActual sesion)
        : base(modulo, submodulo, fuente, dialogos, sesion)
    {
        _dialogos = dialogos;
        _sesion = sesion;
        _servicio = servicio;
        CambiarFiltroEstadoCommand = new RelayCommand<string>(filtro =>
        {
            _filtroEstado = filtro;
            ItemsView.Refresh();
        });
        RegistrarCobroCommand = new RelayCommand(RegistrarCobro,
            () => SelectedItem is { Estado: EstadoCuentaPorCobrar.Pendiente, SaldoBs: > 0 }
                  && _sesion.Puede(Permisos.CuentasPorCobrar.Cobrar));
        CalcularVencimientos();
    }

    public ICommand CambiarFiltroEstadoCommand { get; }
    public ICommand RegistrarCobroCommand { get; }
    public string ResumenDeuda => $"Por cobrar Bs {Items.Where(c => c.SaldoBs > 0m).Sum(c => c.SaldoBs):N2}" +
        $" · vencido Bs {_cuotas.Values.Sum(c => c.Where(q => q.Vence < DateTime.Today).Sum(q => q.SaldoBs)):N2}" +
        $" · saldo a favor Bs {-Items.Where(c => c.SaldoBs < 0m).Sum(c => c.SaldoBs):N2}";

    public string AntiguedadTexto
    {
        get
        {
            var hoy = DateTime.Today;
            var vencidas = _cuotas.Values.SelectMany(c => c)
                .Where(c => c.SaldoBs > 0m && c.Vence < hoy).ToList();
            decimal Entre(int menor, int mayor) => vencidas.Where(c =>
                c.DiasAtraso(hoy) >= menor && c.DiasAtraso(hoy) <= mayor).Sum(c => c.SaldoBs);
            var proximas = _cuotas.Values.SelectMany(c => c)
                .Where(c => c.Vence >= hoy && c.Vence <= hoy.AddDays(7)).Sum(c => c.SaldoBs);
            return $"Próximos 7 días: Bs {proximas:N2} · Vencidas en Bs: 1–30 {Entre(1, 30):N2} · " +
                $"31–60 {Entre(31, 60):N2} · 61–90 {Entre(61, 90):N2} · +90 {Entre(91, int.MaxValue):N2}";
        }
    }

    public override void Recargar()
    {
        base.Recargar();
        CalcularVencimientos();
    }

    private void CalcularVencimientos()
    {
        _cuotas = _servicio.CuotasDeCuentas(Items);
        foreach (var cuenta in Items)
            cuenta.ProximoVencimiento = _cuotas[cuenta.Id].FirstOrDefault(c => c.SaldoBs > 0m)?.Vence;
        ItemsView.Refresh();
        OnPropertyChanged(nameof(ResumenDeuda));
        OnPropertyChanged(nameof(AntiguedadTexto));
    }

    protected override string ModuloPermiso => "CuentasPorCobrar";
    protected override bool PuedeEditar(CuentaPorCobrar item) => false;
    protected override bool PuedeEliminar(CuentaPorCobrar item) => false;
    protected override CuentaPorCobrar CrearNuevo() => throw new NotSupportedException("Las cuentas por cobrar nacen de una factura a crédito.");
    protected override CrudEditorViewModelBase<CuentaPorCobrar> CrearEditor(CuentaPorCobrar item) =>
        throw new NotSupportedException("Las cuentas por cobrar no se editan manualmente.");
    protected override CrudEditorViewModelBase CrearDetalle(CuentaPorCobrar item) =>
        new CuentaPorCobrarDetalleViewModel(item, _servicio, _dialogos, _sesion);

    protected override bool CoincideBusqueda(CuentaPorCobrar item, string texto) =>
        item.NumeroFactura.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.ClienteNombre.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.ClienteRif.Contains(texto, StringComparison.OrdinalIgnoreCase);

    protected override bool PasaFiltroExtra(CuentaPorCobrar item) => _filtroEstado switch
    {
        "Pendientes" => item.Estado == EstadoCuentaPorCobrar.Pendiente,
        "Vencidas" => item.EstaVencida,
        "Próximas (7 días)" => _cuotas.GetValueOrDefault(item.Id)?.Any(c => c.SaldoBs > 0m &&
            c.Vence >= DateTime.Today && c.Vence <= DateTime.Today.AddDays(7)) == true,
        "Cobradas" => item.Estado == EstadoCuentaPorCobrar.Cobrada,
        "Saldo a favor" => item.Estado == EstadoCuentaPorCobrar.SaldoAFavor,
        _ => true
    };

    private void RegistrarCobro()
    {
        if (SelectedItem is not { } cuenta)
            return;
        var editor = new CobroClienteEditorViewModel(cuenta, _servicio);
        if (!_dialogos.MostrarEditor(editor))
            return;
        try
        {
            var cobro = _servicio.RegistrarCobro(cuenta, editor.ObtenerResultado(), _sesion.UsuarioActual?.Id ?? 0);
            SeleccionarTrasRecargar(cobro.CuentaPorCobrarId);
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo registrar el cobro", ex.Message);
        }
    }
}
