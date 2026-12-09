using System;
using System.Collections.Generic;
using System.Linq;
using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>
/// Lo que un documento no puede responder cuando se cobra o se paga: de qué cuenta salió el
/// dinero, qué día se movió de verdad y con qué referencia.
///
/// Va como un solo parámetro y no como tres sueltos porque los tres viajan siempre juntos, desde
/// el mismo editor (<c>AsientoBancoEditorViewModel</c>) hasta los tres servicios que registran
/// cobros y pagos.
/// </summary>
public sealed record AsientoBanco(int CuentaId, DateTime Fecha, string Referencia);

/// <summary>
/// Reglas del libro de banco: el saldo de cada cuenta, los asientos que nacen de un documento y
/// los que teclea alguien.
///
/// <b>El sistema no se conecta con ningún banco.</b> Esto es un libro interno que dice cuánto
/// dinero entró y salió por la aplicación; cuadrarlo contra el extracto real es lo que hace la
/// marca de conciliado.
///
/// Regla de oro: las tres transiciones (conciliar, desconciliar, anular) revalidan aquí y lanzan
/// <see cref="InvalidOperationException"/> en español, aunque el botón ya lo hubiera impedido.
///
/// <b>Qué NO entra en el libro, y por qué.</b> Solo entra lo que movió caja de verdad. Un
/// compromiso autorizado pero no pagado (una orden de compra aprobada, por ejemplo) no es una
/// salida todavía, y un costo ya cubierto por una compra que se pagó por otra vía no puede
/// contarse dos veces sin descuadrar el saldo para siempre.
/// </summary>
public sealed class BancoService
{
    private readonly IMovimientoBancoDataSource _movimientos;
    private readonly ICuentaBancariaDataSource _cuentas;
    private readonly ISesionActual _sesion;

    public BancoService(IMovimientoBancoDataSource movimientos, ICuentaBancariaDataSource cuentas, ISesionActual sesion)
    {
        _movimientos = movimientos;
        _cuentas = cuentas;
        _sesion = sesion;
    }

    // --- Reglas de transición (alimentan el CanExecute) ---

    /// <summary>
    /// Solo el movimiento manual se edita, y solo mientras nadie lo haya conciliado. Uno derivado
    /// de un documento no: su verdad está en la factura o la liquidación, y corregirlo aquí lo
    /// dejaría diciendo algo distinto de lo que dice el documento que lo originó.
    /// </summary>
    public bool PuedeEditar(MovimientoBanco m) =>
        !m.EsDerivado && m.Estado == EstadoMovimientoBanco.Registrado;

    public bool PuedeEliminar(MovimientoBanco m) =>
        !m.EsDerivado && m.Estado == EstadoMovimientoBanco.Registrado;

    public bool PuedeConciliar(MovimientoBanco m) => m.Estado == EstadoMovimientoBanco.Registrado;

    public bool PuedeDesconciliar(MovimientoBanco m) => m.Estado == EstadoMovimientoBanco.Conciliado;

    public bool PuedeAnular(MovimientoBanco m) => m.Estado != EstadoMovimientoBanco.Anulado &&
        (m.Origen != OrigenMovimiento.IngresoTesoreria || m.Estado == EstadoMovimientoBanco.Registrado) &&
        m.Origen is not (OrigenMovimiento.ReembolsoVenta or OrigenMovimiento.LiquidacionCashea or OrigenMovimiento.AbonoProveedor);

    // --- Catálogo de cuentas ---

    public IReadOnlyList<CuentaBancaria> CuentasActivas() => _cuentas.GetActivas().ToList();

    /// <summary>
    /// Valida una cuenta antes de guardarla. El nombre no puede repetirse: es lo que se lee en
    /// cada asiento, y dos "Caja chica" harían imposible saber cuál se eligió.
    /// </summary>
    public bool ValidarCuenta(CuentaBancaria cuenta, out string? error)
    {
        if (string.IsNullOrWhiteSpace(cuenta.Nombre))
        {
            error = "Indique el nombre de la cuenta.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(cuenta.Moneda))
        {
            error = "Indique la moneda de la cuenta.";
            return false;
        }

        var repetida = _cuentas.GetAll()
            .Where(c => c.Id != cuenta.Id)
            .Any(c => string.Equals(c.Nombre.Trim(), cuenta.Nombre.Trim(),
                                    StringComparison.OrdinalIgnoreCase));

        if (repetida)
        {
            error = $"Ya existe una cuenta llamada {cuenta.Nombre.Trim()}.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Una cuenta con asientos no se borra: los movimientos viejos la citan y quedarían huérfanos.
    /// Para sacarla de circulación se desmarca <see cref="CuentaBancaria.Activa"/>.
    /// </summary>
    public bool PuedeEliminarCuenta(CuentaBancaria cuenta) =>
        !_movimientos.GetByCuenta(cuenta.Id).Any();

    // --- Movimiento manual ---

    public bool Validar(MovimientoBanco movimiento, out string? error)
    {
        if (movimiento.CuentaId == 0)
        {
            error = "Seleccione la cuenta del movimiento.";
            return false;
        }

        if (movimiento.Monto <= 0)
        {
            error = "El monto debe ser mayor que cero.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(movimiento.Concepto))
        {
            error = "Indique el concepto del movimiento.";
            return false;
        }

        if (_cuentas.GetById(movimiento.CuentaId) is not { } cuenta)
        {
            error = "La cuenta seleccionada ya no existe.";
            return false;
        }

        // La fecha valor anterior a la apertura caería antes del saldo inicial, que ya absorbe
        // toda la historia previa: el asiento se contaría dos veces.
        if (movimiento.Fecha.Date < cuenta.FechaApertura.Date)
        {
            error = $"La fecha no puede ser anterior a la apertura de la cuenta " +
                    $"({cuenta.FechaApertura:dd/MM/yyyy}).";
            return false;
        }

        error = null;
        return true;
    }

    // --- Asientos que nacen de un documento ---

    /// <summary>
    /// Asiento de un gasto vario pagado desde una cuenta. Lo escribe
    /// <see cref="GastosVariosService.Registrar"/>; mismo criterio de permisos que
    /// <see cref="RegistrarAbonoProveedor"/> (lo exige el servicio que llama).
    /// </summary>
    public MovimientoBanco RegistrarGastoVario(GastoVario gasto, AsientoBanco datos, int usuarioId)
        => Asentar(TipoMovimientoBanco.Salida,
                   gasto.Monto,
                   $"Gasto {gasto.Numero} — {gasto.Concepto}",
                   CategoriaMovimiento.GastoVario,
                   OrigenMovimiento.GastoVario,
                   gasto.Id,
                   datos,
                   usuarioId);

    internal void RegistrarAbonoProveedor(AbonoProveedor abono, FacturaProveedor factura) =>
        Asentar(TipoMovimientoBanco.Salida, abono.MontoPago,
            $"{abono.Numero} · factura {factura.NumeroDocumento} · {factura.ProveedorNombre}",
            CategoriaMovimiento.PagoProveedor, OrigenMovimiento.AbonoProveedor, abono.Id,
            new AsientoBanco(abono.CuentaId, abono.Fecha, abono.Referencia), abono.UsuarioId);

    internal void RegistrarReembolso(ReembolsoVenta r) =>
        Asentar(TipoMovimientoBanco.Salida, r.Monto, $"Reembolso {r.Numero}",
            CategoriaMovimiento.ReembolsoVenta, OrigenMovimiento.ReembolsoVenta, r.Id,
            new AsientoBanco(r.CuentaId!.Value, r.Fecha, r.Referencia), r.UsuarioId);

    internal void RegistrarLiquidacionCashea(MovimientoCashea m) =>
        Asentar(TipoMovimientoBanco.Entrada, m.NetoBancoBs, $"Liquidación Cashea · {m.Referencia}",
            CategoriaMovimiento.LiquidacionCashea, OrigenMovimiento.LiquidacionCashea, m.Id,
            new AsientoBanco(m.CuentaId!.Value, m.Fecha, m.Referencia), m.UsuarioId);

    internal MovimientoBanco RegistrarIngresoTesoreria(IngresoTesoreria ingreso, AsientoBanco datos,
        decimal neto, int usuarioId, MovimientoBanco? previo)
    {
        var categoria = ingreso.Tipo switch
        {
            TipoIngresoTesoreria.Deposito => CategoriaMovimiento.DepositoEfectivo,
            TipoIngresoTesoreria.LiquidacionPunto => CategoriaMovimiento.LiquidacionPunto,
            TipoIngresoTesoreria.AbonoDirecto when ingreso.Aplicaciones.Any(a => a.Origen == OrigenFondos.ReciboCliente)
                => CategoriaMovimiento.CobroCliente,
            _ => CategoriaMovimiento.PagoFactura
        };
        if (previo is null)
            return Asentar(TipoMovimientoBanco.Entrada, neto, TesoreriaService.TextoDe(ingreso.Tipo),
                categoria, OrigenMovimiento.IngresoTesoreria, ingreso.Id, datos, usuarioId);

        var vinculado = previo.Clonar();
        vinculado.Origen = OrigenMovimiento.IngresoTesoreria;
        vinculado.OrigenId = ingreso.Id;
        vinculado.Categoria = categoria;
        _movimientos.Update(vinculado);
        return vinculado;
    }

    /// <summary>Entrada bancaria de un recibo de cobranza. El recibo ya tiene Id al llamarlo.</summary>
    public MovimientoBanco RegistrarCobroCliente(CobroCliente cobro, CuentaPorCobrar cuenta, int usuarioId)
    {
        if (cobro.Id == 0 || cobro.CuentaBancariaId is not { } cuentaId)
            throw new InvalidOperationException("El cobro bancario necesita su recibo y una cuenta de destino.");
        if (cobro.Referencia.Length > 0 && EntradasConReferencia(cuentaId, cobro.Fecha, cobro.Referencia).Count != 0)
            throw new InvalidOperationException("Ya hay una entrada con esa referencia en la cuenta y fecha del cobro.");

        return Asentar(TipoMovimientoBanco.Entrada,
                       cobro.EsDivisa ? cobro.MontoDivisa : cobro.MontoBs,
                       $"Cobro {cobro.Numero} — factura {cuenta.NumeroFactura} — {cuenta.ClienteNombre}",
                       CategoriaMovimiento.CobroCliente,
                       OrigenMovimiento.CobroCliente,
                       cobro.Id,
                       new AsientoBanco(cuentaId, cobro.Fecha, cobro.Referencia),
                       usuarioId);
    }

    internal IReadOnlyList<MovimientoBanco> EntradasConReferencia(int cuentaId, DateTime fecha, string referencia) =>
        [.. _movimientos.GetByCuenta(cuentaId).Where(m => m.Estado != EstadoMovimientoBanco.Anulado &&
            m.Tipo == TipoMovimientoBanco.Entrada && m.Fecha.Date == fecha.Date &&
            m.Referencia.Trim().Equals(referencia, StringComparison.OrdinalIgnoreCase))];

    /// <summary>Anula el asiento del recibo, salvo que ya haya sido conciliado con el banco.</summary>
    public void AnularCobroCliente(CobroCliente cobro, string motivo)
    {
        var asientos = _movimientos.GetByOrigen(OrigenMovimiento.CobroCliente, cobro.Id)
            .Where(m => m.Estado != EstadoMovimientoBanco.Anulado)
            .ToList();
        if (asientos.Any(m => m.Estado == EstadoMovimientoBanco.Conciliado))
            throw new InvalidOperationException(
                "El cobro ya está conciliado con el banco. Debe desconciliarse antes de anular el recibo.");

        foreach (var asiento in asientos)
            AnularUno(asiento, motivo);
    }

    /// <summary>
    /// Anula los asientos vivos que nacieron de un documento cuando ese documento se anula.
    /// Composición, como <see cref="RegistrarGastoVario"/>: el permiso lo exigió el servicio del
    /// documento (<c>Finanzas.Anular</c>), y pedir además <c>Banco.Anular</c> dejaría el
    /// documento anulado con su dinero todavía fuera de la cuenta.
    /// </summary>
    public void AnularDerivados(OrigenMovimiento origen, int origenId, string motivo)
    {
        var asientos = _movimientos.GetByOrigen(origen, origenId)
                                   .Where(m => m.Estado != EstadoMovimientoBanco.Anulado).ToList();
        if (asientos.Any(m => m.Estado == EstadoMovimientoBanco.Conciliado))
            throw new InvalidOperationException("Desconcilie el movimiento bancario antes de anular el gasto.");

        foreach (var asiento in asientos)
            AnularUno(asiento, motivo);
    }

    /// <summary>
    /// El cuerpo común de los tres. Congela el monto que dice el documento en este instante: si
    /// mañana alguien corrige la factura, el libro no se mueve — mismo criterio que
    /// <c>TarifaMonto</c> en los documentos que citan una tarifa.
    /// </summary>
    private MovimientoBanco Asentar(TipoMovimientoBanco tipo,
                                    decimal monto,
                                    string concepto,
                                    CategoriaMovimiento categoria,
                                    OrigenMovimiento origen,
                                    int origenId,
                                    AsientoBanco datos,
                                    int usuarioId)
    {
        if (monto <= 0)
            throw new InvalidOperationException(
                "El documento no tiene monto: no se puede registrar el movimiento en el banco.");

        // Anti-doble-asiento: el documento no puede tener dos asientos vivos.
        if (_movimientos.GetByOrigen(origen, origenId)
                        .Any(m => m.Estado != EstadoMovimientoBanco.Anulado))
            throw new InvalidOperationException(
                "Este documento ya tiene su movimiento registrado en el banco.");

        var cuenta = ExigirCuentaActiva(datos.CuentaId);

        var movimiento = new MovimientoBanco
        {
            CuentaId = cuenta.Id,
            CuentaNombre = cuenta.Nombre,
            Fecha = datos.Fecha.Date,
            Tipo = tipo,
            Monto = monto,
            Concepto = concepto,
            Referencia = datos.Referencia.Trim(),
            Categoria = categoria,
            Origen = origen,
            OrigenId = origenId,
            Estado = EstadoMovimientoBanco.Registrado,
            CreadoPorId = usuarioId,
            FechaCreacion = DateTime.Now
        };

        return _movimientos.Add(movimiento);
    }

    // --- Transferencia entre cuentas ---

    /// <summary>
    /// Mueve dinero de una cuenta a otra. Escribe DOS asientos enlazados por
    /// <see cref="MovimientoBanco.ContraparteId"/> —una salida y una entrada— porque el dinero
    /// sale de un saldo y entra en otro; un solo asiento dejaría una de las dos cuentas mintiendo.
    /// El disponible total no cambia.
    /// </summary>
    public (MovimientoBanco Salida, MovimientoBanco Entrada) Transferir(int cuentaOrigenId,
                                                                       int cuentaDestinoId,
                                                                       decimal monto,
                                                                       DateTime fecha,
                                                                       string concepto,
                                                                       string referencia,
                                                                       int usuarioId,
                                                                       decimal? montoAcreditado = null,
                                                                       decimal comision = 0,
                                                                       int? cuentaComisionId = null)
    {
        if (!_sesion.Puede(Permisos.Banco.Transferir))
            throw new InvalidOperationException("No tienes permiso para transferir entre cuentas.");

        if (cuentaOrigenId == cuentaDestinoId)
            throw new InvalidOperationException("La cuenta de origen y la de destino deben ser distintas.");

        var abono = montoAcreditado ?? monto;
        if (monto <= 0 || abono <= 0 || !TesoreriaService.EsMonto(monto) || !TesoreriaService.EsMonto(abono) || !TesoreriaService.EsMonto(comision))
            throw new InvalidOperationException("Indique importes válidos con hasta dos decimales.");

        var origen = ExigirCuentaActiva(cuentaOrigenId);
        var destino = ExigirCuentaActiva(cuentaDestinoId);

        var mismaMoneda = ImportesPorMoneda.Normalizar(origen.Moneda) == ImportesPorMoneda.Normalizar(destino.Moneda);
        referencia = referencia.Trim();
        if (mismaMoneda ? abono != monto : montoAcreditado is null || !PermiteCambio(origen, destino) || referencia.Length == 0)
            throw new InvalidOperationException("Para cambiar entre Bs y USD indique ambos importes reales y la referencia del comprobante.");
        if (fecha.Date < origen.FechaApertura.Date || fecha.Date < destino.FechaApertura.Date || referencia.Length > 60)
            throw new InvalidOperationException("Revise la fecha de apertura de las cuentas y la referencia de la transferencia.");
        var cuentaComision = comision == 0 ? null : cuentaComisionId == origen.Id ? origen : cuentaComisionId == destino.Id ? destino
            : throw new InvalidOperationException("Seleccione la cuenta en la que se debitó la comisión.");

        var texto = string.IsNullOrWhiteSpace(concepto)
            ? $"Transferencia {origen.Nombre} → {destino.Nombre}"
            : concepto.Trim();

        // Los dos movimientos y su enlace, todo o nada: media transferencia saca dinero de una
        // cuenta sin meterlo en la otra.
        if (!mismaMoneda)
            texto += $" · Tasa efectiva Bs {TasaTransferencia(origen, monto, abono):N6}/USD";
        if (texto.Length > 300)
            throw new InvalidOperationException("El concepto de la transferencia es demasiado largo.");

        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
        if (!mismaMoneda && _movimientos.GetByCuenta(origen.Id).Any(m => m.Origen == OrigenMovimiento.Transferencia &&
            m.Tipo == TipoMovimientoBanco.Salida && m.Categoria == CategoriaMovimiento.Transferencia &&
            m.Estado != EstadoMovimientoBanco.Anulado && m.Fecha.Date == fecha.Date &&
            string.Equals(m.Referencia, referencia, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Ya existe una transferencia con esa referencia en la cuenta y fecha de origen.");
        var salida = _movimientos.Add(new MovimientoBanco
        {
            CuentaId = origen.Id,
            CuentaNombre = origen.Nombre,
            Fecha = fecha.Date,
            Tipo = TipoMovimientoBanco.Salida,
            Monto = monto,
            Concepto = texto,
            Referencia = referencia.Trim(),
            Categoria = CategoriaMovimiento.Transferencia,
            Origen = OrigenMovimiento.Transferencia,
            Estado = EstadoMovimientoBanco.Registrado,
            CreadoPorId = usuarioId,
            FechaCreacion = DateTime.Now
        });

        var entrada = _movimientos.Add(new MovimientoBanco
        {
            CuentaId = destino.Id,
            CuentaNombre = destino.Nombre,
            Fecha = fecha.Date,
            Tipo = TipoMovimientoBanco.Entrada,
            Monto = abono,
            Concepto = texto,
            Referencia = referencia.Trim(),
            Categoria = CategoriaMovimiento.Transferencia,
            Origen = OrigenMovimiento.Transferencia,
            ContraparteId = salida.Id,
            OrigenId = salida.Id,
            Estado = EstadoMovimientoBanco.Registrado,
            CreadoPorId = usuarioId,
            FechaCreacion = DateTime.Now
        });

        // El enlace se completa en los dos sentidos recién ahora: al crear la salida todavía no
        // existía el Id de la entrada.
        salida.ContraparteId = entrada.Id;
        salida.OrigenId = salida.Id;
        _movimientos.Update(salida);
        if (cuentaComision is not null)
            _movimientos.Add(new MovimientoBanco
            {
                CuentaId = cuentaComision.Id, CuentaNombre = cuentaComision.Nombre, Fecha = fecha.Date,
                Tipo = TipoMovimientoBanco.Salida, Monto = comision, Concepto = "Comisión de transferencia",
                Referencia = referencia, Categoria = CategoriaMovimiento.ComisionBancaria,
                Origen = OrigenMovimiento.Transferencia, OrigenId = salida.Id, Estado = EstadoMovimientoBanco.Registrado,
                CreadoPorId = usuarioId, FechaCreacion = DateTime.Now
            });

        return (salida, entrada);
        });
    }

    public static bool PermiteCambio(CuentaBancaria origen, CuentaBancaria destino) =>
        TesoreriaService.CoincideMoneda(MonedaGasto.Bs, origen.Moneda) && TesoreriaService.CoincideMoneda(MonedaGasto.Usd, destino.Moneda) ||
        TesoreriaService.CoincideMoneda(MonedaGasto.Usd, origen.Moneda) && TesoreriaService.CoincideMoneda(MonedaGasto.Bs, destino.Moneda);

    public static decimal TasaTransferencia(CuentaBancaria origen, decimal debitado, decimal acreditado) =>
        TesoreriaService.CoincideMoneda(MonedaGasto.Bs, origen.Moneda) ? debitado / acreditado : acreditado / debitado;

    // --- Transiciones ---

    /// <summary>
    /// Marca que el movimiento ya apareció en el extracto del banco. Queda quién lo concilió y
    /// cuándo: es la misma auditoría de la decisión que lleva <see cref="PeticionCambio"/>.
    /// </summary>
    public MovimientoBanco Conciliar(MovimientoBanco movimiento, int usuarioId)
    {
        if (!PuedeConciliar(movimiento))
            throw new InvalidOperationException(
                movimiento.Estado == EstadoMovimientoBanco.Conciliado
                    ? "Este movimiento ya está conciliado."
                    : "Un movimiento anulado no se concilia.");

        if (!_sesion.Puede(Permisos.Banco.Conciliar))
            throw new InvalidOperationException("No tienes permiso para conciliar movimientos de banco.");

        var copia = movimiento.Clonar();
        copia.Estado = EstadoMovimientoBanco.Conciliado;
        copia.FechaConciliacion = DateTime.Now;
        copia.ConciliadoPorId = usuarioId;
        _movimientos.Update(copia);
        return copia;
    }

    /// <summary>Deshace la marca, para cuando se concilió el renglón equivocado.</summary>
    public MovimientoBanco Desconciliar(MovimientoBanco movimiento)
    {
        if (!PuedeDesconciliar(movimiento))
            throw new InvalidOperationException("Solo se puede desconciliar un movimiento conciliado.");

        if (!_sesion.Puede(Permisos.Banco.Conciliar))
            throw new InvalidOperationException("No tienes permiso para desconciliar movimientos de banco.");

        var copia = movimiento.Clonar();
        copia.Estado = EstadoMovimientoBanco.Registrado;
        copia.FechaConciliacion = null;
        copia.ConciliadoPorId = null;
        _movimientos.Update(copia);
        return copia;
    }

    /// <summary>
    /// Saca el asiento del saldo sin borrarlo, con su motivo. Si es media transferencia, anula
    /// también la otra mitad: dejar una sola haría aparecer o desaparecer dinero.
    /// </summary>
    public MovimientoBanco Anular(MovimientoBanco movimiento, string motivo)
    {
        if (movimiento.Origen is OrigenMovimiento.ReembolsoVenta or OrigenMovimiento.LiquidacionCashea or OrigenMovimiento.AbonoProveedor)
            throw new InvalidOperationException("Este asiento se gestiona desde la operación que lo originó.");
        if (movimiento.Origen == OrigenMovimiento.IngresoTesoreria && movimiento.Estado == EstadoMovimientoBanco.Conciliado)
            throw new InvalidOperationException("Desconcilie el ingreso antes de anularlo y devolver los fondos a pendientes.");
        if (!PuedeAnular(movimiento))
            throw new InvalidOperationException("Este movimiento ya está anulado.");

        if (!_sesion.Puede(Permisos.Banco.Anular))
            throw new InvalidOperationException("No tienes permiso para anular movimientos de banco.");

        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Indique el motivo de la anulación.");

        // El movimiento y su contraparte (transferencia), juntos.
        return UnidadDeTrabajo.Ejecutar(movimiento.Origen is OrigenMovimiento.IngresoTesoreria or OrigenMovimiento.Transferencia ? UnidadDeTrabajo.Documentos : null, () =>
        {
            if (movimiento.Origen == OrigenMovimiento.Transferencia)
            {
                var grupo = movimiento.OrigenId is { } id
                    ? _movimientos.GetByOrigen(OrigenMovimiento.Transferencia, id).ToList()
                    : new[] { _movimientos.GetById(movimiento.Id), movimiento.ContraparteId is { } par ? _movimientos.GetById(par) : null }
                        .OfType<MovimientoBanco>().ToList();
                if (grupo.Any(m => m.Estado == EstadoMovimientoBanco.Conciliado))
                    throw new InvalidOperationException("Desconcilie todos los asientos asociados antes de anular la transferencia.");
                var actual = grupo.SingleOrDefault(m => m.Id == movimiento.Id && m.Estado != EstadoMovimientoBanco.Anulado)
                    ?? throw new InvalidOperationException("Este movimiento ya no está vigente.");
                foreach (var asiento in grupo.Where(m => m.Id != actual.Id && m.Estado != EstadoMovimientoBanco.Anulado))
                    AnularUno(asiento, motivo);
                return AnularUno(actual, motivo);
            }
            var copia = AnularUno(movimiento, motivo);

            if (movimiento.ContraparteId is { } contraparteId
                && _movimientos.GetById(contraparteId) is { } contraparte
                && contraparte.Estado != EstadoMovimientoBanco.Anulado)
            {
                AnularUno(contraparte, motivo);
            }

            return copia;
        });
    }

    private MovimientoBanco AnularUno(MovimientoBanco movimiento, string motivo)
    {
        var copia = movimiento.Clonar();
        copia.Estado = EstadoMovimientoBanco.Anulado;
        copia.MotivoAnulacion = motivo.Trim();
        copia.FechaAnulacion = DateTime.Now;
        _movimientos.Update(copia);
        return copia;
    }

    // --- Saldos ---

    /// <summary>
    /// Lo que dice el libro: el saldo inicial más todo lo que entró y salió. Los anulados no
    /// cuentan (su <see cref="MovimientoBanco.Efecto"/> es cero).
    /// </summary>
    public decimal SaldoDeLibro(int cuentaId)
    {
        var inicial = _cuentas.GetById(cuentaId)?.SaldoInicial ?? 0m;
        return inicial + _movimientos.GetByCuenta(cuentaId).Sum(m => m.Efecto);
    }

    /// <summary>
    /// Lo que el banco ya confirmó: solo los movimientos conciliados. La diferencia contra
    /// <see cref="SaldoDeLibro"/> es lo que todavía está en camino — un cheque girado que nadie
    /// ha cobrado.
    /// </summary>
    public decimal SaldoConciliado(int cuentaId)
    {
        var inicial = _cuentas.GetById(cuentaId)?.SaldoInicial ?? 0m;
        return inicial + _movimientos.GetByCuenta(cuentaId)
            .Where(m => m.Estado == EstadoMovimientoBanco.Conciliado)
            .Sum(m => m.Efecto);
    }

    /// <summary>
    /// Saldo de libro de las cuentas activas, agrupado en su moneda de origen.
    /// </summary>
    public IReadOnlyList<ImporteMoneda> DisponiblePorMoneda()
    {
        var efectos = _movimientos.GetAll().Where(m => m.Estado != EstadoMovimientoBanco.Anulado)
            .GroupBy(m => m.CuentaId).ToDictionary(g => g.Key, g => g.Sum(m => m.Efecto));
        return ImportesPorMoneda.Agrupar(_cuentas.GetActivas().Select(c =>
            new ImporteMoneda(ImportesPorMoneda.Normalizar(c.Moneda), c.SaldoInicial + efectos.GetValueOrDefault(c.Id))));
    }

    internal CuentaBancaria ExigirCuentaActiva(int cuentaId)
    {
        if (_cuentas.GetById(cuentaId) is not { } cuenta)
            throw new InvalidOperationException("Seleccione la cuenta del movimiento.");

        if (!cuenta.Activa)
            throw new InvalidOperationException($"La cuenta {cuenta.Nombre} está cerrada.");

        return cuenta;
    }
}
