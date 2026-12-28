using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record AmbitoRegistroVentas(bool TodasLasCajas, int? CajaId);

public sealed record FiltroRegistroVentas(AmbitoRegistroVentas Ambito, string Seleccion, string Busqueda, DateTime Hoy);

public sealed record PaginaRegistroVentas(IReadOnlyList<Venta> Documentos, int Total, int Numero)
{
    public const int Tamano = 50;
    public int Ultima => UltimaPagina(Total);
    internal static int UltimaPagina(int total) => total == 0 ? 1 : (total - 1) / Tamano + 1;
}

public sealed record ResumenRegistroVentas(decimal TotalMes, int FacturasMes, int OrdenesMes,
    int Pendientes, bool HayContingencias, bool PlazoProximo);

internal static class ConsultaRegistroVentas
{
    private static IQueryable<Venta> DeCajas(IQueryable<Venta> ventas, AmbitoRegistroVentas ambito) =>
        ambito.TodasLasCajas ? ventas :
        ambito.CajaId is { } cajaId ? ventas.Where(v => v.CajaId == cajaId) : ventas.Where(_ => false);

    internal static IQueryable<Venta> Filtrar(IQueryable<Venta> ventas, FiltroRegistroVentas filtro)
    {
        var visibles = DeCajas(ventas, filtro.Ambito);
        var hoy = filtro.Hoy.Date;
        var manana = hoy.AddDays(1);
        visibles = filtro.Seleccion switch
        {
            "Hoy" => visibles.Where(v => v.Fecha >= hoy && v.Fecha < manana),
            "Facturas" => visibles.Where(v => v.Tipo == TipoDocumentoVenta.Factura && !v.EsHistorico),
            "Órdenes de entrega" => visibles.Where(v => v.Tipo == TipoDocumentoVenta.OrdenEntrega),
            "Notas de crédito" => visibles.Where(v => v.Tipo == TipoDocumentoVenta.NotaCredito),
            "Notas de débito" => visibles.Where(v => v.Tipo == TipoDocumentoVenta.NotaDebito),
            "Por transmitir" => visibles.Where(v => v.Estado == EstadoVenta.PendienteTransmitir),
            "Histórico" => visibles.Where(v => v.EsHistorico),
            _ => visibles
        };

        var termino = filtro.Busqueda.Trim().ToUpperInvariant();
        if (termino.Length == 0)
            return visibles;

        var metodos = Enum.GetValues<MetodoPago>()
            .Where(m => Venta.TextoDe(m).Contains(termino, StringComparison.OrdinalIgnoreCase)).ToArray();
        var buscarMixto = "MIXTO: ".Contains(termino, StringComparison.Ordinal);
        var buscarSinPago = "NO INDICADO".Contains(termino, StringComparison.Ordinal);
        var buscarGuion = termino == "—";

        return visibles.Where(v =>
            v.Numero.ToUpper().Contains(termino) ||
            v.NumeroFiscal.ToUpper().Contains(termino) ||
            v.NumeroControl.ToUpper().Contains(termino) ||
            v.ClienteRif.ToUpper().Contains(termino) ||
            v.ClienteNombre.ToUpper().Contains(termino) ||
            v.Lineas.Any(l => l.Descripcion.ToUpper().Contains(termino) || l.Codigo.ToUpper().Contains(termino)) ||
            v.Pagos.Any(p => metodos.Contains(p.Metodo)) ||
            (buscarMixto && v.Pagos.Count > 1) ||
            (!v.Pagos.Any() && ((buscarSinPago &&
                (v.Tipo == TipoDocumentoVenta.Factura || v.Tipo == TipoDocumentoVenta.OrdenEntrega)) ||
                (buscarGuion && v.Tipo != TipoDocumentoVenta.Factura && v.Tipo != TipoDocumentoVenta.OrdenEntrega))));
    }

    internal static PaginaRegistroVentas Paginar(IQueryable<Venta> filtradas, int numero, int? documento)
    {
        var total = filtradas.Count();
        if (total == 0)
            return new([], 0, 1);

        if (documento is { } id)
        {
            var posicion = filtradas.Where(v => v.Id == id).Select(v => new { v.Fecha, v.Id }).SingleOrDefault();
            if (posicion is not null)
            {
                var anteriores = filtradas.Count(v => v.Fecha > posicion.Fecha ||
                    v.Fecha == posicion.Fecha && v.Id > posicion.Id);
                numero = anteriores / PaginaRegistroVentas.Tamano + 1;
            }
        }

        numero = Math.Clamp(numero, 1, PaginaRegistroVentas.UltimaPagina(total));
        var pagina = OrdenarPagina(filtradas, numero).ToList();
        return new(pagina, total, numero);
    }

    internal static IQueryable<Venta> OrdenarPagina(IQueryable<Venta> filtradas, int numero) =>
        filtradas.OrderByDescending(v => v.Fecha).ThenByDescending(v => v.Id)
            .Skip((numero - 1) * PaginaRegistroVentas.Tamano).Take(PaginaRegistroVentas.Tamano);

    internal static IQueryable<Venta> DocumentosDelMes(IQueryable<Venta> visibles, DateTime hoy)
    {
        var inicio = new DateTime(hoy.Year, hoy.Month, 1);
        var fin = inicio.AddMonths(1);
        return visibles.Where(v => !v.EsHistorico && v.Estado != EstadoVenta.Anulada && v.Fecha >= inicio && v.Fecha < fin);
    }

    internal static IQueryable<decimal?> PagosDeOrdenesFacturadas(IQueryable<Venta> mes) =>
        mes.Where(v => v.Tipo == TipoDocumentoVenta.Factura && v.DocumentoAfectadoId.HasValue)
            .SelectMany(v => v.Pagos.Where(p => p.RegistradoEnOrdenEntrega))
            .Select(p => (decimal?)p.MontoBs);

    internal static ResumenRegistroVentas Resumir(IQueryable<Venta> ventas, AmbitoRegistroVentas ambito, DateTime hoy)
    {
        var visibles = DeCajas(ventas, ambito);
        var mes = DocumentosDelMes(visibles, hoy);
        var agregado = mes.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Sum(v => v.Tipo == TipoDocumentoVenta.NotaCredito ? -v.Total :
                v.Tipo == TipoDocumentoVenta.Factura && v.DocumentoAfectadoId.HasValue ? v.Total + v.Vuelto : v.Total),
            Facturas = g.Count(v => v.Tipo == TipoDocumentoVenta.Factura),
            Ordenes = g.Count(v => v.Tipo == TipoDocumentoVenta.OrdenEntrega)
        }).SingleOrDefault();

        // SQL Server no agrega una suma que contenga otra suma correlacionada.
        var pagosPrevios = agregado is null ? 0m : PagosDeOrdenesFacturadas(mes).Sum() ?? 0m;
        var pendientes = visibles.Where(v => v.Estado == EstadoVenta.PendienteTransmitir);
        var cantidadPendientes = pendientes.Count();
        var plazos = pendientes.Where(v => v.FinContingencia < hoy.Date)
            .Select(v => new { v.FinContingencia, v.FichaFiscalJson }).ToList();
        var vence = plazos.Any(p => VentasService.DiaLimiteReporteEnContingencia(
            new Venta { FinContingencia = p.FinContingencia, FichaFiscalJson = p.FichaFiscalJson }) is { } limite && limite <= hoy.Date);

        return new((agregado?.Total ?? 0m) - pagosPrevios, agregado?.Facturas ?? 0, agregado?.Ordenes ?? 0,
            cantidadPendientes, cantidadPendientes > 0 || visibles.Any(v => v.EnContingencia), vence);
    }
}
