using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Tests;

public sealed class ComprasBancoCreditoTests
{
    [Fact]
    public void Abonos_en_dos_monedas_generan_egresos_y_el_libro_no_duplica_el_pago_final()
    {
        var facturas = new FacturasProveedorEnMemoria();
        var abonos = new FuenteEnMemoria<AbonoProveedor>();
        var bancos = new CuentasEnMemoria();
        var movimientos = new MovimientosEnMemoria();
        var tasas = new TasasEnMemoria();
        var sesion = new SesionTotal();
        var banco = new BancoService(movimientos, bancos, sesion);
        var pagar = new CuentasPorPagarService(facturas, banco, sesion, tasas, abonos);
        var hoy = DateTime.Today;
        var ayer = hoy.AddDays(-1);
        tasas.Add(new TasaCambio { Fecha = ayer, Valor = 40m });
        tasas.Add(new TasaCambio { Fecha = hoy, Valor = 50m });
        var bs = bancos.Add(new CuentaBancaria { Nombre = "Bolívares", Moneda = "VES" });
        var usd = bancos.Add(new CuentaBancaria { Nombre = "Divisas", Moneda = "USD" });
        var factura = facturas.Add(new FacturaProveedor { Monto = 10m, FechaEmision = ayer, NumeroDocumento = "F-1" });
        var asiento = new AsientoBanco(bs.Id, ayer, "T-1");
        Assert.Throws<InvalidOperationException>(() => pagar.RegistrarAbono(factura.Id, asiento, 200m, false, null, 1));
        var parcial = pagar.RegistrarAbono(factura.Id, asiento, 200m, false, MonedaGasto.Usd, 1);
        Assert.Equal(5m, parcial.Saldo);
        Assert.False(pagar.PuedeEditar(parcial));
        Assert.Throws<InvalidOperationException>(() => pagar.Anular(parcial, "Error"));
        var reporte = new ReporteGastosService(facturas, new GastosEnMemoria(), movimientos, bancos, tasas, abonos);
        Assert.Equal(200m, Assert.Single(reporte.Filas(ayer, ayer)).MontoBs);

        var saldada = pagar.RegistrarAbono(factura.Id, new AsientoBanco(usd.Id, hoy, "T-2"), 0m, true, null, 1, 5m);
        Assert.Equal(EstadoFacturaProveedor.Pagada, saldada.Estado);
        Assert.Equal(2, reporte.Filas(ayer, hoy).Count);
        Assert.Equal(450m, reporte.Filas(ayer, hoy).Sum(f => f.MontoBs));
        var segundo = pagar.Abonos(factura.Id)[0];
        pagar.AnularAbono(segundo.Id, "Duplicado", 1);
        Assert.Equal(5m, facturas.GetById(factura.Id)!.Saldo);
        Assert.Single(reporte.Filas(ayer, hoy));
        Assert.Equal(EstadoMovimientoBanco.Anulado,
            Assert.Single(movimientos.GetByOrigen(OrigenMovimiento.AbonoProveedor, segundo.Id)).Estado);
    }

    [Fact]
    public void Saldar_redondea_el_pago_sin_crear_un_saldo_residual()
    {
        var c = CuentasPorPagarService.Cotizar(505m, MonedaGasto.Bs, MonedaGasto.Usd, 0m, true, 30m);
        Assert.Equal(16.83m, c.MontoPago);
        Assert.Equal(505m, c.MontoAplicado);
        Assert.Equal(504.90m, c.MontoBs);
        Assert.Throws<InvalidOperationException>(() =>
            CuentasPorPagarService.Cotizar(10m, MonedaGasto.Usd, MonedaGasto.Bs, 100m, false, null));
    }

    [Fact]
    public void Banco_separa_monedas_y_solo_consolida_cuando_hay_tasa_compatible()
    {
        var cuentas = new CuentasEnMemoria();
        cuentas.Add(new CuentaBancaria { Moneda = "VES", SaldoInicial = 200m });
        cuentas.Add(new CuentaBancaria { Moneda = "Bs", SaldoInicial = 150m });
        cuentas.Add(new CuentaBancaria { Moneda = "USD", SaldoInicial = 8m });
        cuentas.Add(new CuentaBancaria { Moneda = "US$", SaldoInicial = 2m });
        var banco = new BancoService(new MovimientosEnMemoria(), cuentas, new SesionTotal());
        var saldos = banco.DisponiblePorMoneda();
        Assert.Equal(350m, saldos.Single(s => s.Moneda == "Bs").Importe);
        Assert.Equal(10m, saldos.Single(s => s.Moneda == "US$").Importe);
        Assert.Null(ImportesPorMoneda.EquivalenteBs(saldos, null));
        var tasa = new TasaCambio { Fecha = DateTime.Today, Valor = 40m };
        Assert.Equal(750m, ImportesPorMoneda.EquivalenteBs(saldos, tasa));
        cuentas.Add(new CuentaBancaria { Moneda = "EUR", SaldoInicial = 1m });
        Assert.Null(ImportesPorMoneda.EquivalenteBs(banco.DisponiblePorMoneda(), tasa));
    }

    [Fact]
    public void Cuotas_mensuales_ajustan_fin_de_mes_y_reparten_los_cobros_desde_la_mas_antigua()
    {
        var cuenta = new CuentaPorCobrar
        {
            TotalFacturaBs = 110m, PagoInicialBs = 10m, SaldoBs = 45m,
            FechaPrimeraCuota = new DateTime(2026, 1, 31), NumeroCuotas = 3
        };
        var cuotas = PlanCuotasCredito.Cuotas(cuenta, []);
        Assert.Equal(new[] { 33.33m, 33.33m, 33.34m }, cuotas.Select(c => c.ImporteBs));
        Assert.Equal(new[] { 0m, 11.66m, 33.34m }, cuotas.Select(c => c.SaldoBs));
        Assert.Equal(new DateTime(2026, 2, 28), cuotas[1].Vence);
        Assert.Equal(new DateTime(2026, 3, 31), cuotas[2].Vence);
    }

    [Fact]
    public void Factura_en_cuotas_reproyecta_notas_y_anulacion_de_cobro()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaVencimientoCredito = DateTime.Today.AddDays(10);
        borrador.NumeroCuotas = 2;
        borrador.FrecuenciaCuotas = FrecuenciaCuotas.Semanal;
        borrador.Pagos[0].MontoBs = 100m;
        var factura = montaje.Ventas.EmitirFactura(Escenario.AutorizarCredito(montaje.Ventas, borrador), 1);
        var servicio = montaje.CuentasPorCobrar;
        var cuenta = servicio.DeLaFactura(factura.Id)!;
        Assert.Equal(DateTime.Today.AddDays(17), factura.FechaVencimientoCredito);
        Assert.Equal(new[] { 150m, 150m }, servicio.Cuotas(cuenta).Select(c => c.SaldoBs));

        var recibo = servicio.RegistrarCobro(cuenta, new CobroCliente
        {
            MontoBs = 80m, Fecha = DateTime.Today, Metodo = MetodoPago.EfectivoBs
        }, 1);
        montaje.Ventas.EmitirNotaCredito(factura, [(factura.Lineas[0], 0.25m)], "Devolución", 1);
        montaje.Ventas.EmitirNotaDebito(factura, [("Cargo adicional", 25m, TipoAlicuota.Exento)], "Cargo", 1);
        var antes = servicio.Cuotas(servicio.DeLaFactura(factura.Id)!);
        Assert.Equal(new[] { 0m, 0m, 145m }, antes.Select(c => c.SaldoBs));
        servicio.AnularCobro(recibo, "Error", 1);
        var actual = servicio.DeLaFactura(factura.Id)!;
        Assert.Equal(new[] { 0m, 75m, 150m }, servicio.Cuotas(actual).Select(c => c.SaldoBs));
        Assert.Equal(actual.SaldoBs, servicio.Cuotas(actual).Sum(c => c.SaldoBs));
    }

    [Fact]
    public void Aplicar_saldo_afavor_cambia_ambas_cuentas_y_revertir_reabre_la_deuda()
    {
        var aplicaciones = new FuenteEnMemoria<AplicacionSaldoCliente>();
        var montaje = Escenario.Montar(new VentasEnMemoria(), aplicaciones: aplicaciones);
        var cuentas = montaje.CuentasPorCobrarFuente;
        var origen = cuentas.Add(new CuentaPorCobrar { ClienteId = 1, SaldoBs = -100m, NumeroFactura = "F1" });
        var destino = cuentas.Add(new CuentaPorCobrar { ClienteId = 1, SaldoBs = 70m, NumeroFactura = "F2" });
        var otro = cuentas.Add(new CuentaPorCobrar { ClienteId = 2, SaldoBs = 70m });
        var servicio = montaje.CuentasPorCobrar;
        Assert.Throws<InvalidOperationException>(() => servicio.AplicarSaldo(origen.Id, otro.Id, 20m, 1));
        servicio.AplicarSaldo(origen.Id, destino.Id, 70m, 1);
        Assert.Equal(-30m, cuentas.GetById(origen.Id)!.SaldoBs);
        Assert.Equal(0m, cuentas.GetById(destino.Id)!.SaldoBs);
        Assert.Equal(70m, Assert.Single(servicio.Movimientos(origen.Id)).EfectoBs);
        Assert.Equal(-70m, Assert.Single(servicio.Movimientos(destino.Id)).EfectoBs);
        var aplicacion = Assert.Single(servicio.Aplicaciones(origen.Id));
        servicio.RevertirSaldo(aplicacion.Id, "Error", 1);
        Assert.Equal(-100m, cuentas.GetById(origen.Id)!.SaldoBs);
        Assert.Equal(70m, cuentas.GetById(destino.Id)!.SaldoBs);
        Assert.Empty(montaje.MovimientosBancoFuente.GetAll());
    }
}
