using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class CargoClienteEditorViewModel(IReadOnlyList<MovimientoCuentaPorCobrar> notas) : CrudEditorViewModelBase
{
    public override string Titulo => "Registrar interés o recargo";
    public override double AnchoEditor => Ancho.Estandar;
    public IReadOnlyList<CargoOpcion> Tipos { get; } = [new(TipoCargoCliente.Interes, "Interés"), new(TipoCargoCliente.Mora, "Recargo por mora")];
    public CargoOpcion? Tipo { get; set; }
    public DateTime? Fecha { get; set; } = DateTime.Today;
    public DateTime? Vencimiento { get; set; } = DateTime.Today;
    public string Concepto { get; set; } = string.Empty;
    public string Referencia { get; set; } = string.Empty;
    public IReadOnlyList<NotaOpcion> Notas { get; } = [new(null, 0m, "Sin nota de débito"), .. notas.Select(n =>
        new NotaOpcion(n.DocumentoVentaId, n.MontoBs, $"{n.DocumentoOrigen} · Bs {n.MontoBs:N2}"))];

    private NotaOpcion? _nota;
    public NotaOpcion? Nota
    {
        get => _nota;
        set
        {
            if (SetProperty(ref _nota, value) && value?.Id is not null)
                Monto = value.Monto.ToString("0.00");
        }
    }

    private string _monto = string.Empty;
    public string Monto { get => _monto; set => SetProperty(ref _monto, value); }
    public decimal MontoValor => decimal.TryParse(Monto, out var valor) ? valor : 0m;

    protected override bool Validar(out string? error)
    {
        error = Tipo is null || Fecha is null || Vencimiento is null || Fecha.Value.Date > DateTime.Today ||
            Vencimiento.Value.Date < Fecha.Value.Date || MontoValor <= 0 || !TesoreriaService.EsMonto(MontoValor) ||
            string.IsNullOrWhiteSpace(Concepto) || string.IsNullOrWhiteSpace(Referencia)
            ? "Indique tipo, importe, fecha, vencimiento, concepto y referencia del cargo." : null;
        return error is null;
    }

    public sealed record CargoOpcion(TipoCargoCliente Valor, string Texto);
    public sealed record NotaOpcion(int? Id, decimal Monto, string Texto);
}

public sealed class AplicacionIslrEditorViewModel(CuentaPorCobrar cuenta) : ViewModelBase
{
    public CuentaPorCobrar Cuenta { get; } = cuenta;
    private string _monto = string.Empty;
    public string Monto { get => _monto; set => SetProperty(ref _monto, value); }
    public decimal MontoValor => Montos.Leer(Monto, out var valor) && TesoreriaService.EsMonto(valor) ? valor : 0m;
    public bool EsValida => Montos.Leer(Monto, out var valor) && TesoreriaService.EsMonto(valor) && valor <= Cuenta.SaldoBs;
}

public sealed class RetencionIslrEditorViewModel : CrudEditorViewModelBase
{
    public RetencionIslrEditorViewModel(CuentaPorCobrar seleccionada, IReadOnlyList<CuentaPorCobrar> deudas)
    {
        ClienteTexto = seleccionada.ClienteTexto;
       AgenteRif = Rif.EsRifValido(seleccionada.ClienteRif) ? seleccionada.ClienteRif : string.Empty;
        Cuentas = [.. deudas.OrderByDescending(c => c.Id == seleccionada.Id).Select(c => new AplicacionIslrEditorViewModel(c))];
        foreach (var cuenta in Cuentas)
            cuenta.PropertyChanged += (_, _) => OnPropertyChanged(nameof(DistribucionTexto));
    }

    public override string Titulo => "Registrar comprobante de ISLR recibido";
    public override double AnchoEditor => Ancho.Amplio;
    public string ClienteTexto { get; }
    public IReadOnlyList<AplicacionIslrEditorViewModel> Cuentas { get; }
    public string AgenteRif { get; set; }
    public string Numero { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; } = DateTime.Today;
    private string _total = string.Empty;
    public string Total { get => _total; set { if (SetProperty(ref _total, value)) OnPropertyChanged(nameof(DistribucionTexto)); } }
    public decimal TotalValor => Montos.Leer(Total, out var valor) ? valor : 0m;
    private decimal Distribuido => Cuentas.Sum(c => c.MontoValor);
    public string DistribucionTexto => $"Distribuido Bs {Distribuido:N2} · Por distribuir Bs {TotalValor - Distribuido:N2}";
    public IReadOnlyList<AplicacionRetencionIslr> Aplicaciones() => [.. Cuentas.Where(c => c.MontoValor > 0).Select(c =>
        new AplicacionRetencionIslr { CuentaPorCobrarId = c.Cuenta.Id, MontoBs = c.MontoValor })];

    protected override bool Validar(out string? error)
    {
        error = !Rif.EsRifValido(AgenteRif) || string.IsNullOrWhiteSpace(Numero) || Fecha is null || Fecha.Value.Date > DateTime.Today
            ? "Indique el RIF del agente, el número y la fecha del comprobante."
            : TotalValor <= 0 || !TesoreriaService.EsMonto(TotalValor) || Distribuido != TotalValor || Cuentas.Any(c => !c.EsValida)
                ? "Distribuya el total del comprobante sin exceder el saldo de ninguna factura." : null;
        return error is null;
    }
}
