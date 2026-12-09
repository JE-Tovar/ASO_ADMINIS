using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class AccionVentaEditorViewModel : CrudEditorViewModelBase
{
    private readonly Venta _borrador;
    private readonly VentasService _servicio;
    public bool EsDescuento { get; }
    public bool EsCreditoOCortesia => !EsDescuento;
    public override string Titulo => EsDescuento ? "Aplicar descuentos" : "Crédito y cortesías";
    public override string TextoAccion => "Aplicar";
    public override double AnchoEditor => Ancho.Estandar;

    public AccionVentaEditorViewModel(Venta borrador, VentasService servicio, bool descuentos)
    {
        _borrador = borrador;
        _servicio = servicio;
        EsDescuento = descuentos;
        _accion = borrador.Lineas.Any(l => l.EsCortesia) ? "Cortesía" : "Crédito";
        General = borrador.DescuentoGeneralPorcentaje.ToString("0.##");
        Motivo = borrador.MotivoCortesia;
        PrimeraCuota = borrador.FechaPrimeraCuota ?? DateTime.Today.AddDays(30);
        Cuotas = borrador.NumeroCuotas.ToString();
        Frecuencia = Frecuencias.Single(f => f.Valor == borrador.FrecuenciaCuotas);
        Filas = [.. borrador.Lineas.Select(l => new AjusteRenglon(l))];
    }

    public IReadOnlyList<string> Acciones { get; } = ["Crédito", "Cortesía", "Volver a contado"];
    private string _accion;
    public string Accion
    {
        get => _accion;
        set
        {
            if (!SetProperty(ref _accion, value))
                return;
            foreach (var propiedad in new[] { nameof(EsCredito), nameof(EsCortesia), nameof(PuedeConvertir), nameof(MuestraClave) })
                OnPropertyChanged(propiedad);
        }
    }

    public bool EsCredito => EsCreditoOCortesia && Accion == "Crédito";
    public bool EsCortesia => EsCreditoOCortesia && Accion == "Cortesía";
    public bool PuedeConvertir => EsCortesia && !_borrador.EsOrdenEntrega;
    public bool MuestraClave => EsDescuento || EsCredito || EsCortesia;
    public bool ConvertirAOrden { get; set; }
    public bool Todos { get; set; }
    public string Motivo { get; set; }
    public string General { get; set; }
    public string Cuotas { get; set; }
    public DateTime? PrimeraCuota { get; set; }
    public sealed record OpcionFrecuencia(FrecuenciaCuotas Valor, string Texto);
    public IReadOnlyList<OpcionFrecuencia> Frecuencias { get; } =
        [new(FrecuenciaCuotas.Mensual, "Mensual"), new(FrecuenciaCuotas.Semanal, "Semanal"),
         new(FrecuenciaCuotas.Quincenal, "Cada 15 días")];
    public OpcionFrecuencia Frecuencia { get; set; }
    public IReadOnlyList<AjusteRenglon> Filas { get; }
    internal Func<string>? TomarClave { get; set; }
    public Venta? Resultado { get; private set; }

    protected override bool Validar(out string? error)
    {
        var propuesta = _borrador.Clonar();
        AccionProtegidaVenta? protegida = null;
        if (EsDescuento)
        {
            propuesta.DescuentoGeneralPorcentaje = VentaEditorViewModel.LeerDescuento(General);
            for (var i = 0; i < Filas.Count; i++)
                propuesta.Lineas[i].DescuentoPorcentaje = propuesta.Lineas[i].EsCortesia
                    ? 0m : VentaEditorViewModel.LeerDescuento(Filas[i].Descuento);
            static bool Valido(decimal p) => p is >= 0m and <= 100m && decimal.Round(p, 2) == p;
            if (!Valido(propuesta.DescuentoGeneralPorcentaje) || propuesta.Lineas.Any(l => !Valido(l.DescuentoPorcentaje)))
            {
                error = "Indique porcentajes entre 0 y 100 con hasta dos decimales.";
                return false;
            }
            if (propuesta.DescuentoGeneralPorcentaje > 0m || propuesta.Lineas.Any(l => l.DescuentoPorcentaje > 0m))
                protegida = AccionProtegidaVenta.Descuento;
            else
                propuesta.Aprobaciones.Remove(AccionProtegidaVenta.Descuento);
        }
        else if (EsCredito)
        {
            if (propuesta.EsCortesiaCompleta || propuesta.Pagos.Any(p => p.Metodo == MetodoPago.Cashea))
            {
                error = "El crédito comercial requiere un saldo por cobrar y un cobro sin Cashea.";
                return false;
            }
            if (PrimeraCuota is not { } primera || !int.TryParse(Cuotas, out var cuotas) || Frecuencia is null)
            {
                error = "Indique la primera fecha, la cantidad de cuotas y su frecuencia.";
                return false;
            }
            propuesta.CondicionPago = CondicionVenta.Credito;
            propuesta.NumeroCuotas = cuotas;
            propuesta.FechaPrimeraCuota = primera.Date;
            propuesta.FechaVencimientoCredito = primera.Date;
            propuesta.FrecuenciaCuotas = Frecuencia.Valor;
            _servicio.Preparar(propuesta);
            if (!PlanCuotasCredito.Validar(cuotas, CalculoFiscal.Pendiente(propuesta), Frecuencia.Valor,
                    primera, propuesta.Fecha, out _, out error))
                return false;
            protegida = AccionProtegidaVenta.Credito;
        }
        else if (EsCortesia)
        {
            for (var i = 0; i < Filas.Count; i++)
            {
                var linea = propuesta.Lineas[i];
                linea.EsCortesia = Todos || Filas[i].Cortesia;
                if (linea.EsCortesia)
                    linea.DescuentoPorcentaje = 0m;
            }
            if (propuesta.Lineas.Any(l => l.EsCortesia))
            {
                if (PuedeConvertir && !ConvertirAOrden)
                {
                    error = "Confirme el cambio a orden de entrega para aplicar la cortesía.";
                    return false;
                }
                if (Motivo.Trim().Length is 0 or > 300)
                {
                    error = "Indique un motivo de hasta 300 caracteres.";
                    return false;
                }
                propuesta.Tipo = TipoDocumentoVenta.OrdenEntrega;
                propuesta.MotivoCortesia = Motivo.Trim();
                if (propuesta.EsCortesiaCompleta)
                {
                    propuesta.Pagos.Clear();
                    propuesta.CondicionPago = CondicionVenta.Contado;
                    propuesta.DescuentoGeneralPorcentaje = 0m;
                    propuesta.Aprobaciones.Remove(AccionProtegidaVenta.Credito);
                    propuesta.Aprobaciones.Remove(AccionProtegidaVenta.Descuento);
                }
                protegida = AccionProtegidaVenta.Cortesia;
            }
            else
            {
                propuesta.MotivoCortesia = string.Empty;
                propuesta.Aprobaciones.Remove(AccionProtegidaVenta.Cortesia);
            }
        }
        else
        {
            propuesta.CondicionPago = CondicionVenta.Contado;
            propuesta.Aprobaciones.Remove(AccionProtegidaVenta.Credito);
        }

        try
        {
            if (protegida is { } accion)
                propuesta.Aprobaciones[accion] = _servicio.AutorizarAccion(propuesta, accion, TomarClave?.Invoke() ?? string.Empty);
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
        Resultado = propuesta;
        error = null;
        return true;
    }

    public sealed class AjusteRenglon(VentaLinea linea)
    {
        public string Articulo { get; } = $"{linea.DescripcionConReceta} · {linea.CantidadTexto}";
        public string Descuento { get; set; } = linea.DescuentoPorcentaje.ToString("0.##");
        public bool Cortesia { get; set; } = linea.EsCortesia;
        public bool AdmiteDescuento { get; } = !linea.EsCortesia;
    }
}
