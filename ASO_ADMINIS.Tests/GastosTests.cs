using System.IO;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Tests;

/// <summary>Finanzas · Gastos varios y Reportes · Gastos, con todo en memoria.</summary>
public class GastosTests
{
    private readonly GastosEnMemoria _gastos = new();
    private readonly CuentasEnMemoria _cuentas = new();
    private readonly MovimientosEnMemoria _movimientos = new();
    private readonly TasasEnMemoria _tasas = new();
    private readonly FacturasProveedorEnMemoria _facturas = new();
    private readonly FuenteEnMemoria<ConceptoGastoFijo> _conceptos = new();

    private readonly CuentaBancaria _cuentaBs;
    private readonly CuentaBancaria _cuentaUsd;

    public GastosTests()
    {
        _cuentaBs = _cuentas.Add(new CuentaBancaria { Nombre = "Banco Bs", Moneda = "Bs" });
        _cuentaUsd = _cuentas.Add(new CuentaBancaria { Nombre = "Caja divisas", Moneda = "USD" });
        _tasas.Add(new TasaCambio { Fecha = DateTime.Today.AddDays(-10), Valor = 40m });
        _tasas.Add(new TasaCambio { Fecha = DateTime.Today.AddDays(-2), Valor = 45m });
    }

    private GastosVariosService Servicio() =>
        new(_gastos, new BancoService(_movimientos, _cuentas, new SesionTotal()), _tasas, new SesionTotal(), _conceptos);

    [Fact]
    public void El_pago_fijo_conserva_el_concepto_y_su_tasa_despues_de_desactivar_el_catalogo()
    {
        var servicio = Servicio();
        servicio.GuardarConcepto(new ConceptoGastoFijo { Nombre = "Alquiler", Categoria = "Local" });
        var concepto = Assert.Single(servicio.Conceptos());
        var borrador = Borrador(MonedaGasto.Bs, 100m, _cuentaBs.Id);
        borrador.ConceptoGastoFijoId = concepto.Id;
        servicio.Registrar(borrador, 1);

        concepto.Activo = false;
        concepto.Nombre = "Otro alquiler";
        servicio.GuardarConcepto(concepto);
        Assert.Throws<InvalidOperationException>(() => servicio.Registrar(borrador, 1));
        _tasas.Add(new TasaCambio { Fecha = DateTime.Today, Valor = 55m });

        var fila = Assert.Single(new ReporteGastosService(_facturas, _gastos, _movimientos, _cuentas, _tasas)
            .Filas(null, null));
        Assert.Equal(OrigenGasto.GastoFijo, fila.Origen);
        Assert.Equal("Alquiler", fila.Concepto);
        Assert.Equal(45m, fila.TasaBcv);
        Assert.Equal(100m, fila.MontoBs);
    }

    [Fact]
    public void Sin_tasa_en_la_fecha_se_permite_pago_en_bs_y_se_rechaza_usd()
    {
        var servicio = Servicio();
        var gasto = servicio.Registrar(Borrador(MonedaGasto.Bs, 100m, diasAtras: 15), 1);
        Assert.Null(gasto.TasaBcvPago);
        Assert.Equal(100m, gasto.MontoBs);
        Assert.Throws<InvalidOperationException>(() =>
            servicio.Registrar(Borrador(MonedaGasto.Usd, 10m, diasAtras: 15), 1));
    }

    [Fact]
    public void Proveedor_guarda_fecha_valor_y_congelacion_del_pago_en_divisas()
    {
        var sesion = new SesionTotal();
        var abonos = new FuenteEnMemoria<AbonoProveedor>();
        var servicio = new CuentasPorPagarService(_facturas, new BancoService(_movimientos, _cuentas, sesion),
            sesion, _tasas, abonos);
        var factura = _facturas.Add(new FacturaProveedor { Monto = 10m, Estado = EstadoFacturaProveedor.Pendiente });
        var fecha = DateTime.Today.AddDays(-5);
        var pagada = servicio.RegistrarAbono(factura.Id, new AsientoBanco(_cuentaUsd.Id, fecha, ""), 0m,
            saldar: true, MonedaGasto.Usd, 1);

        Assert.Equal(fecha, pagada.FechaPago);
        var abono = Assert.Single(abonos.GetAll());
        Assert.Equal(40m, abono.TasaBcv);
        Assert.Equal(400m, abono.MontoBs);
        Assert.Equal(MonedaGasto.Usd, abono.MonedaPago);
        Assert.Equal(fecha, Assert.Single(_movimientos.GetAll()).Fecha);
    }

    [Fact]
    public void El_csv_exporta_las_filas_recibidas_y_su_total_con_formato_venezolano()
    {
        var fila = new FilaGasto(new DateTime(2026, 12, 1), OrigenGasto.GastoFijo, "Local",
            "Dueño; arrendador", "GAS-1", "Alquiler", "US$", 10m, 450.50m, 1, 45.05m);
        var ruta = Path.GetTempFileName();
        try
        {
            ReporteGastosService.ExportarCsv([fila], ruta);
            var filas = File.ReadAllLines(ruta);
            Assert.Equal(3, filas.Length);
            Assert.Contains("\"Dueño; arrendador\"", filas[1]);
            Assert.EndsWith(";10,00;45,0500;450,50", filas[1]);
            Assert.EndsWith(";450,50", filas[2]);
        }
        finally
        {
            File.Delete(ruta);
        }
    }

    private static GastoVario Borrador(MonedaGasto moneda, decimal monto, int? cuentaId = null, int diasAtras = 0) => new()
    {
        Fecha = DateTime.Today.AddDays(-diasAtras),
        Categoria = "Servicios públicos",
        Concepto = "Recibo de luz de octubre",
        Moneda = moneda,
        Monto = monto,
        CuentaId = cuentaId
    };

    [Fact]
    public void Gasto_en_dolares_congela_la_tasa_de_su_fecha_y_el_monto_en_bs()
    {
        var gasto = Servicio().Registrar(Borrador(MonedaGasto.Usd, 10m, diasAtras: 5), usuarioId: 1);

        Assert.Equal("GAS-000001", gasto.Numero);
        Assert.Equal(40m, gasto.TasaCambio);   // la vigente hace 5 días, no la última
        Assert.Equal(400m, gasto.MontoBs);
    }

    [Fact]
    public void Gasto_en_efectivo_no_toca_el_banco()
    {
        Servicio().Registrar(Borrador(MonedaGasto.Bs, 150m), usuarioId: 1);

        Assert.Empty(_movimientos.GetAll());
    }

    [Fact]
    public void Gasto_desde_una_cuenta_crea_su_asiento_y_anularlo_lo_anula()
    {
        var servicio = Servicio();
        var gasto = servicio.Registrar(Borrador(MonedaGasto.Usd, 20m, _cuentaUsd.Id), usuarioId: 1);

        var asiento = Assert.Single(_movimientos.GetAll());
        Assert.Equal(OrigenMovimiento.GastoVario, asiento.Origen);
        Assert.Equal(gasto.Id, asiento.OrigenId);
        Assert.Equal(20m, asiento.Monto);
        Assert.Equal(TipoMovimientoBanco.Salida, asiento.Tipo);

        servicio.Anular(gasto, "Cargado dos veces");

        Assert.Equal(EstadoGastoVario.Anulado, _gastos.GetById(gasto.Id)!.Estado);
        Assert.Equal(EstadoMovimientoBanco.Anulado, Assert.Single(_movimientos.GetAll()).Estado);
    }

    [Fact]
    public void Una_cuenta_de_otra_moneda_se_rechaza()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Servicio().Registrar(Borrador(MonedaGasto.Usd, 20m, _cuentaBs.Id), usuarioId: 1));

        Assert.Contains("no es en US$", ex.Message);
        Assert.Empty(_gastos.GetAll());
    }

    [Fact]
    public void Si_el_asiento_falla_se_retira_el_gasto()
    {
        // El gasto y su asiento van en una sola unidad de trabajo: si el asiento falla, el rollback
        // se lleva el gasto. (La transacción real de SQL la prueban las pruebas de integración.)
        using var _ = UnidadDeTrabajo.Usar(new TransaccionEnMemoria(_gastos, _movimientos));
        _movimientos.Fallar = true;

        Assert.Throws<InvalidOperationException>(() =>
            Servicio().Registrar(Borrador(MonedaGasto.Bs, 50m, _cuentaBs.Id), usuarioId: 1));

        Assert.Empty(_gastos.GetAll());
    }

    [Fact]
    public void El_reporte_suma_proveedores_y_gastos_varios_en_bs()
    {
        var servicio = Servicio();
        servicio.Registrar(Borrador(MonedaGasto.Bs, 100m), usuarioId: 1);
        servicio.Registrar(Borrador(MonedaGasto.Usd, 10m, diasAtras: 1), usuarioId: 1);     // 450 Bs
        var anulado = servicio.Registrar(Borrador(MonedaGasto.Bs, 999m), usuarioId: 1);
        servicio.Anular(anulado, "Error");

        // Factura pagada desde la cuenta en US$ hace 1 día: 30 US$ × 45 = 1.350 Bs.
        var factura = _facturas.Add(new FacturaProveedor
        {
            ProveedorNombre = "Pinturas, C.A.",
            Monto = 30m,
            Estado = EstadoFacturaProveedor.Pagada,
            FechaPago = DateTime.Today.AddDays(-1)
        });
        _movimientos.Add(new MovimientoBanco
        {
            CuentaId = _cuentaUsd.Id,
            Origen = OrigenMovimiento.FacturaProveedor,
            OrigenId = factura.Id,
            Monto = 30m
        });

        // Una factura pendiente es deuda, no gasto.
        _facturas.Add(new FacturaProveedor { Monto = 500m, Estado = EstadoFacturaProveedor.Pendiente });

        var filas = new ReporteGastosService(_facturas, _gastos, _movimientos, _cuentas, _tasas)
            .Filas(DateTime.Today.AddDays(-30), DateTime.Today);

        Assert.Equal(3, filas.Count);
        Assert.Equal(1350m, filas.Single(f => f.Origen == OrigenGasto.Proveedor).MontoBs);
        Assert.Equal(550m, filas.Where(f => f.Origen == OrigenGasto.GastoVario).Sum(f => f.MontoBs));
    }
}
