using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class OrdenesCasheaViewModel : CrudEditorViewModelBase
{
    private readonly VentasService _ventas;
    private readonly int _usuarioId;
    private readonly IServicioDialogo _dialogos;
    private OrdenCashea? _seleccionada;
    private bool _confirmacion;

    internal OrdenesCasheaViewModel(VentasService ventas, int usuarioId, int? facturaId, IServicioDialogo dialogos)
    {
        _ventas = ventas;
        _usuarioId = usuarioId;
        _dialogos = dialogos;
        Ordenes = ventas.OrdenesCasheaPendientes();
        Seleccionada = Ordenes.FirstOrDefault(o => facturaId.HasValue && o.FacturaId == facturaId)
            ?? Ordenes.FirstOrDefault();
    }

    public override string Titulo => "Órdenes Cashea";
    public override double AnchoEditor => Ancho.Estandar;
    public override string TextoAccion => Seleccionada?.Estado switch
    {
        EstadoOrdenCashea.InicialConfirmada => "Emitir factura",
        EstadoOrdenCashea.EmisionPorRevisar => "Habilitar reintento",
        _ => "Confirmar vínculo"
    };

    public IReadOnlyList<OrdenCashea> Ordenes { get; }
    public OrdenCashea? Seleccionada
    {
        get => _seleccionada;
        set
        {
            if (!SetProperty(ref _seleccionada, value))
                return;
            Confirmacion = false;
            foreach (var nombre in new[] { nameof(TextoAccion), nameof(PideClave), nameof(PideConfirmacion),
                     nameof(EnRevision), nameof(ParaVincular) })
                OnPropertyChanged(nombre);
        }
    }

    public bool EnRevision => Seleccionada?.Estado == EstadoOrdenCashea.EmisionPorRevisar;
    public bool ParaVincular => Seleccionada?.Estado == EstadoOrdenCashea.FacturaPorVincular;
    public bool PideConfirmacion => EnRevision && _ventas.PuedeRevisarCashea;
    public bool Confirmacion { get => _confirmacion; set => SetProperty(ref _confirmacion, value); }
    public bool PideClave => Seleccionada is { } orden && _ventas.OrdenCasheaRequiereClave(orden);
    public Func<string>? TomarClave { get; set; }
    internal Venta? Emitida { get; private set; }

    protected override bool Validar(out string? error)
    {
        if (Seleccionada is not { } orden)
        {
            error = "No hay órdenes Cashea pendientes.";
            return false;
        }
        if (PideConfirmacion && !Confirmacion)
        {
            error = "Marque la confirmación después de hacer la verificación.";
            return false;
        }

        error = null;
        try
        {
            switch (orden.Estado)
            {
                case EstadoOrdenCashea.InicialConfirmada:
                    Emitida = _ventas.EmitirOrdenCashea(orden.Numero, _usuarioId, clave: TomarClave?.Invoke() ?? "");
                    break;
                case EstadoOrdenCashea.EmisionPorRevisar:
                    _ventas.RevisarEmisionCashea(orden.Id);
                    break;
                case EstadoOrdenCashea.FacturaPorVincular:
                    if (!_dialogos.MostrarEditor(new ConfirmacionVinculoCasheaViewModel(orden.Numero, orden.NumeroFiscal)))
                        return false;
                    _ventas.ConfirmarVinculoCashea(orden.Id);
                    break;
            }
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

public sealed class ConfirmacionVinculoCasheaViewModel(string orden, string numeroFiscal) : CrudEditorViewModelBase
{
    public override string Titulo => "Confirmar vínculo Cashea";
    public override string TextoAccion => "Aceptar";
    public string Orden { get; } = orden;
    public string NumeroFiscal { get; } = numeroFiscal;

    protected override bool Validar(out string? error)
    {
        error = null;
        return true;
    }
}
