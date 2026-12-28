using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Tests;

public sealed class OperacionesVentaTests
{
    private readonly VentasEnMemoria _ventas = new();
    private readonly FuenteEnMemoria<ReembolsoVenta> _reembolsos = new();
    private readonly FuenteEnMemoria<MovimientoCashea> _cashea = new();
    private readonly Escenario.Montaje _montaje;
    private readonly TurnosService _turnos;
    private readonly OperacionesVentaService _servicio;

    public OperacionesVentaTests()
    {
        _montaje = Escenario.Montar(_ventas);
        _turnos = new TurnosService(_montaje.TurnosFuente, _ventas, _montaje.Sesion, _montaje.CobrosFuente, _reembolsos);
        _servicio = new OperacionesVentaService(_ventas, _reembolsos, _cashea, _montaje.Banco, _turnos,
            _montaje.CuentasPorCobrar, _montaje.TasasFuente, _montaje.Sesion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cashea_factura_una_ode_sin_duplicar_el_cobro_ni_la_salida(bool contingencia)
    {
        var ordenes = new FuenteEnMemoria<OrdenCashea>();
        var ventas = new VentasEnMemoria();
        var montaje = Escenario.Montar(ventas, ordenesCashea: ordenes);
        var servicio = montaje.Ventas;
        var borrador = Escenario.Borrador();
        borrador.Tipo = TipoDocumentoVenta.OrdenEntrega;
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "litro", 1, 5m)];
        borrador.Pagos =
        [
            new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 50m },
            new VentaPago { Metodo = MetodoPago.Cashea, MontoBs = 150m, Referencia = "ODE-CASHEA" }
        ];
        var orden = servicio.RegistrarOrdenEntrega(servicio.ConfirmarOrdenCashea(borrador, 50m, 150m), 1);
        Assert.Null(Assert.Single(ordenes.GetAll()).FacturaId);
        Assert.Single(montaje.Salidas.GetAll());
        Assert.Throws<InvalidOperationException>(() => servicio.EmitirOrdenCashea("ODE-CASHEA", 1));

        var diferencia = new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 32m };
        var papel = contingencia
            ? new VentasService.DatosContingencia("Serie A 000001", "00-000001", DateTime.Now, "Avería de la máquina")
            : null;
        var factura = servicio.EmitirOrdenCashea("ODE-CASHEA", 1, diferencia: diferencia, contingencia: papel);
        Assert.Equal(orden.Id, factura.DocumentoAfectadoId);
        Assert.Equal(232m, factura.Total);
        Assert.Equal(32m, Assert.Single(factura.PagosDelDocumento).MontoBs);
        Assert.Equal(contingencia, factura.EnContingencia);
        Assert.Single(montaje.Salidas.GetAll());
        Assert.Equal(82m, montaje.Turnos.Esperado(montaje.Turnos.TurnoParaFacturar()!).Bs);
        Assert.Equal(factura.Id, Assert.Single(ordenes.GetAll()).FacturaId);
        Assert.Throws<InvalidOperationException>(() => servicio.EmitirOrdenCashea("ODE-CASHEA", 1));
    }

    private Venta Nota(Venta factura, decimal cantidad = 1m) =>
        _montaje.Ventas.EmitirNotaCredito(factura, [(factura.Lineas[0], cantidad)], "Devolución", 1);

    [Fact]
    public void Cashea_requiere_confirmacion_para_una_ode_y_las_existentes_pueden_liquidarse()
    {
        var borrador = Escenario.Borrador();
        borrador.Pagos[0].MontoBs = 100m;
        borrador.Pagos.Add(new VentaPago { Metodo = MetodoPago.Cashea, MontoBs = 300m, Referencia = "CAS-ODE" });
        var error = Assert.Throws<InvalidOperationException>(() => _montaje.Ventas.RegistrarOrdenEntrega(borrador, 1));
        Assert.Contains("Confirme la orden en la ventana de Cashea", error.Message);
        Assert.Empty(_ventas.GetAll());

        borrador.Tipo = TipoDocumentoVenta.OrdenEntrega;
        borrador.Numero = "ODE-000001";
        _montaje.Ventas.Preparar(borrador);
        var orden = _ventas.Add(borrador);
        var cuenta = _montaje.CuentasBancariasFuente.Add(new CuentaBancaria { Nombre = "Banco", Moneda = "Bs" });

        Assert.Equal(orden.Numero, Assert.Single(_servicio.SaldosCashea()).Factura.NumeroComercial);
        _servicio.RegistrarCashea(orden.Id, null, DateTime.Today, "LIQ-ODE", 300m, 10m, cuenta.Id);

        Assert.Equal(290m, Assert.Single(_montaje.MovimientosBancoFuente.GetAll()).Monto);
        Assert.Equal(0m, Assert.Single(_servicio.SaldosCashea()).Pendiente);
    }

    [Fact]
    public void Cashea_registra_neto_y_reparte_el_ajuste_entre_pendiente_y_compensado()
    {
        var borrador = Escenario.Borrador();
        borrador.Pagos[0].MontoBs = 100m;
        borrador.Pagos.Add(new VentaPago { Metodo = MetodoPago.Cashea, MontoBs = 300m, Referencia = "CAS-123" });
        var factura = _montaje.Ventas.EmitirFactura(borrador, 1);
        var cuenta = _montaje.CuentasBancariasFuente.Add(new CuentaBancaria { Nombre = "Banco", Moneda = "Bs" });

        _servicio.RegistrarCashea(factura.Id, null, DateTime.Today, "LIQ-1", 200m, 10m, cuenta.Id);
        var asiento = Assert.Single(_montaje.MovimientosBancoFuente.GetAll());
        Assert.Equal(190m, asiento.Monto);
        Assert.Throws<InvalidOperationException>(() => _servicio.RegistrarCashea(factura.Id, null,
            DateTime.Today, "liq-1", 10m, 0m, cuenta.Id));

        var nota = Nota(factura, 0.5m);
        Assert.Equal(50m, _servicio.DisponibleReembolso(nota.Id));
        Assert.Equal(150m, _servicio.AjustePendiente(nota.Id));
        _servicio.RegistrarCashea(factura.Id, nota.Id, DateTime.Today, "REV-1", 150m, 0m, null);

        var saldo = Assert.Single(_servicio.SaldosCashea());
        Assert.Equal(0m, saldo.Pendiente);
        Assert.Equal(0m, saldo.AjustesPendientes);
        Assert.Equal(50m, saldo.Compensado);
        Assert.Single(_montaje.MovimientosBancoFuente.GetAll());
    }

    [Fact]
    public void Reembolso_efectivo_usd_usa_tasa_y_modifica_arqueo_hasta_anularlo()
    {
        var borrador = Escenario.Borrador();
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoDivisa, MontoDivisa = 10m }];
        var nota = Nota(_montaje.Ventas.EmitirFactura(borrador, 1));
        _servicio.RegistrarReembolso(nota.Id, DateTime.Today, MonedaGasto.Usd, 4m, null, "", "Devolución");
        var reembolso = Assert.Single(_servicio.Reembolsos(nota.Id));
        Assert.Equal(40m, reembolso.TasaBcv);
        Assert.Equal(160m, reembolso.MontoBs);
        Assert.Equal(6m, _turnos.Esperado(_turnos.TurnoAbierto()!).Divisa);
        Assert.Equal(240m, _servicio.DisponibleReembolso(nota.Id));

        _servicio.AnularReembolso(reembolso.Id, "Errado");
        Assert.Equal(10m, _turnos.Esperado(_turnos.TurnoAbierto()!).Divisa);
        Assert.Equal(400m, _servicio.DisponibleReembolso(nota.Id));
    }

    [Fact]
    public void En_credito_la_nota_primero_reduce_la_deuda_y_el_reembolso_consume_el_saldo_a_favor()
    {
        var borrador = Escenario.Borrador();
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaVencimientoCredito = DateTime.Today.AddDays(10);
        borrador.Pagos[0].MontoBs = 150m;
        Escenario.AutorizarCredito(_montaje.Ventas, borrador);
        var factura = _montaje.Ventas.EmitirFactura(borrador, 1);
        var nota = Nota(factura);
        Assert.Equal(150m, _servicio.DisponibleReembolso(nota.Id));
        _servicio.RegistrarReembolso(nota.Id, DateTime.Today, MonedaGasto.Bs, 50m, null, "", "Parcial");
        Assert.Equal(-100m, _montaje.CuentasPorCobrar.DeLaFactura(factura.Id)!.SaldoBs);
        Assert.Equal(100m, _servicio.DisponibleReembolso(nota.Id));
    }

    [Fact]
    public void Si_falla_el_egreso_bancario_no_queda_reembolso()
    {
        var factura = _montaje.Ventas.EmitirFactura(Escenario.Borrador(), 1);
        var nota = Nota(factura);
        var cuenta = _montaje.CuentasBancariasFuente.Add(new CuentaBancaria { Nombre = "Banco", Moneda = "Bs" });
        _montaje.MovimientosBancoFuente.Fallar = true;
        using var transaccion = UnidadDeTrabajo.Usar(new TransaccionEnMemoria(_reembolsos, _montaje.MovimientosBancoFuente));

        Assert.Throws<InvalidOperationException>(() => _servicio.RegistrarReembolso(nota.Id, DateTime.Today,
            MonedaGasto.Bs, 50m, cuenta.Id, "DEV-01", "Devolución"));
        Assert.Empty(_servicio.Reembolsos(nota.Id));
        Assert.Equal(400m, _servicio.DisponibleReembolso(nota.Id));
    }
}
