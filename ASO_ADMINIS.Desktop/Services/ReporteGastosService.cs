using System.Globalization;
using System.IO;
using System.Text;
using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>Una fila de Reportes · Gastos: un pago a proveedor o un gasto vario, en Bs.</summary>
public sealed record FilaGasto(
    DateTime Fecha,
    OrigenGasto Origen,
    string Categoria,
    string Beneficiario,
    string Documento,
    string Concepto,
    string Moneda,
    decimal Monto,
    decimal MontoBs,
    int DocumentoId,
    decimal? TasaBcv = null)
{
    public string FechaTexto => Fecha.ToString("dd/MM/yyyy");
    public string OrigenTexto => Origen switch
    {
        OrigenGasto.Proveedor => "Proveedor",
        OrigenGasto.GastoFijo => "Gasto fijo",
        _ => "Gasto vario"
    };
    public string TasaBcvTexto => TasaBcv?.ToString("N4") ?? "";
    public string MontoTexto => $"{Moneda} {Monto:N2}";
    public string MontoBsTexto => MontoBs.ToString("N2");
}

public enum OrigenGasto
{
    Proveedor,
    GastoVario,
    GastoFijo
}

/// <summary>
/// Reportes · Gastos: junta en una sola lista, y en Bs, lo que la empresa pagó.
///
/// - <b>Proveedores:</b> facturas pagadas, por su fecha de pago (como antes). Su moneda es la de
///   la cuenta de la que salió el pago (el asiento en Banco); si fue una cuenta en US$, se pasa a
///   Bs con la tasa BCV vigente ese día. Sin asiento (datos viejos) se toma como Bs.
/// - <b>Gastos varios:</b> los vigentes, con el <see cref="GastoVario.MontoBs"/> que se congeló
///   al registrarlos.
///
/// "Gasto" es dinero que salió, no una deuda: una factura todavía pendiente no entra.
/// </summary>
public sealed class ReporteGastosService(IFacturaProveedorDataSource facturas,
                                         IGastoVarioDataSource gastos,
                                         IMovimientoBancoDataSource movimientos,
                                         ICuentaBancariaDataSource cuentas,
                                         ITasaCambioDataSource tasas,
                                         ICrudDataSource<AbonoProveedor, int>? abonos = null)
{
    public const string CategoriaProveedores = "Compras a proveedores";

    public IReadOnlyList<FilaGasto> Filas(DateTime? desde, DateTime? hasta)
    {
        bool EnRango(DateTime fecha) =>
            (desde is not { } d || fecha.Date >= d.Date) && (hasta is not { } h || fecha.Date <= h.Date);

        var listaTasas = tasas.GetAll().ToList();
        var monedaCuenta = cuentas.GetAll().ToDictionary(c => c.Id, c => c.Moneda);
        var asientosProveedor = movimientos.GetAll()
            .Where(m => m.Origen == OrigenMovimiento.FacturaProveedor && m.OrigenId is not null
                        && m.Estado != EstadoMovimientoBanco.Anulado)
            .GroupBy(m => m.OrigenId!.Value)
            .ToDictionary(g => g.Key, g => g.First().CuentaId);

        var compras = facturas.GetAll().ToDictionary(f => f.Id);
        var pagos = abonos?.GetAll().ToList() ?? [];
        var conAbonos = pagos.Select(p => p.FacturaProveedorId).ToHashSet();
        var deProveedores = compras.Values
            .Where(f => !conAbonos.Contains(f.Id) && f.Estado == EstadoFacturaProveedor.Pagada && f.FechaPago is { } p && EnRango(p))
            .Select(f =>
            {
                var fecha = f.FechaPago!.Value;
                var enDolares = asientosProveedor.TryGetValue(f.Id, out var cuentaId)
                                && monedaCuenta.TryGetValue(cuentaId, out var moneda)
                                && GastoVario.MonedaCoincide(MonedaGasto.Usd, moneda);
                var montoBs = f.MontoPagoBs ?? (enDolares
                    ? CalculoFiscal.Redondear(f.Monto * GastosVariosService.TasaEn(listaTasas, fecha))
                    : f.Monto);

                return new FilaGasto(fecha, OrigenGasto.Proveedor, CategoriaProveedores, f.ProveedorNombre,
                                     f.NumeroDocumento, f.Descripcion,
                                     f.MonedaPago ?? (enDolares ? "US$" : "Bs"), f.Monto, montoBs, f.Id, f.TasaBcvPago);
            });

        var deAbonos = pagos.Where(p => p.Vigente && EnRango(p.Fecha) && compras.ContainsKey(p.FacturaProveedorId))
            .Select(p =>
            {
                var f = compras[p.FacturaProveedorId];
                return new FilaGasto(p.Fecha, OrigenGasto.Proveedor, CategoriaProveedores, f.ProveedorNombre,
                    f.NumeroDocumento, $"{p.Numero} · {f.Descripcion}", GastoVario.TextoDe(p.MonedaPago),
                    p.MontoPago, p.MontoBs, f.Id, p.TasaBcv);
            });

        var varios = gastos.GetAll()
            .Where(g => g.Vigente && EnRango(g.Fecha))
            .Select(g => new FilaGasto(g.Fecha,
                g.ConceptoGastoFijoId.HasValue ? OrigenGasto.GastoFijo : OrigenGasto.GastoVario,
                g.Categoria, g.Beneficiario, g.Numero, g.Concepto, g.MonedaTexto, g.Monto, g.MontoBs, g.Id,
                g.TasaBcvPago ?? (g.Moneda == MonedaGasto.Usd && g.TasaCambio > 0 ? g.TasaCambio : null)));

        return [.. deProveedores.Concat(deAbonos).Concat(varios).OrderBy(f => f.Fecha)];
    }

    public static void ExportarCsv(IReadOnlyList<FilaGasto> filas, string ruta)
    {
        var cultura = CultureInfo.GetCultureInfo("es-VE");
        string Texto(string valor) => "\"" + valor.Replace("\"", "\"\"") + "\"";
        string Monto(decimal valor) => valor.ToString("0.00", cultura);
        using var archivo = new StreamWriter(ruta, false, new UTF8Encoding(true));
        archivo.WriteLine("Fecha;Origen;Categoría;Beneficiario;Documento;Concepto;Moneda;Monto;Tasa BCV (Bs/US$);Equivalente Bs");
        foreach (var fila in filas)
        {
            archivo.WriteLine(string.Join(";", fila.FechaTexto, Texto(fila.OrigenTexto), Texto(fila.Categoria),
                Texto(fila.Beneficiario), Texto(fila.Documento), Texto(fila.Concepto), Texto(fila.Moneda),
                Monto(fila.Monto), fila.TasaBcv?.ToString("0.0000", cultura) ?? "", Monto(fila.MontoBs)));
        }
        archivo.WriteLine("TOTAL;;;;;;;;;" + Monto(filas.Sum(f => f.MontoBs)));
    }
}
