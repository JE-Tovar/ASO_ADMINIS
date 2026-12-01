using System;
using System.Linq;
using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record CotizacionAbono(decimal MontoPago, decimal MontoAplicado, decimal MontoBs, decimal? TasaBcv);

/// <summary>
/// Reglas de las cuentas por pagar. La factura de compra se registra tal como la emitió el
/// proveedor, así que aquí no hay generación: hay validación (que el documento no se cargue dos
/// veces) y dos transiciones, pagar y anular.
/// </summary>
public sealed class CuentasPorPagarService
{
    private readonly IFacturaProveedorDataSource _facturas;
    private readonly BancoService _banco;
    private readonly ISesionActual _sesion;
    private readonly ITasaCambioDataSource _tasas;
    private readonly ICrudDataSource<AbonoProveedor, int> _abonos;

    /// <summary>
    /// El <see cref="BancoService"/> es obligatorio: pagar la factura y anotar la salida en el
    /// libro son la misma operación (ver <see cref="RegistrarPago"/>).
    /// </summary>
    public CuentasPorPagarService(IFacturaProveedorDataSource facturas, BancoService banco, ISesionActual sesion,
        ITasaCambioDataSource tasas, ICrudDataSource<AbonoProveedor, int> abonos)
    {
        _facturas = facturas;
        _banco = banco;
        _sesion = sesion;
        _tasas = tasas;
        _abonos = abonos;
    }

    // --- Reglas de transición (alimentan el CanExecute) ---

    public bool PuedeEditar(FacturaProveedor f) => f.Estado == EstadoFacturaProveedor.Pendiente && f.MontoAbonado == 0m;

    public bool PuedeEliminar(FacturaProveedor f) => PuedeEditar(f);

    public bool PuedeRegistrarPago(FacturaProveedor f) => f.Estado == EstadoFacturaProveedor.Pendiente;

    public bool PuedeAnular(FacturaProveedor f) => PuedeEditar(f);

    public IReadOnlyList<AbonoProveedor> Abonos(int facturaId) => _abonos.GetAll()
        .Where(a => a.FacturaProveedorId == facturaId).OrderByDescending(a => a.Id).ToList();

    public TasaCambio? Tasa(DateTime fecha) => ImportesPorMoneda.Vigente(_tasas.GetAll(), fecha);

    /// <summary>
    /// Valida antes de guardar. El número de documento no puede repetirse dentro del mismo
    /// proveedor: es el control que evita pagar dos veces la misma factura.
    /// </summary>
    public bool Validar(FacturaProveedor factura, out string? error)
    {
        if (factura.ProveedorId == 0)
        {
            error = "Seleccione el proveedor que emitió la factura.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(factura.NumeroDocumento))
        {
            error = "Indique el número de la factura del proveedor.";
            return false;
        }

        if (factura.Monto <= 0 || CalculoFiscal.Redondear(factura.Monto) != factura.Monto)
        {
            error = "Indique un monto mayor que cero con hasta dos decimales.";
            return false;
        }

        if (factura.MonedaDeuda is not (MonedaGasto.Bs or MonedaGasto.Usd))
        {
            error = "Seleccione la moneda de la factura.";
            return false;
        }

        if (factura.FechaVencimiento is not { } vencimiento || vencimiento.Date < factura.FechaEmision.Date)
        {
            error = "El vencimiento no puede ser anterior a la fecha de emisión.";
            return false;
        }

        var repetida = _facturas.GetByProveedor(factura.ProveedorId)
            .Where(f => f.Id != factura.Id && f.Estado != EstadoFacturaProveedor.Anulada)
            .Any(f => string.Equals(f.NumeroDocumento.Trim(), factura.NumeroDocumento.Trim(),
                                    StringComparison.OrdinalIgnoreCase));

        if (repetida)
        {
            error = $"El proveedor {factura.ProveedorNombre} ya tiene registrada la factura " +
                    $"Nº {factura.NumeroDocumento.Trim()}.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Alta de una cuenta por pagar que NACE DE OTRO MÓDULO (hoy, de una entrada de almacén),
    /// no de un formulario de Finanzas.
    ///
    /// Existe para que ese camino pase por la misma validación que el alta manual —sobre todo
    /// por el control de número repetido, que es lo que evita que la misma factura del proveedor
    /// se cargue dos veces— en vez de escribir directo contra la fuente de datos.
    ///
    /// No vuelve a comprobar el permiso: lo exigió quien llama, con el permiso de SU documento
    /// (<see cref="Permisos.EntradasInventario.Crear"/>). Es el mismo criterio con el que
    /// <see cref="BancoService"/> no repite el chequeo de <c>Finanzas.Pagar</c> al asentar un pago.
    /// </summary>
    public FacturaProveedor Crear(FacturaProveedor factura, int usuarioId)
    {
        if (!Validar(factura, out var error))
            throw new InvalidOperationException(error);

        factura.Estado = EstadoFacturaProveedor.Pendiente;
        factura.CreadoPorId = usuarioId;
        factura.FechaCreacion = DateTime.Now;
        return _facturas.Add(factura);
    }

    public static CotizacionAbono Cotizar(decimal saldo, MonedaGasto deuda, MonedaGasto pago,
        decimal monto, bool saldar, decimal? tasa)
    {
        if (pago == MonedaGasto.Usd || deuda != pago)
            if (tasa is null or <= 0m)
                throw new InvalidOperationException("No hay tasa BCV aplicable a la fecha del abono.");

        var factorPago = pago == MonedaGasto.Usd ? tasa!.Value : 1m;
        var factorDeuda = deuda == MonedaGasto.Usd ? tasa!.Value : 1m;
        var importePago = saldar ? CalculoFiscal.Redondear(saldo * factorDeuda / factorPago) : monto;
        var aplicado = saldar ? saldo : CalculoFiscal.Redondear(importePago * factorPago / factorDeuda);
        if (importePago <= 0m || CalculoFiscal.Redondear(importePago) != importePago || aplicado <= 0m)
            throw new InvalidOperationException("Indique un importe positivo con hasta dos decimales. Si es necesario, use la moneda de la deuda.");
        if (aplicado > saldo || (!saldar && importePago * factorPago > saldo * factorDeuda))
            throw new InvalidOperationException("El abono supera el saldo. Use Saldar para pagar el importe final al centavo.");

        return new(importePago, aplicado, CalculoFiscal.Redondear(importePago * factorPago), tasa);
    }

    public FacturaProveedor RegistrarAbono(int facturaId, AsientoBanco asiento, decimal monto, bool saldar,
        MonedaGasto? monedaConfirmada, int usuarioId, decimal? saldoEsperado = null,
        CotizacionAbono? cotizacionEsperada = null)
    {
        if (!_sesion.Puede(Permisos.Finanzas.Pagar))
            throw new InvalidOperationException("No tienes permiso para pagar facturas de proveedor.");

        // Asiento y factura pagada, juntos: un pago sin su movimiento de banco (o al revés)
        // descuadra el saldo de la cuenta.
        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var actual = _facturas.GetById(facturaId);
            if (actual is null || !PuedeRegistrarPago(actual))
                throw new InvalidOperationException("La factura ya no está pendiente de pago.");
            if (saldar && saldoEsperado is { } esperado && actual.Saldo != esperado)
                throw new InvalidOperationException("El saldo cambió. Revise el importe antes de saldar la factura.");
            if (asiento.Fecha.Date < actual.FechaEmision.Date || asiento.Fecha.Date > DateTime.Today)
                throw new InvalidOperationException("La fecha del abono debe estar entre la emisión y hoy.");

            var cuenta = _banco.CuentasActivas().FirstOrDefault(c => c.Id == asiento.CuentaId);
            if (cuenta is null || ImportesPorMoneda.Reconocer(cuenta.Moneda) is not { } monedaPago ||
                asiento.Fecha.Date < cuenta.FechaApertura.Date)
                throw new InvalidOperationException("Seleccione una cuenta activa en Bs o US$ y abierta en la fecha del abono.");
            var moneda = actual.MonedaDeuda ?? monedaConfirmada;
            if (moneda is not (MonedaGasto.Bs or MonedaGasto.Usd) ||
                (monedaConfirmada is not null && monedaConfirmada != moneda))
                throw new InvalidOperationException("Confirme la moneda de deuda vigente para la factura.");
            var referencia = asiento.Referencia.Trim();
            if (referencia.Length > 60)
                throw new InvalidOperationException("La referencia admite hasta 60 caracteres.");
            var cotizacion = Cotizar(actual.Saldo, moneda.Value, monedaPago, monto, saldar, Tasa(asiento.Fecha)?.Valor);
            if (cotizacionEsperada is not null && cotizacion != cotizacionEsperada)
                throw new InvalidOperationException("La tasa o el importe aplicable cambió. Revise el abono.");

            var copia = actual.Clonar();
            copia.MonedaDeuda = moneda;
            copia.MontoAbonado += cotizacion.MontoAplicado;
            if (copia.MontoAbonado == copia.Monto)
            {
                copia.Estado = EstadoFacturaProveedor.Pagada;
                copia.FechaPago = asiento.Fecha.Date;
            }
            var abono = _abonos.Add(new AbonoProveedor
            {
                FacturaProveedorId = copia.Id, CuentaId = cuenta.Id, CuentaNombre = cuenta.Nombre,
                Fecha = asiento.Fecha.Date, Referencia = referencia, MonedaPago = monedaPago, MonedaDeuda = moneda.Value,
                MontoPago = cotizacion.MontoPago, MontoAplicado = cotizacion.MontoAplicado,
                MontoBs = cotizacion.MontoBs, TasaBcv = cotizacion.TasaBcv,
                UsuarioId = usuarioId, FechaRegistro = DateTime.Now
            });
            _banco.RegistrarAbonoProveedor(abono, copia);
            _facturas.Update(copia);
            return copia;
        });
    }

    public void AnularAbono(int id, string motivo, int usuarioId)
    {
        if (!_sesion.Puede(Permisos.Finanzas.Anular))
            throw new InvalidOperationException("No tienes permiso para anular abonos.");
        motivo = motivo.Trim();
        if (motivo.Length is 0 or > 500)
            throw new InvalidOperationException("Indique el motivo de la anulación, hasta 500 caracteres.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_abonos.GetById(id) is not { Vigente: true } abono ||
                _facturas.GetById(abono.FacturaProveedorId) is not { } factura)
                throw new InvalidOperationException("El abono ya no está vigente.");
            _banco.AnularDerivados(OrigenMovimiento.AbonoProveedor, id, motivo);
            abono.FechaAnulacion = DateTime.Now;
            abono.MotivoAnulacion = motivo;
            abono.UsuarioAnulacionId = usuarioId;
            _abonos.Update(abono);
            var copia = factura.Clonar();
            copia.MontoAbonado -= abono.MontoAplicado;
            copia.Estado = EstadoFacturaProveedor.Pendiente;
            copia.FechaPago = null;
            _facturas.Update(copia);
        });
    }

    public FacturaProveedor Anular(FacturaProveedor factura, string motivo)
    {
        if (!_sesion.Puede(Permisos.Finanzas.Anular))
            throw new InvalidOperationException("No tienes permiso para anular facturas de proveedor.");

        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Indique el motivo de la anulación.");

        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_facturas.GetById(factura.Id) is not { } actual || !PuedeAnular(actual))
                throw new InvalidOperationException("Solo se puede anular una factura pendiente sin abonos vigentes.");
            var copia = actual.Clonar();
            copia.Estado = EstadoFacturaProveedor.Anulada;
            copia.MotivoAnulacion = motivo.Trim();
            copia.FechaAnulacion = DateTime.Now;
            _facturas.Update(copia);
            return copia;
        });
    }

    public void Eliminar(int id)
    {
        if (!_sesion.Puede(Permisos.FacturasProveedor.Eliminar))
            throw new InvalidOperationException("No tienes permiso para eliminar facturas de proveedor.");
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_facturas.GetById(id) is not { } factura || !PuedeEliminar(factura) || Abonos(id).Count > 0)
                throw new InvalidOperationException("La factura no se puede eliminar porque tiene historial de pagos o dejó de estar pendiente.");
            _facturas.Delete(id);
        });
    }

    public void Actualizar(FacturaProveedor factura)
    {
        if (!_sesion.Puede(Permisos.FacturasProveedor.Editar))
            throw new InvalidOperationException("No tienes permiso para editar facturas de proveedor.");
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_facturas.GetById(factura.Id) is not { } actual || !PuedeEditar(actual))
                throw new InvalidOperationException("La factura dejó de estar pendiente sin abonos.");
            if (factura.Estado != actual.Estado || factura.MontoAbonado != actual.MontoAbonado || factura.FechaPago != actual.FechaPago)
                throw new InvalidOperationException("El estado de pago se cambia desde el historial de abonos.");
            if (!Validar(factura, out var error))
                throw new InvalidOperationException(error);
            _facturas.Update(factura);
        });
    }

    public IReadOnlyList<ImporteMoneda> Saldos(bool soloVencidos = false) => ImportesPorMoneda.Agrupar(
        _facturas.GetAll().Where(f => f.Saldo > 0m && (!soloVencidos || f.EstaVencida))
            .Select(f => new ImporteMoneda(f.MonedaDeudaTexto, f.Saldo)));
}
