using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed record EntregaPendiente(int TurnoId, DateTime Fecha, string Caja, string Cajero,
    MonedaGasto Moneda, decimal Contado, decimal Diferencia, decimal? Entregado = null, decimal? Fondo = null)
{
    public string MonedaTexto => GastoVario.TextoDe(Moneda);
}

public sealed record FondoPendiente(OrigenFondos Origen, int OrigenId, TipoIngresoTesoreria Tipo,
    DateTime Fecha, string Documento, string Detalle, MonedaGasto Moneda, int? CuentaId,
    string Referencia, decimal Monto, int? TurnoId = null, string Caja = "", int? CajaId = null)
{
    public string MonedaTexto => GastoVario.TextoDe(Moneda);
    public string TipoTexto => TesoreriaService.TextoDe(Tipo);
    public string TurnoTexto => TurnoId is { } id ? $"Turno Nº {id} · {Caja}" : "Turno por asignar";
}

public sealed class TesoreriaService(
    ITurnoDataSource turnos,
    IVentaDataSource ventas,
    ICobroClienteDataSource cobros,
    ICrudDataSource<EntregaEfectivo, int> entregas,
    ICrudDataSource<IngresoTesoreria, int> ingresos,
    IMovimientoBancoDataSource movimientos,
    BancoService banco,
    ISesionActual sesion,
    ICrudDataSource<AsignacionTurnoPunto, int>? asignaciones = null,
    ICrudDataSource<OrdenCashea, int>? ordenesCashea = null)
{
    public static bool EsPagoPunto(MetodoPago metodo) => metodo is MetodoPago.Debito or MetodoPago.Credito;
    public static bool EsPagoDirecto(MetodoPago metodo) =>
        metodo is MetodoPago.Transferencia or MetodoPago.PagoMovil or MetodoPago.Zelle;
    public static bool EsPagoBancario(MetodoPago metodo) => EsPagoDirecto(metodo) || EsPagoPunto(metodo);
    public static MonedaGasto MonedaDe(MetodoPago metodo) => Venta.EsDivisa(metodo) ? MonedaGasto.Usd : MonedaGasto.Bs;

    public static bool CoincideMoneda(MonedaGasto moneda, string monedaCuenta) =>
        monedaCuenta.Trim().ToUpperInvariant() switch
        {
            "BS" or "VES" => moneda == MonedaGasto.Bs,
            "USD" or "US$" => moneda == MonedaGasto.Usd,
            _ => false
        };

    public static string TextoDe(TipoIngresoTesoreria tipo) => tipo switch
    {
        TipoIngresoTesoreria.Deposito => "Depósito de efectivo",
        TipoIngresoTesoreria.LiquidacionPunto => "Liquidación de punto de venta",
        _ => "Abono directo"
    };

    public IReadOnlyList<CuentaBancaria> CuentasActivas() => banco.CuentasActivas();
    public bool PuedeRegistrar => sesion.Puede(Permisos.Banco.Crear);

    public IReadOnlyList<Turno> TurnosCompatibles(FondoPendiente fondo) => [.. turnos.GetAll().Where(t =>
        (fondo.CajaId is null || fondo.CajaId == t.CajaId) && t.Apertura.Date <= fondo.Fecha.Date &&
        (t.Cierre is null || t.Cierre.Value.Date >= fondo.Fecha.Date)).OrderByDescending(t => t.Apertura)];

    public void AsignarTurnoPunto(OrigenFondos origen, int origenId, int turnoId)
    {
        var usuario = ExigirRegistro();
        var fuente = asignaciones ?? throw new InvalidOperationException("La asignación de turnos no está configurada.");
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var fondo = FondosPendientes().SingleOrDefault(f => f.Origen == origen && f.OrigenId == origenId);
            if (fondo is not { Tipo: TipoIngresoTesoreria.LiquidacionPunto, TurnoId: null })
                throw new InvalidOperationException("Seleccione un pago pendiente de punto de venta que esté sin turno.");
            if (!TurnosCompatibles(fondo).Any(t => t.Id == turnoId))
                throw new InvalidOperationException("Seleccione un turno compatible con la caja y fecha del pago.");

            fuente.Add(new AsignacionTurnoPunto
            {
                Origen = origen, OrigenId = origenId, TurnoId = turnoId, UsuarioId = usuario, Fecha = DateTime.Now
            });
        });
    }

    public IReadOnlyList<EntregaPendiente> Entregas(bool incluirRegistradas = false)
    {
        var registradas = entregas.GetAll().ToDictionary(e => (e.TurnoId, e.Moneda));
        return [.. turnos.GetAll().Where(t => t.Cierre.HasValue && !t.EstaAbierto && !t.SinArqueo)
            .SelectMany(t => new[]
            {
                new EntregaPendiente(t.Id, t.Cierre!.Value, t.CajaCodigo, t.UsuarioNombre,
                    MonedaGasto.Bs, t.ContadoBs, t.DiferenciaBs),
                new EntregaPendiente(t.Id, t.Cierre!.Value, t.CajaCodigo, t.UsuarioNombre,
                    MonedaGasto.Usd, t.ContadoDivisa, t.DiferenciaDivisa)
            })
            .Where(t => t.Contado > 0 && (incluirRegistradas || !registradas.ContainsKey((t.TurnoId, t.Moneda))))
            .Select(t => registradas.TryGetValue((t.TurnoId, t.Moneda), out var e)
                ? t with { Entregado = e.MontoEntregado, Fondo = e.FondoRetenido } : t)
            .OrderByDescending(t => t.Fecha)];
    }

    public EntregaEfectivo RegistrarEntrega(int turnoId, MonedaGasto moneda, decimal monto)
    {
        var usuario = ExigirRegistro();
        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var turno = turnos.GetById(turnoId);
            if (turno is null || turno.EstaAbierto || turno.Cierre is null)
                throw new InvalidOperationException("Seleccione un turno cerrado.");
            if (turno.SinArqueo)
                throw new InvalidOperationException("El turno se cerró sin arqueo. No hay efectivo contado para entregar.");
            if (!Enum.IsDefined(moneda))
                throw new InvalidOperationException("Seleccione una moneda válida.");
            var contado = moneda == MonedaGasto.Bs ? turno.ContadoBs : turno.ContadoDivisa;
            if (contado <= 0 || !EsMonto(monto) || monto > contado)
                throw new InvalidOperationException("Lo entregado debe estar entre cero y el efectivo contado del turno.");
            if (entregas.GetAll().Any(e => e.TurnoId == turnoId && e.Moneda == moneda))
                throw new InvalidOperationException("La entrega del turno ya fue registrada en esa moneda.");

            return entregas.Add(new EntregaEfectivo
            {
                TurnoId = turnoId, Moneda = moneda, MontoEntregado = monto, FondoRetenido = contado - monto,
                Fecha = DateTime.Now, UsuarioId = usuario
            });
        });
    }

    public IReadOnlyList<FondoPendiente> FondosPendientes()
    {
        var asientos = movimientos.GetAll().ToList();
        var enBanco = asientos.Where(m => m.Origen == OrigenMovimiento.CobroCliente).Select(m => m.OrigenId).ToHashSet();
        var aplicados = AplicacionesVigentes(asientos).GroupBy(a => (a.Origen, a.OrigenId))
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Monto));

        return [.. Fondos(enBanco).Select(f => f with
                { Monto = f.Monto - aplicados.GetValueOrDefault((f.Origen, f.OrigenId)) })
            .Where(f => f.Monto > 0).OrderByDescending(f => f.Fecha).ThenBy(f => f.Documento)];
    }

    private IEnumerable<FondoPendiente> Fondos(HashSet<int?> enBanco, bool incluirRecibosAnulados = false)
    {
        var turnosPorId = turnos.GetAll().ToDictionary(t => t.Id);
        var turnosAsignados = asignaciones?.GetAll().ToDictionary(a => (a.Origen, a.OrigenId), a => a.TurnoId);

        Turno? TurnoDe(OrigenFondos origen, int origenId, int? idOriginal)
        {
            if (idOriginal is { } id && turnosPorId.TryGetValue(id, out var original))
                return original;
            return turnosAsignados is not null && turnosAsignados.TryGetValue((origen, origenId), out var asignado)
                ? turnosPorId.GetValueOrDefault(asignado) : null;
        }

        foreach (var entrega in entregas.GetAll().Where(e => e.MontoEntregado > 0))
        {
            var turno = turnosPorId[entrega.TurnoId];
            yield return new FondoPendiente(OrigenFondos.EntregaTurno, entrega.Id, TipoIngresoTesoreria.Deposito,
                turno.Cierre!.Value, $"Turno Nº {turno.Id} · {turno.CajaCodigo}", turno.UsuarioNombre,
                entrega.Moneda, null, string.Empty, entrega.MontoEntregado, turno.Id, turno.CajaCodigo);
        }

        var ventasComerciales = ventas.GetAll().Where(v => v.Vigente && !v.EsHistorico && v.EsVentaComercial)
            .ToDictionary(v => v.Id);
        var fechasInicialCashea = ordenesCashea?.GetAll().Where(o => o.FacturaId.HasValue)
            .ToDictionary(o => o.FacturaId!.Value, o => o.ConfirmadaEl);
        foreach (var factura in ventasComerciales.Values)
        {
            foreach (var pago in factura.PagosDelDocumento.Where(p => p.Id > 0 && EsPagoBancario(p.Metodo)))
            {
                var turno = TurnoDe(OrigenFondos.PagoFactura, pago.Id, factura.TurnoId);
                yield return new FondoPendiente(OrigenFondos.PagoFactura, pago.Id,
                    EsPagoPunto(pago.Metodo) ? TipoIngresoTesoreria.LiquidacionPunto : TipoIngresoTesoreria.AbonoDirecto,
                    fechasInicialCashea?.GetValueOrDefault(factura.Id, factura.Fecha) ?? factura.Fecha,
                    $"{factura.TipoTexto} {factura.NumeroComercial}", pago.MetodoTexto,
                    MonedaDe(pago.Metodo), pago.CuentaBancariaId, pago.Referencia,
                    pago.EsDivisa ? pago.MontoDivisa : pago.MontoBs, turno?.Id, turno?.CajaCodigo ?? factura.CajaCodigo,
                    factura.CajaId);
            }
        }

        foreach (var recibo in cobros.GetAll().Where(c => (c.Vigente || incluirRecibosAnulados) &&
            EsPagoBancario(c.Metodo) && !enBanco.Contains(c.Id)))
        {
            var turno = TurnoDe(OrigenFondos.ReciboCliente, recibo.Id, recibo.TurnoId);
            yield return new FondoPendiente(OrigenFondos.ReciboCliente, recibo.Id,
                EsPagoPunto(recibo.Metodo) ? TipoIngresoTesoreria.LiquidacionPunto : TipoIngresoTesoreria.AbonoDirecto,
                recibo.Fecha, $"Recibo {recibo.Numero}",
                $"{recibo.MetodoTexto} · {DocumentoDelCobro(recibo.VentaId)}", MonedaDe(recibo.Metodo),
                recibo.CuentaBancariaId, recibo.Referencia, recibo.EsDivisa ? recibo.MontoDivisa : recibo.MontoBs,
                turno?.Id, turno?.CajaCodigo ?? string.Empty,
                recibo.CajaId);
        }

        string DocumentoDelCobro(int ventaId) => ventasComerciales.TryGetValue(ventaId, out var venta)
            ? $"{venta.TipoTexto} {venta.NumeroComercial}"
            : $"Factura {ventaId}";
    }

    private IEnumerable<AplicacionIngresoTesoreria> AplicacionesVigentes(IEnumerable<MovimientoBanco> asientos)
    {
        var ids = asientos.Where(m => m.Origen == OrigenMovimiento.IngresoTesoreria && m.Estado != EstadoMovimientoBanco.Anulado)
            .Select(m => m.OrigenId).ToHashSet();
        return ingresos.GetAll().Where(i => ids.Contains(i.Id)).SelectMany(i => i.Aplicaciones);
    }

    public bool ReciboLiquidado(int reciboId) => AplicacionesVigentes(movimientos.GetAll())
        .Any(a => a.Origen == OrigenFondos.ReciboCliente && a.OrigenId == reciboId);

    public MovimientoBanco RegistrarIngreso(TipoIngresoTesoreria tipo, AsientoBanco datos, decimal comision,
        IReadOnlyList<AplicacionIngresoTesoreria> seleccion, bool vincularExistente = false)
    {
        var usuario = ExigirRegistro();
        var referencia = datos.Referencia.Trim();
        if (referencia.Length is 0 or > 60 || datos.Fecha.Date > DateTime.Today)
            throw new InvalidOperationException("Indique la fecha del abono y una referencia de hasta 60 caracteres.");
        if (!Enum.IsDefined(tipo) || seleccion.Count == 0 ||
            (tipo == TipoIngresoTesoreria.AbonoDirecto && seleccion.Count != 1) ||
            seleccion.Select(a => (a.Origen, a.OrigenId)).Distinct().Count() != seleccion.Count)
            throw new InvalidOperationException("Seleccione los fondos de una sola operación, sin repetirlos.");
        if (!EsMonto(comision) || (tipo != TipoIngresoTesoreria.LiquidacionPunto && comision != 0))
            throw new InvalidOperationException("La comisión solo corresponde a una liquidación de punto de venta.");

        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var cuenta = banco.ExigirCuentaActiva(datos.CuentaId);
            var pendientes = FondosPendientes().ToDictionary(f => (f.Origen, f.OrigenId));
            var aplicaciones = new List<AplicacionIngresoTesoreria>();
            int? turnoLote = null;
            foreach (var linea in seleccion)
            {
                if (!pendientes.TryGetValue((linea.Origen, linea.OrigenId), out var fondo) ||
                    fondo.Tipo != tipo || !CoincideMoneda(fondo.Moneda, cuenta.Moneda) ||
                    (fondo.CuentaId is { } destino && destino != cuenta.Id) || datos.Fecha.Date < fondo.Fecha.Date)
                    throw new InvalidOperationException("Revise los fondos pendientes, la cuenta de destino, la moneda y la fecha.");
                if (tipo == TipoIngresoTesoreria.LiquidacionPunto)
                {
                    if (fondo.TurnoId is not { } turno || (turnoLote is { } anterior && anterior != turno))
                        throw new InvalidOperationException("Todos los pagos del lote de punto de venta deben pertenecer al mismo turno.");
                    turnoLote = turno;
                }
                if (!EsMonto(linea.Monto) || linea.Monto <= 0 || linea.Monto > fondo.Monto ||
                    (tipo != TipoIngresoTesoreria.Deposito && linea.Monto != fondo.Monto))
                    throw new InvalidOperationException($"El importe aplicado a {fondo.Documento} ya no está disponible o es inválido.");

                aplicaciones.Add(new AplicacionIngresoTesoreria { Origen = linea.Origen, OrigenId = linea.OrigenId, Monto = linea.Monto });
            }

            var neto = aplicaciones.Sum(a => a.Monto) - comision;
            if (neto <= 0 || !EsMonto(neto))
                throw new InvalidOperationException("El importe neto debe ser positivo y válido para el libro de Banco.");

            var coincidencias = banco.EntradasConReferencia(cuenta.Id, datos.Fecha, referencia);
            var previo = coincidencias.Count == 1 ? coincidencias[0] : null;
            if (vincularExistente && (previo is null || previo.Origen != OrigenMovimiento.Manual || previo.Monto != neto))
                throw new InvalidOperationException("No hay un único movimiento manual con la misma fecha, referencia e importe neto en esa cuenta.");
            if (!vincularExistente && coincidencias.Count != 0)
                throw new InvalidOperationException("La referencia ya tiene una entrada en esa cuenta y fecha. Si es manual, puede vincularla.");

            var ingreso = ingresos.Add(new IngresoTesoreria { Tipo = tipo, Comision = comision, Aplicaciones = aplicaciones });
            return banco.RegistrarIngresoTesoreria(ingreso, datos with { Referencia = referencia }, neto, usuario, previo);
        });
    }

    public string Detalle(MovimientoBanco movimiento)
    {
        if (movimiento.Origen != OrigenMovimiento.IngresoTesoreria || movimiento.OrigenId is not { } id ||
            ingresos.GetById(id) is not { } ingreso)
            return string.Empty;

        var fuentes = Fondos([], incluirRecibosAnulados: true).ToDictionary(f => (f.Origen, f.OrigenId));
        var idsEntregas = ingreso.Aplicaciones.Where(a => a.Origen == OrigenFondos.EntregaTurno).Select(a => a.OrigenId).ToHashSet();
        var entregasAplicadas = idsEntregas.Count == 0 ? [] : entregas.GetAll().Where(e => idsEntregas.Contains(e.Id)).ToArray();
        var entregasPorId = entregasAplicadas.ToDictionary(e => e.Id);
        var ventasDeTurno = entregasAplicadas.Length == 0 ? [] : ventas.GetAll().Where(v =>
            v.TurnoId is not null && v.EsVentaComercial && v.Vigente).ToArray();
        var lineas = ingreso.Aplicaciones.Select(a =>
        {
            var fuente = fuentes.GetValueOrDefault((a.Origen, a.OrigenId));
            var linea = $"{fuente?.Documento ?? $"{a.Origen} Nº {a.OrigenId}"} · {fuente?.Detalle} · {a.Monto:N2}";
            if (ingreso.Tipo == TipoIngresoTesoreria.LiquidacionPunto && fuente is not null)
                return $"{linea} · {fuente.TurnoTexto}";
            if (a.Origen != OrigenFondos.EntregaTurno || !entregasPorId.TryGetValue(a.OrigenId, out var entrega))
                return linea;

            var metodo = entrega.Moneda == MonedaGasto.Bs ? MetodoPago.EfectivoBs : MetodoPago.EfectivoDivisa;
            var documentos = ventasDeTurno.Where(v => v.TurnoId == entrega.TurnoId && v.PagosDelDocumento.Any(p => p.Metodo == metodo))
                .Select(v => $"{v.TipoTexto} {v.NumeroComercial}")
                .Concat(cobros.GetByTurno(entrega.TurnoId).Where(c => c.Vigente && c.Metodo == metodo)
                    .Select(c => $"Recibo {c.Numero}"));
            var detalle = string.Join(", ", documentos);
            return detalle.Length == 0 ? linea : $"{linea}\nCobros en efectivo del turno: {detalle}";
        });
        return $"{movimiento.CuentaNombre} · {movimiento.FechaTexto} · {movimiento.Referencia}\n" +
            $"Neto {movimiento.Monto:N2} · Comisión {ingreso.Comision:N2}\n\n" + string.Join("\n", lineas);
    }

    private int ExigirRegistro() => PuedeRegistrar && sesion.UsuarioActual is { } usuario
        ? usuario.Id : throw new InvalidOperationException("No tienes permiso para registrar ingresos de tesorería.");

    internal static bool EsMonto(decimal monto) => monto is >= 0 and < 10000000000000000m &&
        CalculoFiscal.Redondear(monto) == monto;
}
