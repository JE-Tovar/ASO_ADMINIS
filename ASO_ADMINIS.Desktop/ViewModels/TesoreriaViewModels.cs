using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed record FilaIngresoPendiente(IReadOnlyList<FondoPendiente> Pagos, string Cuenta)
{
    public FondoPendiente Principal => Pagos[0];
    public bool EsPunto => Principal.Tipo == TipoIngresoTesoreria.LiquidacionPunto;
    public bool FaltaTurno => EsPunto && Principal.TurnoId is null;
    public DateTime Fecha => Principal.Fecha;
    public string TipoTexto => EsPunto && !FaltaTurno ? "Lote de punto de venta" : Principal.TipoTexto;
    public string Documento => EsPunto && !FaltaTurno ? Principal.TurnoTexto : Principal.Documento;
    public string Detalle => FaltaTurno ? "Turno por asignar" : EsPunto ? $"{Pagos.Count} pago(s) · {Cuenta}" : Principal.Detalle;
    public string Referencia => EsPunto && !FaltaTurno ? string.Empty : Principal.Referencia;
    public string MonedaTexto => Principal.MonedaTexto;
    public decimal Monto => Pagos.Sum(p => p.Monto);
}

public sealed class TesoreriaViewModel(TesoreriaService servicio, IServicioDialogo dialogos) : ViewModelBase
{
    private IReadOnlyList<EntregaPendiente> _entregas = [];
    public IReadOnlyList<EntregaPendiente> Entregas
    {
        get => _entregas;
        private set => SetProperty(ref _entregas, value);
    }

    private IReadOnlyList<FondoPendiente> _fondos = [];
    public IReadOnlyList<FondoPendiente> Fondos
    {
        get => _fondos;
        private set => SetProperty(ref _fondos, value);
    }

    private IReadOnlyList<FilaIngresoPendiente> _filasFondos = [];
    public IReadOnlyList<FilaIngresoPendiente> FilasFondos
    {
        get => _filasFondos;
        private set => SetProperty(ref _filasFondos, value);
    }

    private bool _incluirEntregasRegistradas;
    public bool IncluirEntregasRegistradas
    {
        get => _incluirEntregasRegistradas;
        set { if (SetProperty(ref _incluirEntregasRegistradas, value)) Entregas = servicio.Entregas(value); }
    }

    public ICommand RegistrarEntregaCommand => _registrarEntrega ??= new RelayCommand<EntregaPendiente>(RegistrarEntrega,
        e => servicio.PuedeRegistrar && e is { Entregado: null });
    private ICommand? _registrarEntrega;

    public ICommand RegistrarIngresoCommand => _registrarIngreso ??= new RelayCommand<FilaIngresoPendiente>(RegistrarIngreso,
        f => servicio.PuedeRegistrar && f is { FaltaTurno: false });
    private ICommand? _registrarIngreso;

    public ICommand AsignarTurnoCommand => _asignarTurno ??= new RelayCommand<FilaIngresoPendiente>(AsignarTurno,
        f => servicio.PuedeRegistrar && f is { FaltaTurno: true });
    private ICommand? _asignarTurno;

    public void Recargar()
    {
        Entregas = servicio.Entregas(IncluirEntregasRegistradas);
        Fondos = servicio.FondosPendientes();
        var cuentas = servicio.CuentasActivas().ToDictionary(c => c.Id, c => c.Nombre);
        var lotes = Fondos.Where(f => f.Tipo == TipoIngresoTesoreria.LiquidacionPunto && f.TurnoId.HasValue)
            .GroupBy(f => (f.TurnoId, f.CuentaId, f.Moneda))
            .Select(g => new FilaIngresoPendiente(g.ToList(), g.Key.CuentaId is { } id
                ? cuentas.GetValueOrDefault(id, $"Cuenta Nº {id}") : "Cuenta por indicar"));
        FilasFondos = [.. lotes.Concat(Fondos.Where(f => f.Tipo != TipoIngresoTesoreria.LiquidacionPunto || f.TurnoId is null)
            .Select(f => new FilaIngresoPendiente([f], string.Empty))).OrderByDescending(f => f.Fecha)];
    }

    private void RegistrarEntrega(EntregaPendiente? pendiente)
    {
        if (pendiente is null)
            return;
        var editor = new EntregaEfectivoEditorViewModel(pendiente);
        if (dialogos.MostrarEditor(editor))
            Ejecutar(() => servicio.RegistrarEntrega(pendiente.TurnoId, pendiente.Moneda, editor.MontoValor));
    }

    private void RegistrarIngreso(FilaIngresoPendiente? fila)
    {
        if (fila is not { FaltaTurno: false })
            return;
        var fondo = fila.Principal;
        var editor = new IngresoTesoreriaEditorViewModel(fondo, Fondos, servicio.CuentasActivas());
        if (dialogos.MostrarEditor(editor))
            Ejecutar(() => servicio.RegistrarIngreso(fondo.Tipo, editor.Datos, editor.ComisionValor,
                editor.Aplicaciones(), editor.VincularExistente));
    }

    private void AsignarTurno(FilaIngresoPendiente? fila)
    {
        if (fila is not { FaltaTurno: true })
            return;
        var fondo = fila.Principal;
        var editor = new AsignarTurnoPuntoEditorViewModel(fondo, servicio.TurnosCompatibles(fondo));
        if (dialogos.MostrarEditor(editor))
            Ejecutar(() => servicio.AsignarTurnoPunto(fondo.Origen, fondo.OrigenId, editor.Turno!.Id));
    }

    private void Ejecutar(Action accion)
    {
        try { accion(); }
        catch (InvalidOperationException ex) { dialogos.Informar("No se pudo registrar la operación", ex.Message); }
        Recargar();
    }
}

public sealed class AsignarTurnoPuntoEditorViewModel(FondoPendiente fondo, IReadOnlyList<Turno> turnos) : CrudEditorViewModelBase
{
    public override string Titulo => "Asignar turno al pago";
    public override string TextoAccion => "Asignar turno";
    public string Descripcion => $"{fondo.Documento} · {fondo.Fecha:d} · {fondo.MonedaTexto} {fondo.Monto:N2}. " +
        "Seleccione el turno que corresponde al comprobante.";
    public IReadOnlyList<TurnoOpcion> Turnos { get; } = [.. turnos.Select(t => new TurnoOpcion(t.Id,
        $"Nº {t.Id} · {t.CajaCodigo} · {t.AperturaTexto} · {t.UsuarioNombre}"))];
    public TurnoOpcion? Turno { get; set; }
    public bool SinTurnos => Turnos.Count == 0;

    protected override bool Validar(out string? error)
    {
        error = Turno is null ? "Seleccione el turno del pago." : null;
        return error is null;
    }

    public sealed record TurnoOpcion(int Id, string Etiqueta);
}

public sealed class EntregaEfectivoEditorViewModel(EntregaPendiente entrega) : CrudEditorViewModelBase
{
    public override string Titulo => $"Registrar entrega · {entrega.Caja}";
    public override string TextoAccion => "Registrar entrega";
    public string Descripcion => $"Turno Nº {entrega.TurnoId} · {entrega.Cajero} · {entrega.Fecha:g}\n" +
        $"Contado {entrega.MonedaTexto} {entrega.Contado:N2} · Diferencia de arqueo {entrega.Diferencia:N2}";

    private string _monto = string.Empty;
    public string Monto
    {
        get => _monto;
        set { if (SetProperty(ref _monto, value)) OnPropertyChanged(nameof(FondoTexto)); }
    }

    public decimal MontoValor => decimal.TryParse(Monto, out var valor) ? valor : 0m;
    public string FondoTexto => MontoValido ? $"{entrega.MonedaTexto} {entrega.Contado - MontoValor:N2}" : "—";
    private bool MontoValido => decimal.TryParse(Monto, out var valor) && TesoreriaService.EsMonto(valor) && valor <= entrega.Contado;

    protected override bool Validar(out string? error)
    {
        error = MontoValido ? null : "Escriba cuánto recibió para depositar. Use cero si se retuvo todo como fondo.";
        return error is null;
    }
}

public sealed class AplicacionIngresoEditorViewModel(FondoPendiente fondo, bool incluir, bool editable) : ViewModelBase
{
    public FondoPendiente Fondo { get; } = fondo;
    public bool EsEditable { get; } = editable;
    private bool _incluida = incluir;
    public bool Incluida { get => _incluida; set => SetProperty(ref _incluida, value); }

    private string _monto = fondo.Monto.ToString("0.00");
    public string Monto { get => _monto; set => SetProperty(ref _monto, value); }
    public decimal MontoValor => decimal.TryParse(Monto, out var valor) ? valor : 0m;
    public bool MontoValido => TesoreriaService.EsMonto(MontoValor) && MontoValor > 0 && MontoValor <= Fondo.Monto;
}

public sealed class IngresoTesoreriaEditorViewModel : CrudEditorViewModelBase
{
    private readonly FondoPendiente _fondo;
    private readonly IReadOnlyList<AplicacionIngresoEditorViewModel> _aplicaciones;

    public IngresoTesoreriaEditorViewModel(FondoPendiente fondo, IEnumerable<FondoPendiente> fondos,
        IEnumerable<CuentaBancaria> cuentas)
    {
        _fondo = fondo;
        Cuentas = cuentas.Where(c => TesoreriaService.CoincideMoneda(fondo.Moneda, c.Moneda) &&
            (fondo.CuentaId is null || fondo.CuentaId == c.Id)).ToList();
        _cuenta = Cuentas.Count == 1 ? Cuentas[0] : null;
        var compatibles = EsDirecto ? [fondo] : fondos.Where(f => f.Tipo == fondo.Tipo && f.Moneda == fondo.Moneda &&
            (!EsPunto || (fondo.TurnoId is not null && f.TurnoId == fondo.TurnoId &&
                (fondo.CuentaId is null || f.CuentaId is null || f.CuentaId == fondo.CuentaId)))).ToArray();
        _aplicaciones = compatibles.Select(f => new AplicacionIngresoEditorViewModel(f,
            EsPunto ? fondo.CuentaId is not null && f.CuentaId == fondo.CuentaId : f == fondo, EsDeposito)).ToList();
        foreach (var fila in _aplicaciones)
            fila.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Totales));
        _referencia = EsDirecto ? fondo.Referencia : string.Empty;
    }

    public override string Titulo => TesoreriaService.TextoDe(_fondo.Tipo);
    public override double AnchoEditor => EsDirecto ? Ancho.Estandar : Ancho.Amplio;
    public override string TextoAccion => VincularExistente ? "Vincular entrada" : "Registrar entrada";
    public bool EsDeposito => _fondo.Tipo == TipoIngresoTesoreria.Deposito;
    public bool EsPunto => _fondo.Tipo == TipoIngresoTesoreria.LiquidacionPunto;
    public bool EsDirecto => _fondo.Tipo == TipoIngresoTesoreria.AbonoDirecto;
    public bool EsLote => !EsDirecto;
    public string Origen => $"{_fondo.Documento} · {_fondo.Detalle}";
    public string Ayuda => EsDeposito
        ? "Seleccione las entregas incluidas en el depósito y el importe que aplica a cada turno."
        : EsPunto ? $"{_fondo.TurnoTexto}. Seleccione los pagos incluidos en el abono e indique la comisión descontada."
                  : "Verifique este abono y su referencia en la cuenta de destino.";
    public IReadOnlyList<CuentaBancaria> Cuentas { get; }
    public IReadOnlyList<AplicacionIngresoEditorViewModel> Filas => [.. _aplicaciones.Where(p =>
        p.Fondo.CuentaId is null || p.Fondo.CuentaId == Cuenta?.Id)];

    private CuentaBancaria? _cuenta;
    public CuentaBancaria? Cuenta
    {
        get => _cuenta;
        set
        {
            if (!SetProperty(ref _cuenta, value)) return;
            foreach (var fila in _aplicaciones.Where(f => f.Fondo.CuentaId is { } id && id != value?.Id))
                fila.Incluida = false;
            OnPropertyChanged(nameof(Filas));
            OnPropertyChanged(nameof(Totales));
        }
    }

    public DateTime? Fecha { get; set; } = DateTime.Today;

    private string _referencia;
    public string Referencia { get => _referencia; set => SetProperty(ref _referencia, value); }

    private bool _vincularExistente;
    public bool VincularExistente
    {
        get => _vincularExistente;
        set { if (SetProperty(ref _vincularExistente, value)) OnPropertyChanged(nameof(TextoAccion)); }
    }

    private string _comision = string.Empty;
    public string Comision
    {
        get => _comision;
        set { if (SetProperty(ref _comision, value)) OnPropertyChanged(nameof(Totales)); }
    }

    public decimal ComisionValor => EsPunto && Montos.Leer(Comision, out var valor) ? valor : 0m;
    private IEnumerable<AplicacionIngresoEditorViewModel> Seleccion => Filas.Where(p => p.Incluida);
    private decimal Bruto => Seleccion.Sum(f => f.MontoValor);
    public string Totales => EsPunto
        ? $"Bruto {_fondo.MonedaTexto} {Bruto:N2} · Neto {_fondo.MonedaTexto} {Bruto - ComisionValor:N2}"
        : $"Entrada {_fondo.MonedaTexto} {Bruto:N2}";

    public AsientoBanco Datos => new(Cuenta!.Id, Fecha!.Value, Referencia.Trim());
    public IReadOnlyList<AplicacionIngresoTesoreria> Aplicaciones() => [.. Seleccion.Select(f => new AplicacionIngresoTesoreria
        { Origen = f.Fondo.Origen, OrigenId = f.Fondo.OrigenId, Monto = f.MontoValor })];

    protected override bool Validar(out string? error)
    {
        error = Cuenta is null ? "Seleccione una cuenta activa compatible."
            : Fecha is null || Fecha.Value.Date > DateTime.Today || Seleccion.Any(f => f.Fondo.Fecha.Date > Fecha.Value.Date)
                ? "Indique una fecha de abono válida para los fondos seleccionados."
            : Referencia.Trim().Length is 0 or > 60 ? "Indique la referencia del abono o comprobante."
            : !Seleccion.Any() || Seleccion.Any(f => !f.MontoValido) ? "Seleccione los fondos e indique los importes aplicados."
            : EsPunto && (!Montos.Leer(Comision, out _) || !TesoreriaService.EsMonto(ComisionValor) || ComisionValor >= Bruto)
                ? "La comisión debe ser menor que el monto bruto y tener hasta dos decimales."
            : null;
        return error is null;
    }
}

public sealed class DetalleIngresoTesoreriaViewModel(string contenido) : CrudEditorViewModelBase
{
    public override string Titulo => "Origen de la entrada";
    public override string TextoAccion => "Cerrar";
    public override double AnchoEditor => Ancho.Estandar;
    public override bool MuestraCancelar => false;
    public string Contenido { get; } = contenido;
    protected override bool Validar(out string? error) { error = null; return true; }
}
