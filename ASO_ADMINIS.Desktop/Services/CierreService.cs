using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>
/// Cierre del día: el resumen diario que calcula el sistema (siempre existe) y, con una
/// máquina fiscal, los reportes X y Z.
///
/// El Z se pide a la máquina, se guarda con lo que dice el sistema al lado para poder ver si
/// cuadran, y se estampa su número en los documentos de esa caja que todavía no tenían Z — así
/// el libro de ventas puede consolidar las ventas a consumidor final por Z.
/// </summary>
public sealed class CierreService(IVentaDataSource ventas,
                                  ICierreZDataSource cierres,
                                  IEmisorFiscal emisor,
                                  ISesionActual sesion)
{
    public IEmisorFiscal Emisor => emisor;

    /// <summary>Totales del día por alícuota y medio de pago, netos de notas de crédito.</summary>
    public ResumenDiario ResumenDiario(DateTime dia, string? caja = null)
    {
        var docs = ventas.GetAll()
            .Where(v => v.Vigente && !v.EsHistorico && v.Fecha.Date == dia.Date)
            .Where(v => string.IsNullOrWhiteSpace(caja) || v.CajaCodigo == caja)
            .ToList();
        return Services.ResumenDiario.De(dia, docs);
    }

    public IReadOnlyList<CierreZ> Historial() =>
        [.. cierres.GetAll().OrderByDescending(c => c.Fecha)];

    public ResumenFiscal ReporteX(string caja)
    {
        if (!emisor.TieneReportesXZ)
            throw new InvalidOperationException("El emisor fiscal configurado no tiene reporte X (es una imprenta digital).");
        return emisor.ReporteX(caja);
    }

    internal IReadOnlyList<Venta> DocumentosParaZ(string caja, string serial, DateTime dia) =>
        ventas.GetAll()
            .Where(v => v.CajaCodigo == caja && v.NumeroZ is null && !v.EsHistorico && !v.EsOrdenEntrega
                        && v.Estado == EstadoVenta.Registrada
                        && (v.SerialEmisor == serial || v.SerialEmisor == "CONTINGENCIA")
                        && (v.FechaTransmision ?? v.Fecha).Date <= dia)
            .ToList();

    internal CierreZ RegistrarZ(string caja, string serial, ResumenFiscal z, IReadOnlyList<Venta> incluidos)
    {
        var nuevo = new CierreZ
        {
            NumeroZ = z.NumeroZ,
            CajaCodigo = caja,
            SerialEmisor = serial,
            Fecha = z.FechaHora,
            Documentos = z.Documentos,
            Exento = z.Exento,
            BaseGeneral = z.BaseGeneral,
            IvaGeneral = z.IvaGeneral,
            BaseReducida = z.BaseReducida,
            IvaReducida = z.IvaReducida,
            BaseAdicional = z.BaseAdicional,
            IvaAdicional = z.IvaAdicional,
            Igtf = z.Igtf,
            Total = z.Total,
            DocumentosSistema = incluidos.Count,
            TotalSistema = incluidos.Sum(v => v.Signo * v.Total),
            CreadoPorId = sesion.UsuarioActual?.Id ?? 0,
            CreadoPorNombre = sesion.UsuarioActual?.NombreCompleto ?? string.Empty
        };

        var cierre = cierres.Add(nuevo);
        if (incluidos.Count > 0)
            ventas.EstamparZ([.. incluidos.Select(v => v.Id)], z.NumeroZ);
        return cierre;
    }
}

/// <summary>Totales de un día (o de cualquier conjunto de documentos), netos de notas de crédito.</summary>
public sealed record ResumenDiario(
    DateTime Dia,
    int Facturas,
    int NotasCredito,
    int NotasDebito,
    decimal Exento,
    decimal BaseGeneral,
    decimal IvaGeneral,
    decimal BaseReducida,
    decimal IvaReducida,
    decimal BaseAdicional,
    decimal IvaAdicional,
    decimal Igtf,
    decimal Total,
    IReadOnlyList<(string Metodo, decimal MontoBs, decimal MontoDivisa)> PorMetodo)
{
    public int OrdenesEntrega { get; init; }

    public static ResumenDiario De(DateTime dia, IReadOnlyList<Venta> docs)
    {
        decimal S(Func<Venta, decimal> f) => docs.Sum(v => v.Signo * f(v));

        var porMetodo = docs.SelectMany(v => v.Pagos)
            .GroupBy(p => p.MetodoTexto)
            .Select(g => (g.Key, g.Sum(p => p.MontoBs), g.Sum(p => p.MontoDivisa)))
            .OrderByDescending(x => x.Item2)
            .ToList();

        return new ResumenDiario(
            dia,
            docs.Count(v => v.Tipo == TipoDocumentoVenta.Factura),
            docs.Count(v => v.Tipo == TipoDocumentoVenta.NotaCredito),
            docs.Count(v => v.Tipo == TipoDocumentoVenta.NotaDebito),
            S(v => v.MontoExento),
            S(v => v.BaseGeneral), S(v => v.IvaGeneral),
            S(v => v.BaseReducida), S(v => v.IvaReducida),
            S(v => v.BaseAdicional), S(v => v.IvaAdicional),
            S(v => v.Igtf),
            S(v => v.Total),
            porMetodo)
        {
            OrdenesEntrega = docs.Count(v => v.EsOrdenEntrega)
        };
    }
}
