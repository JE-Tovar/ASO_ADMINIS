using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record SaldoCashea(Venta Factura, decimal Financiado, decimal Pendiente,
    decimal AjustesPendientes, decimal Compensado, bool TieneAjustesPorConfirmar)
{
    public string ReferenciaCashea => Factura.Pagos.First(p => p.Metodo == MetodoPago.Cashea).Referencia;
}

public sealed class OperacionesVentaService(
    IVentaDataSource ventas,
    ICrudDataSource<ReembolsoVenta, int> reembolsos,
    ICrudDataSource<MovimientoCashea, int> cashea,
    BancoService banco,
    TurnosService turnos,
    CuentasPorCobrarService cuentas,
    ITasaCambioDataSource tasas,
    ISesionActual sesion,
    ICrudDataSource<OrdenCashea, int>? ordenesCashea = null)
{
    public bool PuedeReembolsar => sesion.Puede(Permisos.Ventas.Reembolsar);
    public bool PuedeConciliar => sesion.Puede(Permisos.Ventas.ConciliarCashea);
    public bool PuedeAnular => PuedeReembolsar && sesion.Puede(Permisos.Finanzas.Anular);
    public IReadOnlyList<CuentaBancaria> CuentasActivas() => banco.CuentasActivas();

    public IReadOnlyList<ReembolsoVenta> Reembolsos(int notaId)
    {
        Exigir(PuedeReembolsar);
        return reembolsos.GetAll().Where(r => r.NotaCreditoId == notaId).OrderByDescending(r => r.Id).ToList();
    }

    public IReadOnlyList<MovimientoCashea> MovimientosCashea(int facturaId)
    {
        Exigir(PuedeConciliar);
        return cashea.GetAll().Where(m => m.FacturaId == facturaId).OrderByDescending(m => m.Id).ToList();
    }

    public IReadOnlyList<SaldoCashea> SaldosCashea()
    {
        Exigir(PuedeConciliar);
        var documentos = ventas.GetAll().Where(v => v.Vigente && !v.EsHistorico).ToList();
        var movimientos = cashea.GetAll().ToLookup(m => m.FacturaId);
        var facturasPortal = ordenesCashea?.GetAll().Select(o => o.FacturaId).ToHashSet() ?? [];
        var notas = documentos.Where(v => v.Tipo == TipoDocumentoVenta.NotaCredito && v.DocumentoAfectadoId.HasValue)
            .ToLookup(v => v.DocumentoAfectadoId!.Value);
        var ordenesFacturadas = documentos.Where(v => v.FacturaDeOrdenEntrega).Select(v => v.DocumentoAfectadoId).ToHashSet();
        return documentos.Where(v => v.EsVentaComercial && Financiado(v) > 0m && !ordenesFacturadas.Contains(v.Id))
            .OrderByDescending(v => v.Fecha)
            .Select(v =>
            {
                var movimientosDeVenta = v.FacturaDeOrdenEntrega && v.DocumentoAfectadoId is { } ordenId
                    ? movimientos[v.Id].Concat(movimientos[ordenId]) : movimientos[v.Id];
                var confirmados = movimientosDeVenta.Where(m => m.NotaCreditoId.HasValue).ToList();
                var pendientes = facturasPortal.Contains(v.Id)
                    ? notas[v.Id].Where(n => !confirmados.Any(m => m.NotaCreditoId == n.Id)).ToList()
                    : notas[v.Id].Where(n => ParteCashea(v, n, notas[v.Id]) >
                        confirmados.Where(m => m.NotaCreditoId == n.Id).Sum(m => m.MontoBs)).ToList();
                var ajustes = facturasPortal.Contains(v.Id)
                    ? Math.Min(pendientes.Sum(n => n.Total), Financiado(v) - confirmados.Sum(m => m.MontoBs))
                    : notas[v.Id].Sum(n => ParteCashea(v, n, notas[v.Id])) - confirmados.Sum(m => m.MontoBs);
                return new SaldoCashea(v, Financiado(v), PendienteCashea(v, movimientosDeVenta),
                    Math.Max(0m, ajustes), confirmados.Sum(m => m.CompensadoBs), pendientes.Count > 0);
            }).ToList();
    }

    public IReadOnlyList<Venta> NotasCashea(int facturaId)
    {
        Exigir(PuedeConciliar);
        var factura = VentaComercial(facturaId);
        var notas = Notas(facturaId);
        var ajustes = cashea.GetAll().Where(m => m.FacturaId == facturaId).ToList();
        if (UsaOrdenCashea(facturaId))
            return notas.Where(n => !ajustes.Any(m => m.NotaCreditoId == n.Id)).ToList();
        return notas.Where(n => ParteCashea(factura, n, notas) >
            ajustes.Where(m => m.NotaCreditoId == n.Id).Sum(m => m.MontoBs)).ToList();
    }

    public decimal AjustePendiente(int notaId)
    {
        Exigir(PuedeConciliar);
        var (nota, factura) = Documentos(notaId);
        if (UsaOrdenCashea(factura.Id))
        {
            var ajustes = cashea.GetAll().Where(m => m.FacturaId == factura.Id && m.NotaCreditoId.HasValue).ToList();
            return ajustes.Any(m => m.NotaCreditoId == notaId) ? 0m :
                Math.Max(0m, Math.Min(nota.Total, Financiado(factura) - ajustes.Sum(m => m.MontoBs)));
        }
        return Math.Max(0m, ParteCashea(factura, nota, Notas(factura.Id)) -
            cashea.GetAll().Where(m => m.NotaCreditoId == notaId).Sum(m => m.MontoBs));
    }

    public void RegistrarCashea(int facturaId, int? notaId, DateTime fecha, string referencia,
        decimal monto, decimal comision, int? cuentaId)
    {
        Exigir(PuedeConciliar);
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var factura = VentaComercial(facturaId);
            if (Financiado(factura) <= 0m)
                throw new InvalidOperationException("La venta no contiene un pago Cashea.");
            if (factura.EsOrdenEntrega && ventas.GetAll().Any(v => v.Vigente && v.FacturaDeOrdenEntrega && v.DocumentoAfectadoId == facturaId))
                throw new InvalidOperationException("Registre el movimiento en la factura vinculada a la orden de entrega.");
            ValidarFecha(fecha, factura.DocumentoAfectadoFecha ?? factura.Fecha);
            referencia = referencia.Trim();
            if (referencia.Length is 0 or > 60)
                throw new InvalidOperationException("Indique una referencia de hasta 60 caracteres.");
            var movimientos = cashea.GetAll().Where(m => m.FacturaId == facturaId ||
                factura.FacturaDeOrdenEntrega && m.FacturaId == factura.DocumentoAfectadoId).ToList();
            var esAjustePortal = notaId.HasValue && UsaOrdenCashea(facturaId);
            if (esAjustePortal)
            {
                if (!TesoreriaService.EsMonto(monto) || movimientos.Any(m => m.NotaCreditoId == notaId))
                    throw new InvalidOperationException("Indique el importe confirmado por Cashea para una nota pendiente.");
            }
            else
                monto = Positivo(monto);
            if (movimientos.Any(m => m.Referencia.Equals(referencia, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Ya se registró esta referencia para la venta.");

            var pendiente = PendienteCashea(factura, movimientos);
            var movimiento = new MovimientoCashea
            {
                FacturaId = facturaId, NotaCreditoId = notaId, Fecha = fecha.Date, Referencia = referencia,
                MontoBs = monto, UsuarioId = UsuarioId(), FechaRegistro = DateTime.Now
            };
            if (notaId is { } id)
            {
                var (nota, origen) = Documentos(id);
                if (origen.Id != facturaId || monto > AjustePendiente(id))
                    throw new InvalidOperationException("El ajuste supera el importe Cashea pendiente de la nota.");
                ValidarFecha(fecha, nota.Fecha);
                movimiento.ReducePendienteBs = Math.Min(pendiente, monto);
            }
            else
            {
                if (monto > pendiente)
                    throw new InvalidOperationException("La liquidación supera el saldo pendiente de Cashea.");
                if (comision < 0m || comision >= monto || CalculoFiscal.Redondear(comision) != comision)
                    throw new InvalidOperationException("La comisión debe ser menor que el bruto y tener hasta dos decimales.");
                ValidarCuenta(cuentaId, MonedaGasto.Bs, fecha);
                if (banco.EntradasConReferencia(cuentaId!.Value, fecha, referencia).Count != 0)
                    throw new InvalidOperationException("La referencia ya tiene una entrada en Banco para esa cuenta y fecha.");
                movimiento.CuentaId = cuentaId;
                movimiento.ComisionBs = comision;
                movimiento.ReducePendienteBs = monto;
            }

            cashea.Add(movimiento);
            if (notaId is null)
                banco.RegistrarLiquidacionCashea(movimiento);
        });
    }

    public decimal DisponibleReembolso(int notaId)
    {
        Exigir(PuedeReembolsar);
        var (nota, factura) = Documentos(notaId);
        var anteriores = reembolsos.GetAll().Where(r => r.FacturaId == factura.Id && r.FechaAnulacion is null).ToList();
        var cuenta = cuentas.DeLaFactura(factura.Id);
        var cobrado = factura.Pagos.Where(p => p.Metodo != MetodoPago.Cashea).Sum(p => p.MontoBs) - factura.Vuelto;
        decimal limiteNota;
        if (UsaOrdenCashea(factura.Id))
        {
            var ajuste = cashea.GetAll().SingleOrDefault(m => m.NotaCreditoId == notaId);
            if (ajuste is null)
                return 0m;
            limiteNota = nota.Total - ajuste.MontoBs;
        }
        else
            limiteNota = nota.Total - ParteCashea(factura, nota, Notas(factura.Id));
        if (cuenta is not null)
        {
            var movimientos = cuentas.Movimientos(cuenta.Id);
            var movimientoNota = movimientos.FirstOrDefault(m => m.Tipo == TipoMovimientoCuentaPorCobrar.NotaCredito &&
                m.DocumentoVentaId == nota.Id);
            if (movimientoNota is null)
                return 0m;
            var deudaPrevia = Math.Max(0m, movimientos.Where(m => m.Id < movimientoNota.Id).Sum(m => m.EfectoBs));
            limiteNota = Math.Max(0m, limiteNota - deudaPrevia);
            cobrado += cuentas.Cobros(cuenta.Id).Where(c => c.Vigente).Sum(c => c.MontoBs);
        }

        var disponible = Math.Min(limiteNota - anteriores.Where(r => r.NotaCreditoId == notaId).Sum(r => r.MontoBs),
            cobrado - anteriores.Sum(r => r.MontoBs));
        if (cuenta is not null)
            disponible = Math.Min(disponible, -cuenta.SaldoBs);
        return Math.Max(0m, disponible);
    }

    public void RegistrarReembolso(int notaId, DateTime fecha, MonedaGasto moneda, decimal monto,
        int? cuentaId, string referencia, string motivo)
    {
        Exigir(PuedeReembolsar);
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var (nota, factura) = Documentos(notaId);
            ValidarFecha(fecha, nota.Fecha);
            monto = Positivo(monto);
            if (!Enum.IsDefined(moneda))
                throw new InvalidOperationException("Seleccione la moneda del reembolso.");
            var tasa = moneda == MonedaGasto.Usd
                ? GastosVariosService.TasaAplicable(tasas.GetAll(), fecha)
                    ?? throw new InvalidOperationException("No hay tasa BCV para la fecha del reembolso.")
                : (decimal?)null;
            var montoBs = CalculoFiscal.Redondear(monto * (tasa ?? 1m));
            if (montoBs <= 0m || montoBs > DisponibleReembolso(notaId))
                throw new InvalidOperationException("El monto supera lo disponible para reembolsar de esta nota.");
            motivo = MotivoValido(motivo);
            referencia = referencia.Trim();
            Turno? turno = null;
            if (cuentaId is not null)
            {
                ValidarCuenta(cuentaId, moneda, fecha);
                if (referencia.Length is 0 or > 60)
                    throw new InvalidOperationException("Indique una referencia bancaria de hasta 60 caracteres.");
            }
            else
            {
                turno = turnos.TurnoParaFacturar()
                    ?? throw new InvalidOperationException("Para reembolsar efectivo necesitas un turno abierto propio.");
                if (fecha.Date != DateTime.Today)
                    throw new InvalidOperationException("El reembolso en efectivo debe tener fecha de hoy.");
                var esperado = turnos.Esperado(turno);
                if (monto > (moneda == MonedaGasto.Usd ? esperado.Divisa : esperado.Bs))
                    throw new InvalidOperationException("El monto supera el efectivo disponible en el turno.");
                referencia = string.Empty;
            }

            var registrado = reembolsos.Add(new ReembolsoVenta
            {
                FacturaId = factura.Id, NotaCreditoId = notaId, Fecha = fecha.Date, Moneda = moneda, Monto = monto,
                MontoBs = montoBs, TasaBcv = tasa, CuentaId = cuentaId, TurnoId = turno?.Id, Referencia = referencia,
                Motivo = motivo, UsuarioId = UsuarioId(), FechaRegistro = DateTime.Now
            });
            if (cuentaId is not null)
                banco.RegistrarReembolso(registrado);
            cuentas.AjustarPorReembolso(registrado, false, registrado.UsuarioId);
        });
    }

    public void AnularReembolso(int id, string motivo)
    {
        Exigir(PuedeAnular);
        motivo = MotivoValido(motivo);
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var reembolso = reembolsos.GetById(id);
            if (reembolso is null || reembolso.FechaAnulacion.HasValue)
                throw new InvalidOperationException("El reembolso ya no está vigente.");
            if (reembolso.TurnoId is { } turno && turnos.TurnoParaFacturar()?.Id != turno)
                throw new InvalidOperationException("El reembolso en efectivo solo se anula desde su mismo turno abierto.");
            if (reembolso.CuentaId is not null)
                banco.AnularDerivados(OrigenMovimiento.ReembolsoVenta, id, motivo);
            reembolso.FechaAnulacion = DateTime.Now;
            reembolso.AnuladoPorId = UsuarioId();
            reembolso.MotivoAnulacion = motivo;
            reembolsos.Update(reembolso);
            cuentas.AjustarPorReembolso(reembolso, true, reembolso.AnuladoPorId.Value);
        });
    }

    private int UsuarioId() => sesion.UsuarioActual?.Id
        ?? throw new InvalidOperationException("No hay sesión activa.");

    private Venta VentaComercial(int id) => ventas.GetById(id) is { EsVentaComercial: true, Vigente: true, EsHistorico: false } venta
        ? venta : throw new InvalidOperationException("La venta no está vigente o no existe.");

    private (Venta Nota, Venta Factura) Documentos(int id) =>
        ventas.GetById(id) is { Tipo: TipoDocumentoVenta.NotaCredito, Vigente: true, DocumentoAfectadoId: { } idFactura } nota
        && ventas.GetById(idFactura) is { Tipo: TipoDocumentoVenta.Factura, Vigente: true, EsHistorico: false } factura
            ? (nota, factura) : throw new InvalidOperationException("Seleccione una nota de crédito vigente sobre una factura.");

    private IReadOnlyList<Venta> Notas(int facturaId) => ventas.GetAll().Where(v => v.Vigente &&
        v.Tipo == TipoDocumentoVenta.NotaCredito && v.DocumentoAfectadoId == facturaId).ToList();

    private static decimal Financiado(Venta factura) =>
        factura.Pagos.Where(p => p.Metodo == MetodoPago.Cashea).Sum(p => p.MontoBs);

    internal bool UsaOrdenCashea(int facturaId) => ordenesCashea?.GetAll().Any(o => o.FacturaId == facturaId) == true;

    private static decimal PendienteCashea(Venta factura, IEnumerable<MovimientoCashea> movimientos) =>
        Math.Max(0m, Financiado(factura) - movimientos.Sum(m => m.ReducePendienteBs));

    private static decimal ParteCashea(Venta factura, Venta nota, IEnumerable<Venta> notas)
    {
        var financiado = Financiado(factura);
        if (financiado <= 0m || factura.Total <= 0m)
            return 0m;
        var anterior = notas.Where(n => n.Id < nota.Id).Sum(n => n.Total);
        decimal Acumulado(decimal monto) => CalculoFiscal.Redondear(Math.Min(monto, factura.Total) * financiado / factura.Total);
        return Acumulado(anterior + nota.Total) - Acumulado(anterior);
    }

    private void ValidarCuenta(int? cuentaId, MonedaGasto moneda, DateTime fecha)
    {
        var cuenta = banco.CuentasActivas().FirstOrDefault(c => c.Id == cuentaId);
        if (cuenta is null || !GastoVario.MonedaCoincide(moneda, cuenta.Moneda) || fecha.Date < cuenta.FechaApertura.Date)
            throw new InvalidOperationException("Seleccione una cuenta activa de la misma moneda y abierta en la fecha indicada.");
    }

    private static void Exigir(bool permitido)
    {
        if (!permitido)
            throw new InvalidOperationException("No tienes permiso para esta operación.");
    }

    private static void ValidarFecha(DateTime fecha, DateTime minima)
    {
        if (fecha.Date < minima.Date || fecha.Date > DateTime.Today)
            throw new InvalidOperationException("La fecha debe estar entre la del documento y hoy.");
    }

    private static decimal Positivo(decimal valor) =>
        valor > 0m && valor <= 9999999999999999.99m && CalculoFiscal.Redondear(valor) == valor ? valor :
            throw new InvalidOperationException("Indique un importe positivo con hasta dos decimales.");

    private static string MotivoValido(string texto) => texto.Trim() is { Length: > 0 and <= 500 } motivo
        ? motivo : throw new InvalidOperationException("Indique un motivo de hasta 500 caracteres.");
}
