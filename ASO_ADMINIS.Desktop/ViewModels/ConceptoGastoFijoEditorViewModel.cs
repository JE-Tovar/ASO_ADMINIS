using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class ConceptoGastoFijoEditorViewModel : CrudEditorViewModelBase<ConceptoGastoFijo>
{
    public ConceptoGastoFijoEditorViewModel(IReadOnlyList<ConceptoGastoFijo> conceptos)
    {
        Conceptos = [new ConceptoGastoFijo { Nombre = "Nuevo concepto" }, .. conceptos];
        Seleccionado = Conceptos[0];
    }

    public override string Titulo => "Gestionar conceptos de gastos fijos";
    public override double AnchoEditor => Ancho.Estandar;
    public IReadOnlyList<ConceptoGastoFijo> Conceptos { get; }

    private ConceptoGastoFijo? _seleccionado;
    public ConceptoGastoFijo? Seleccionado
    {
        get => _seleccionado;
        set
        {
            if (!SetProperty(ref _seleccionado, value))
                return;
            Borrador = value is { Id: > 0 } ? value.Clonar() : new ConceptoGastoFijo();
            OnPropertyChanged(nameof(Borrador));
        }
    }

    public ConceptoGastoFijo Borrador { get; private set; } = new();

    protected override bool Validar(out string? error)
    {
        error = string.IsNullOrWhiteSpace(Borrador.Nombre) || string.IsNullOrWhiteSpace(Borrador.Categoria)
            ? "Indique el nombre y la categoría." : null;
        return error is null;
    }

    public override ConceptoGastoFijo ObtenerResultado()
    {
        var concepto = Borrador.Clonar();
        concepto.Nombre = concepto.Nombre.Trim();
        concepto.Categoria = concepto.Categoria.Trim();
        concepto.Beneficiario = concepto.Beneficiario.Trim();
        return concepto;
    }
}
