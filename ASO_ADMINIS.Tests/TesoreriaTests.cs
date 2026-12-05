using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Tests;

public sealed class TesoreriaTests
{
    private readonly TurnosEnMemoria _turnos = new();
    private readonly VentasEnMemoria _ventas = new();
    private readonly CobrosClientesEnMemoria _cobros = new();
    private readonly FuenteEnMemoria<EntregaEfectivo> _entregas = new();
    private readonly FuenteEnMemoria<IngresoTesoreria> _ingresos = new();
    private readonly FuenteEnMemoria<AsignacionTurnoPunto> _asignaciones = new();
    private readonly MovimientosEnMemoria _movimientos = new();
    private readonly CuentasEnMemoria _cuentas = new();
    private readonly BancoService _banco;
    private readonly TesoreriaService _tesoreria;
    private readonly CuentaBancaria _cuenta;

    public TesoreriaTests()
    {
        var sesion = new SesionTotal();
        _cuenta = _cuentas.Add(new CuentaBancaria { Nombre = "Banco Bs", Moneda = "Bs" });
        _banco = new BancoService(_movimientos, _cuentas, sesion);
        _tesoreria = new TesoreriaService(_turnos, _ventas, _cobros, _entregas, _ingresos, _movimientos, _banco, sesion, _asignaciones);
    }

    [Fact]
    public void Banco_divide_los_pagos_del_turno_por_cuenta_y_respeta_el_destino_anterior()
    {
        var otraCuenta = _cuentas.Add(new CuentaBancaria { Moneda = "Bs", Nombre = "Otro banco" });
        var divisas = _cuentas.Add(new CuentaBancaria { Moneda = "USD", Nombre = "Banco USD" });
        var turno = TurnoCerrado(0m);
        Factura(1, MetodoPago.Debito, 100m, conCuenta: false, turnoId: turno.Id);
        Factura(2, MetodoPago.Credito, 120m, conCuenta: false, turnoId: turno.Id);
        Factura(3, MetodoPago.Debito, 50m, turnoId: turno.Id);

        var fondos = _tesoreria.FondosPendientes();
        var editor = new IngresoTesoreriaEditorViewModel(fondos.Single(f => f.OrigenId == 2), fondos, _banco.CuentasActivas());
        Assert.Null(editor.Cuenta);
        Assert.DoesNotContain(editor.Cuentas, c => c.Id == divisas.Id);
        Assert.Empty(editor.Aplicaciones());
        editor.Cuenta = editor.Cuentas.Single(c => c.Id == otraCuenta.Id);
        Assert.DoesNotContain(editor.Filas, f => f.Fondo.OrigenId == 3);
        editor.Filas.Single(f => f.Fondo.OrigenId == 2).Incluida = true;
        editor.Referencia = "LIQ-02";
        var segundo = _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto, editor.Datos, 5m, editor.Aplicaciones());
        Assert.Equal(115m, segundo.Monto);
        Assert.Equal("LIQ-02", segundo.Referencia);
        Assert.Equal(115m, _banco.SaldoDeLibro(otraCuenta.Id));
        Assert.Equal(150m, _tesoreria.FondosPendientes().Sum(f => f.Monto));

        var legado = Aplicacion(OrigenFondos.PagoFactura, 3, 50m);
        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto,
            Datos("OTRA") with { CuentaId = otraCuenta.Id }, 0m, [legado]));
        var primero = _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto, Datos("LIQ-01"), 10m,
            [Aplicacion(OrigenFondos.PagoFactura, 1, 100m), legado]);
        Assert.Equal(140m, primero.Monto);
        Assert.Equal(140m, _banco.SaldoDeLibro(_cuenta.Id));
        Assert.Empty(_tesoreria.FondosPendientes());
    }

    [Fact]
    public void Dos_turnos_financian_un_deposito_parcial_y_anularlo_devuelve_lo_aplicado()
    {
        var primero = TurnoCerrado(650m);
        var segundo = TurnoCerrado(200m);
        var entrega = _tesoreria.RegistrarEntrega(primero.Id, MonedaGasto.Bs, 600m);
        var otra = _tesoreria.RegistrarEntrega(segundo.Id, MonedaGasto.Bs, 200m);
        Assert.Equal(50m, entrega.FondoRetenido);
        Assert.Empty(_tesoreria.Entregas());
        Assert.Empty(_movimientos.GetAll());
        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarEntrega(primero.Id, MonedaGasto.Bs, 10m));

        var asiento = _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.Deposito, Datos("DEP-01"), 0m,
            [Aplicacion(OrigenFondos.EntregaTurno, entrega.Id, 400m), Aplicacion(OrigenFondos.EntregaTurno, otra.Id, 200m)]);
        Assert.Equal(600m, _banco.SaldoDeLibro(_cuenta.Id));
        Assert.Equal(0m, _banco.SaldoConciliado(_cuenta.Id));
        Assert.Equal(200m, Assert.Single(_tesoreria.FondosPendientes()).Monto);
        Assert.Contains($"Turno Nº {primero.Id}", _tesoreria.Detalle(asiento));
        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.Deposito,
            Datos("DEP-02"), 0m, [Aplicacion(OrigenFondos.EntregaTurno, entrega.Id, 201m)]));

        var conciliado = _banco.Conciliar(asiento, 1);
        Assert.Throws<InvalidOperationException>(() => _banco.Anular(conciliado, "Prueba"));
        _banco.Anular(_banco.Desconciliar(conciliado), "Prueba");
        Assert.Equal(800m, _tesoreria.FondosPendientes().Sum(f => f.Monto));
        Assert.Equal(0m, _banco.SaldoDeLibro(_cuenta.Id));
    }

    [Fact]
    public void El_lote_reune_pago_de_factura_y_recibo_y_guarda_el_neto()
    {
        var turno = TurnoCerrado(0m);
        Factura(1, MetodoPago.Debito, 400m, turnoId: turno.Id);
        var recibo = _cobros.Add(new CobroCliente
        {
            Metodo = MetodoPago.Credito, Fecha = DateTime.Today, MontoBs = 100m, CuentaBancariaId = _cuenta.Id, TurnoId = turno.Id
        });
        Assert.Equal(500m, _tesoreria.FondosPendientes().Sum(f => f.Monto));
        var aplicaciones = new[] { Aplicacion(OrigenFondos.PagoFactura, 1, 400m), Aplicacion(OrigenFondos.ReciboCliente, recibo.Id, 100m) };
        var otraCuenta = _cuentas.Add(new CuentaBancaria { Moneda = "Bs", Nombre = "Otra cuenta" });
        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto,
            Datos("POS") with { CuentaId = otraCuenta.Id }, 10m, aplicaciones));

        var asiento = _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto, Datos("POS"), 10m, aplicaciones);
        Assert.Equal(490m, asiento.Monto);
        Assert.Equal(10m, Assert.Single(_ingresos.GetAll()).Comision);
        Assert.True(_tesoreria.ReciboLiquidado(recibo.Id));
        Assert.Empty(_tesoreria.FondosPendientes());
    }

    [Fact]
    public void Se_rechazan_turnos_mezclados_y_los_pagos_sin_turno_se_pueden_asignar()
    {
        var primero = TurnoCerrado(0m);
        var segundo = TurnoCerrado(0m);
        Factura(1, MetodoPago.Debito, 100m, turnoId: primero.Id);
        Factura(2, MetodoPago.Credito, 20m, turnoId: segundo.Id);
        Factura(3, MetodoPago.Debito, 30m);
        var uno = Aplicacion(OrigenFondos.PagoFactura, 1, 100m);
        var dos = Aplicacion(OrigenFondos.PagoFactura, 2, 20m);
        var sinTurno = Aplicacion(OrigenFondos.PagoFactura, 3, 30m);

        Assert.Throws<InvalidOperationException>(() => Liquidar([uno, dos], "MIXTO"));
        Assert.Throws<InvalidOperationException>(() => Liquidar([sinTurno], "SIN-TURNO"));
        Assert.Empty(_movimientos.GetAll());
        Assert.Equal(3, _tesoreria.FondosPendientes().Count);

        _tesoreria.AsignarTurnoPunto(sinTurno.Origen, sinTurno.OrigenId, primero.Id);
        var asiento = Liquidar([uno, sinTurno], "CIERRE-1");
        Assert.Equal(130m, asiento.Monto);
        Assert.Contains($"Turno Nº {primero.Id}", _tesoreria.Detalle(asiento));
        Assert.Equal(segundo.Id, Assert.Single(_tesoreria.FondosPendientes()).TurnoId);
        Assert.Equal(20m, Liquidar([dos], "CIERRE-2").Monto);

        MovimientoBanco Liquidar(IReadOnlyList<AplicacionIngresoTesoreria> pagos, string referencia) =>
            _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.LiquidacionPunto, Datos(referencia), 0m, pagos);
    }

    [Fact]
    public void Un_abono_anterior_conciliado_se_vincula_sin_sumar_otra_entrada()
    {
        Factura(1, MetodoPago.Transferencia, 110m, conCuenta: false);
        var manual = _movimientos.Add(new MovimientoBanco
        {
            CuentaId = _cuenta.Id, Fecha = DateTime.Today, Monto = 110m, Referencia = "TR-01",
            Tipo = TipoMovimientoBanco.Entrada, Estado = EstadoMovimientoBanco.Conciliado
        });
        var aplicaciones = new[] { Aplicacion(OrigenFondos.PagoFactura, 1, 110m) };
        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.AbonoDirecto,
            Datos("TR-01"), 0m, aplicaciones));
        var vinculado = _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.AbonoDirecto,
            Datos("TR-01"), 0m, aplicaciones, vincularExistente: true);

        Assert.Equal(manual.Id, vinculado.Id);
        Assert.Equal(EstadoMovimientoBanco.Conciliado, vinculado.Estado);
        Assert.Equal(110m, _banco.SaldoConciliado(_cuenta.Id));
        Assert.Empty(_tesoreria.FondosPendientes());
    }

    [Fact]
    public void Un_asiento_fallido_conserva_el_abono_pendiente()
    {
        Factura(1, MetodoPago.PagoMovil, 70m);
        using var unidad = UnidadDeTrabajo.Usar(new TransaccionEnMemoria(_movimientos, _ingresos));
        _movimientos.Fallar = true;

        Assert.Throws<InvalidOperationException>(() => _tesoreria.RegistrarIngreso(TipoIngresoTesoreria.AbonoDirecto,
            Datos("PM-01"), 0m, [Aplicacion(OrigenFondos.PagoFactura, 1, 70m)]));
        Assert.Empty(_ingresos.GetAll());
        Assert.Equal(70m, Assert.Single(_tesoreria.FondosPendientes()).Monto);
    }

    private Turno TurnoCerrado(decimal monto) => _turnos.Add(new Turno
    {
        Estado = EstadoTurno.Cerrado, Apertura = DateTime.Today, Cierre = DateTime.Now, CajaCodigo = "CAJA-01", ContadoBs = monto
    });

    private void Factura(int pagoId, MetodoPago metodo, decimal monto, bool conCuenta = true, int? turnoId = null) => _ventas.Add(new Venta
    {
        Numero = $"VTA-{pagoId}", Fecha = DateTime.Today, Tipo = TipoDocumentoVenta.Factura, TurnoId = turnoId,
        Pagos = [new VentaPago { Id = pagoId, Metodo = metodo, MontoBs = monto, CuentaBancariaId = conCuenta ? _cuenta.Id : null }]
    });

    private AsientoBanco Datos(string referencia) => new(_cuenta.Id, DateTime.Today, referencia);

    private static AplicacionIngresoTesoreria Aplicacion(OrigenFondos origen, int id, decimal monto) =>
        new() { Origen = origen, OrigenId = id, Monto = monto };
}
