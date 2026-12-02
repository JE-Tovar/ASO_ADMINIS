using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record CuotaCredito(string Concepto, DateTime Vence, decimal ImporteBs, decimal SaldoBs)
{
    public int DiasAtraso(DateTime fecha) => (fecha.Date - Vence.Date).Days;
}

public static class PlanCuotasCredito
{
    public static bool Validar(int numero, decimal saldo, FrecuenciaCuotas frecuencia,
        DateTime primera, DateTime emision, out DateTime ultima, out string? error)
    {
        ultima = primera.Date;
        error = null;
        if (numero is < 1 or > 120 || !Enum.IsDefined(frecuencia))
            error = "Indique entre 1 y 120 cuotas y una frecuencia válida.";
        else if (primera.Date < emision.Date)
            error = "La primera cuota no puede vencer antes de la factura.";
        else if (numero > 1 && saldo < numero * 0.01m)
            error = "El saldo financiado debe cubrir al menos un céntimo por cuota.";
        if (error is not null)
            return false;
        try { ultima = Vencimiento(primera, frecuencia, numero - 1); }
        catch (ArgumentOutOfRangeException)
        {
            error = "La fecha final de las cuotas queda fuera del calendario.";
            return false;
        }
        return true;
    }

    public static IReadOnlyList<CuotaCredito> Cuotas(CuentaPorCobrar cuenta,
        IEnumerable<MovimientoCuentaPorCobrar> movimientos)
    {
        var capital = CalculoFiscal.Redondear(cuenta.TotalFacturaBs - cuenta.PagoInicialBs);
        var numero = cuenta.NumeroCuotas > 1 ? cuenta.NumeroCuotas : 1;
        var primera = cuenta.FechaPrimeraCuota ?? cuenta.FechaVencimiento;
        var importeRegular = decimal.Truncate(capital * 100m / numero) / 100m;
        var obligaciones = new List<CuotaCredito>();
        for (var i = 0; i < numero && capital > 0m; i++)
        {
            var importe = i == numero - 1 ? capital - importeRegular * i : importeRegular;
            obligaciones.Add(new($"Cuota {i + 1}", Vencimiento(primera, cuenta.FrecuenciaCuotas, i), importe, importe));
        }
        var eventos = movimientos.ToList();
        var revertidos = eventos.Where(m => m.Tipo is TipoMovimientoCuentaPorCobrar.ReversionCargoManual or
            TipoMovimientoCuentaPorCobrar.DesvinculacionCargo).Select(m => m.CargoClienteId).ToHashSet();
        var vinculos = eventos.Where(m => m.Tipo == TipoMovimientoCuentaPorCobrar.VinculacionCargo &&
            m.DocumentoVentaId.HasValue && !revertidos.Contains(m.CargoClienteId)).ToDictionary(m => m.DocumentoVentaId!.Value);
        obligaciones.AddRange(eventos.Where(m => m.Tipo == TipoMovimientoCuentaPorCobrar.NotaDebito)
            .Select(m =>
            {
                var vinculo = m.DocumentoVentaId is { } id ? vinculos.GetValueOrDefault(id) : null;
                return new CuotaCredito(vinculo?.Descripcion ?? $"Nota de débito {m.DocumentoOrigen}",
                    vinculo?.VencimientoCargo ?? m.Fecha.Date, m.MontoBs, m.MontoBs);
            }));
        obligaciones.AddRange(eventos.Where(m => m.Tipo == TipoMovimientoCuentaPorCobrar.CargoManual && !revertidos.Contains(m.CargoClienteId))
            .Select(m => new CuotaCredito(m.Descripcion, m.VencimientoCargo ?? m.Fecha.Date, m.MontoBs, m.MontoBs)));

        var saldo = Math.Max(0m, cuenta.SaldoBs);
        var disponible = Math.Max(0m, obligaciones.Sum(c => c.ImporteBs) - saldo);
        return obligaciones.OrderBy(c => c.Vence).Select(c =>
        {
            var cubierto = Math.Min(disponible, c.ImporteBs);
            disponible -= cubierto;
            return c with { SaldoBs = c.ImporteBs - cubierto };
        }).ToList();
    }

    private static DateTime Vencimiento(DateTime primera, FrecuenciaCuotas frecuencia, int indice) => frecuencia switch
    {
        FrecuenciaCuotas.Semanal => primera.Date.AddDays(7 * indice),
        FrecuenciaCuotas.Quincenal => primera.Date.AddDays(15 * indice),
        _ => primera.Date.AddMonths(indice)
    };
}
