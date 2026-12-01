using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class AplicarSaldoClienteEditorViewModel : CrudEditorViewModelBase
{
    private readonly CuentaPorCobrar _origen;
    private OpcionDestino? _destino;

    public AplicarSaldoClienteEditorViewModel(CuentaPorCobrar origen, IReadOnlyList<CuentaPorCobrar> destinos)
    {
        _origen = origen;
        Destinos = destinos.Select(c => new OpcionDestino(c.Id,
            $"Factura {c.NumeroFactura} · Bs {c.SaldoBs:N2}", c.SaldoBs)).ToList();
        _destino = Destinos.FirstOrDefault();
    }

    public sealed record OpcionDestino(int Id, string Texto, decimal Saldo);
    public override string Titulo => $"Aplicar saldo a favor · {_origen.NumeroFactura}";
    public override string TextoAccion => "Aplicar saldo";
    public override double AnchoEditor => Ancho.Estandar;
    public IReadOnlyList<OpcionDestino> Destinos { get; }
    public OpcionDestino? Destino
    {
        get => _destino;
        set { if (SetProperty(ref _destino, value)) OnPropertyChanged(nameof(DisponibleTexto)); }
    }
    private decimal Limite => Math.Min(-_origen.SaldoBs, Destino?.Saldo ?? 0m);
    public string DisponibleTexto => $"Máximo para esta factura: Bs {Limite:N2}";
    public string Monto { get; set; } = string.Empty;
    public decimal Importe => decimal.TryParse(Monto, out var monto) ? monto : 0m;

    protected override bool Validar(out string? error)
    {
        error = Destino is null ? "Seleccione una deuda del mismo cliente."
            : Importe <= 0m || Importe > Limite || CalculoFiscal.Redondear(Importe) != Importe
                ? "Indique un importe positivo con hasta dos decimales dentro del límite." : null;
        return error is null;
    }
}
