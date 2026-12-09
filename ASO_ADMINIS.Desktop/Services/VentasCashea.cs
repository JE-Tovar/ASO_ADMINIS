using System.Text.Json;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.Services;

public sealed partial class VentasService
{
    private readonly ICrudDataSource<OrdenCashea, int>? _ordenesCashea;
    private static readonly JsonSerializerOptions JsonOrdenCashea = new() { IgnoreReadOnlyProperties = true };

    internal string CajaCashea => _caja()?.Codigo ?? "Sin caja";
    internal bool PuedeRevisarCashea => _sesion.Puede(Permisos.Ventas.Contingencia);
    internal bool CasheaDisponible => _ordenesCashea is not null;

    internal IReadOnlyList<OrdenCashea> OrdenesCasheaPendientes()
    {
        ExigirCashea();
        return [.. _ordenesCashea!.GetAll().Where(o => o.Estado != EstadoOrdenCashea.Vinculada)
            .OrderByDescending(o => o.ConfirmadaEl)];
    }

    internal Venta ConfirmarOrdenCashea(Venta borrador, decimal inicial, decimal financiado)
    {
        ExigirCashea();
        var usuarioId = _sesion.UsuarioActual!.Id;
        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (!PuedeFacturar(out var error))
                throw new InvalidOperationException(error);
            var venta = PrepararNueva(borrador, borrador.Tipo, usuarioId);
            FijarDesdeCatalogo(venta);
            Preparar(venta);
            ExigirImportesRecetasConfirmados(borrador, venta);
            VerificarImportesCashea(venta, inicial, financiado);
            if (!Validar(venta, out error))
                throw new InvalidOperationException(error);
            var numero = venta.Pagos.Single(p => p.Metodo == MetodoPago.Cashea).Referencia;
            if (BuscarOrdenCashea(numero) is not null || ReferenciaCasheaFacturada(numero))
                throw new InvalidOperationException("La orden Cashea ya está registrada. Búsquela en Órdenes Cashea o en Ventas.");

            _ordenesCashea!.Add(new OrdenCashea
            {
                Numero = numero, InicialBs = inicial, FinanciadoBs = financiado,
                BorradorJson = JsonSerializer.Serialize(venta, JsonOrdenCashea),
                Cliente = venta.ClienteNombre, Caja = venta.CajaCodigo, CajaId = venta.CajaId, TurnoId = venta.TurnoId,
                ConfirmadaPorId = usuarioId, ConfirmadaEl = DateTime.Now
            });
            return venta;
        });
    }

    internal static void VerificarImportesCashea(Venta venta, decimal inicial, decimal financiado)
    {
        if (venta.Tipo != TipoDocumentoVenta.Factura || venta.CondicionPago != CondicionVenta.Contado ||
            !TesoreriaService.EsMonto(inicial) || !TesoreriaService.EsMonto(financiado) || inicial <= 0m || financiado <= 0m)
            throw new InvalidOperationException("Cashea requiere una factura con inicial y monto financiado positivos.");
        if (venta.Total != inicial + financiado)
            throw new InvalidOperationException($"La orden Cashea suma Bs. {inicial + financiado:N2} y la factura totaliza Bs. {venta.Total:N2}.");

        var pagosCashea = venta.Pagos.Where(p => p.Metodo == MetodoPago.Cashea).ToArray();
        if (pagosCashea.Length != 1 || pagosCashea[0].MontoBs != financiado ||
            venta.Pagos.Sum(p => p.MontoBs) - financiado - venta.Vuelto != inicial)
            throw new InvalidOperationException("Los pagos recibidos, descontando el vuelto, deben cubrir exactamente la inicial.");
        if (venta.Vuelto > venta.Pagos.Where(p => p.Metodo == MetodoPago.EfectivoBs).Sum(p => p.MontoBs))
            throw new InvalidOperationException("El vuelto de la inicial debe estar cubierto por el efectivo recibido en bolívares.");
    }

    internal bool OrdenCasheaRequiereClave(OrdenCashea orden) =>
        orden.Estado == EstadoOrdenCashea.InicialConfirmada && AccionesProtegidas(BorradorDe(orden)).Any();

    internal Venta EmitirOrdenCashea(string numero, int usuarioId, Venta? borradorEnSesion = null, string clave = "")
    {
        ExigirCashea();
        if (!PuedeFacturar(out var error))
            throw new InvalidOperationException(error);
        var (orden, borrador) = UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var actual = BuscarOrdenCashea(numero.Trim());
            if (actual?.Estado != EstadoOrdenCashea.InicialConfirmada || ReferenciaCasheaFacturada(numero.Trim()))
                throw new InvalidOperationException("La orden no está disponible para emitir. Revise su estado en Órdenes Cashea.");
            if (_caja()?.Id != actual.CajaId)
                throw new InvalidOperationException($"Retome la orden en la caja {actual.Caja}.");

            var guardado = BorradorDe(actual);
            if (borradorEnSesion is not null && JsonSerializer.Serialize(borradorEnSesion, JsonOrdenCashea) == actual.BorradorJson)
                guardado = borradorEnSesion;
            else
                foreach (var accion in AccionesProtegidas(guardado))
                    guardado.Aprobaciones[accion] = AutorizarAccion(guardado, accion, clave);

            actual.IntentoEmision = Guid.NewGuid();
            CambiarEstadoCashea(actual, EstadoOrdenCashea.EmisionPorRevisar);
            return (actual, guardado);
        });

        var intentoFiscal = false;
        try
        {
            return RegistrarVenta(borrador, TipoDocumentoVenta.Factura, usuarioId, orden, () => intentoFiscal = true);
        }
        catch (Exception ex) when (!intentoFiscal || ex.InnerException is EmisorFiscalException)
        {
            UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
            {
                var actual = _ordenesCashea!.GetById(orden.Id);
                if (actual?.Estado == EstadoOrdenCashea.EmisionPorRevisar && actual.IntentoEmision == orden.IntentoEmision)
                {
                    actual.IntentoEmision = null;
                    CambiarEstadoCashea(actual, EstadoOrdenCashea.InicialConfirmada);
                }
            });
            throw;
        }
    }

    internal void RevisarEmisionCashea(int id)
    {
        ExigirCashea();
        if (!PuedeRevisarCashea)
            throw new InvalidOperationException("Se requiere permiso de contingencia para revisar la emisión.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var orden = _ordenesCashea!.GetById(id);
            if (orden?.Estado != EstadoOrdenCashea.EmisionPorRevisar || ReferenciaCasheaFacturada(orden.Numero))
                throw new InvalidOperationException("La orden ya no está pendiente de revisión.");
            orden.RevisadaPorId = _sesion.UsuarioActual!.Id;
            orden.RevisadaEl = DateTime.Now;
            orden.IntentoEmision = null;
            CambiarEstadoCashea(orden, EstadoOrdenCashea.InicialConfirmada);
        });
    }

    internal void ConfirmarVinculoCashea(int id)
    {
        ExigirCashea();
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var orden = _ordenesCashea!.GetById(id);
            if (orden?.Estado != EstadoOrdenCashea.FacturaPorVincular || orden.FacturaId is null)
                throw new InvalidOperationException("La orden no tiene una factura pendiente de vincular.");
            orden.VinculadaPorId = _sesion.UsuarioActual!.Id;
            orden.VinculadaEl = DateTime.Now;
            CambiarEstadoCashea(orden, EstadoOrdenCashea.Vinculada);
        });
    }

    private void ExigirCashea()
    {
        if (_ordenesCashea is null || !_sesion.Puede(Permisos.Ventas.Crear) || _sesion.UsuarioActual is null)
            throw new InvalidOperationException("Se requiere permiso para registrar ventas con Cashea.");
    }

    private OrdenCashea? BuscarOrdenCashea(string numero) =>
        _ordenesCashea!.GetAll().SingleOrDefault(o => o.Numero.Equals(numero, StringComparison.OrdinalIgnoreCase));

    private bool ReferenciaCasheaFacturada(string numero) => _ventas.GetAll().Any(v => v.Pagos.Any(p =>
        p.Metodo == MetodoPago.Cashea && p.Referencia.Trim().Equals(numero, StringComparison.OrdinalIgnoreCase)));

    private static Venta BorradorDe(OrdenCashea orden) =>
        JsonSerializer.Deserialize<Venta>(orden.BorradorJson, JsonOrdenCashea)
        ?? throw new InvalidOperationException("No se pudo recuperar el borrador de la orden Cashea.");

    private void CambiarEstadoCashea(OrdenCashea orden, EstadoOrdenCashea estado)
    {
        orden.Estado = estado;
        _ordenesCashea!.Update(orden);
    }
}
