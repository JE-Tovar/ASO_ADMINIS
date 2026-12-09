using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Tests;

public class VentasServiceTests
{
    [Fact]
    public void La_venta_y_la_contingencia_registran_punto_sin_cuenta_bancaria_ni_referencia()
    {
        var servicio = Escenario.Servicio(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Pagos =
        [
            new VentaPago { Metodo = MetodoPago.Debito, MontoBs = 200m },
            new VentaPago { Metodo = MetodoPago.Credito, MontoBs = 200m }
        ];
        var factura = servicio.EmitirFactura(borrador, 1);
        borrador.Pagos[0].Referencia = "POS-ANTERIOR";
        borrador.Pagos[0].CuentaBancariaId = 99;
        var orden = servicio.RegistrarOrdenEntrega(borrador, 1);
        var contingencia = servicio.RegistrarEnContingencia(borrador, "000103", "00-000103", 1);

        Assert.All(new[] { factura, orden, contingencia }.SelectMany(v => v.Pagos), pago =>
        {
            Assert.Null(pago.CuentaBancariaId);
            Assert.Empty(pago.Referencia);
        });
    }

    [Theory]
    [InlineData(MetodoPago.Transferencia)]
    [InlineData(MetodoPago.PagoMovil)]
    [InlineData(MetodoPago.Zelle)]
    [InlineData(MetodoPago.Cashea)]
    public void Los_pagos_con_referencia_la_exigen_desde_ventas_sin_pedir_cuenta(MetodoPago metodo)
    {
        var servicio = Escenario.Servicio(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        var pago = new VentaPago { Metodo = metodo, MontoBs = 300m, MontoDivisa = 7.5m, Referencia = " " };
        borrador.Pagos[0].MontoBs = 100m;
        borrador.Pagos.Add(pago);

        var error = Assert.Throws<InvalidOperationException>(() => servicio.EmitirFactura(borrador, 1));
        Assert.Contains("referencia", error.Message);
        pago.Referencia = new string('0', 61);
        Assert.Throws<InvalidOperationException>(() => servicio.EmitirFactura(borrador, 1));
        pago.Referencia = " OP-00073 ";

        var guardado = Assert.Single(servicio.EmitirFactura(borrador, 1).Pagos, p => p.Metodo == metodo);
        Assert.Equal("OP-00073", guardado.Referencia);
        Assert.Null(guardado.CuentaBancariaId);
    }

    [Fact]
    public void Cambiar_el_medio_de_pago_reinicia_el_monto_y_limpia_la_referencia()
    {
        var pago = new PagoVentaEditorViewModel(40m);
        void Elegir(MetodoPago medio) => pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == medio);
        pago.Monto = "100";
        Elegir(MetodoPago.Transferencia);
        Assert.True(pago.RequiereReferencia);
        Assert.Equal(100m, pago.MontoValor);
        pago.Referencia = "TR-01";
        Elegir(MetodoPago.Transferencia);
        Assert.Equal(100m, pago.MontoValor);
        Assert.Equal("TR-01", pago.Referencia);
        Elegir(MetodoPago.PagoMovil);
        Assert.Equal("0", pago.Monto);
        Assert.Empty(pago.Referencia);
        pago.Referencia = "PM-01";
        Elegir(MetodoPago.Debito);
        Assert.False(pago.RequiereReferencia);
        Assert.Empty(pago.Referencia);
        Assert.Empty(pago.Construir().Referencia);
        pago.Monto = "400";
        Elegir(MetodoPago.Zelle);
        Assert.Equal("0", pago.Monto);
        Assert.Equal(0m, pago.Construir().MontoBs);
    }

    [Fact]
    public void La_orden_comparte_correlativo_y_descuenta_existencia_sin_enviar_al_emisor_ni_cobrar_impuestos()
    {
        var fuente = new VentasEnMemoria();
        var emisor = new EmisorDePrueba();
        var montaje = Escenario.Montar(fuente, emisor: emisor);
        montaje.OrganizacionActual.ContribuyenteEspecial = true;
        montaje.OrganizacionActual.IgtfPorcentaje = 3m;
        var antes = montaje.Ventas.EmitirFactura(Escenario.Borrador(), 1);

        var borrador = Escenario.Borrador();
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "L", 2m)];
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoDivisa, MontoDivisa = 10m }];
        var orden = montaje.Ventas.RegistrarOrdenEntrega(borrador, 1);
        var despues = montaje.Ventas.RegistrarEnContingencia(Escenario.Borrador(), "000103", "00-000103", 1);

        Assert.Equal("VTA-000001", antes.Numero);
        Assert.Equal("ODE-000002", orden.Numero);
        Assert.Equal("VTA-000003", despues.Numero);
        Assert.Equal(1, emisor.Emisiones);
        Assert.Equal(400m, orden.Total);
        Assert.Equal(0m, orden.TotalIva);
        Assert.Equal(0m, orden.Igtf);
        Assert.Equal(0m, orden.BaseImponible);
        Assert.Equal(0m, Assert.Single(orden.Lineas).PorcentajeIva);
        Assert.Empty(orden.NumeroFiscal);
        Assert.Empty(orden.NumeroControl);
        Assert.Empty(orden.DocumentoRuta);
        Assert.False(montaje.Ventas.PuedeEmitirNota(orden));
        var salida = Assert.Single(montaje.Salidas.GetAll());
        Assert.Equal(orden.Id, salida.VentaId);
        Assert.Contains(orden.Numero, salida.Observaciones);
        Assert.Equal(2m, Assert.Single(salida.Lineas).Cantidad);

        var comprobante = ComprobanteNoFiscal.De(orden, montaje.OrganizacionActual, string.Empty, false);
        Assert.Equal($"Orden de entrega {orden.Numero}", comprobante.Titulo);
        Assert.False(comprobante.MuestraAlicuota);
        Assert.Contains("Sin valor fiscal", comprobante.Banda);
        Assert.DoesNotContain(comprobante.Datos, d => d.Etiqueta == "N° de control");
        Assert.Contains(orden.Numero, comprobante.NombreArchivo);
    }

    [Fact]
    public void La_orden_a_credito_genera_saldo_y_su_anticipo_entra_en_el_arqueo()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Tipo = TipoDocumentoVenta.OrdenEntrega;
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaPrimeraCuota = DateTime.Today.AddDays(15);
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 100m }];

        var orden = montaje.Ventas.RegistrarOrdenEntrega(Escenario.AutorizarCredito(montaje.Ventas, borrador), 1);

        var cuenta = Assert.Single(montaje.CuentasPorCobrarFuente.GetAll());
        Assert.Equal(orden.Numero, cuenta.NumeroFactura);
        Assert.Equal(300m, cuenta.SaldoBs);
        var turno = montaje.Turnos.TurnoParaFacturar()!;
        Assert.Equal(turno.Id, orden.TurnoId);
        Assert.Equal((100m, 0m), montaje.Turnos.Esperado(turno));
    }

    [Fact]
    public void Si_falla_la_cuenta_la_orden_y_la_salida_se_revierten_juntas()
    {
        var ventas = new VentasEnMemoria();
        var montaje = Escenario.Montar(ventas);
        using var unidad = UnidadDeTrabajo.Usar(new TransaccionEnMemoria(ventas, montaje.Salidas,
            montaje.CuentasPorCobrarFuente, montaje.MovimientosCxcFuente));
        var borrador = Escenario.Borrador();
        borrador.Tipo = TipoDocumentoVenta.OrdenEntrega;
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "L", 1m)];
        borrador.CondicionPago = CondicionVenta.Credito;
        borrador.FechaPrimeraCuota = DateTime.Today.AddDays(15);
        borrador.Pagos = [];
        montaje.MovimientosCxcFuente.Fallar = true;
        Escenario.AutorizarCredito(montaje.Ventas, borrador);

        var error = Assert.Throws<InvalidOperationException>(() => montaje.Ventas.RegistrarOrdenEntrega(borrador, 1));
        Assert.Contains("Fallo al guardar el movimiento", error.Message);
        Assert.Empty(ventas.GetAll());
        Assert.Empty(montaje.Salidas.GetAll());
        Assert.Empty(montaje.CuentasPorCobrarFuente.GetAll());

        montaje.MovimientosCxcFuente.Fallar = false;
        Assert.Equal("ODE-000001", montaje.Ventas.RegistrarOrdenEntrega(borrador, 1).Numero);
    }

    [Fact]
    public void Dos_facturas_de_contingencia_seguidas_reciben_numeros_internos_distintos()
    {
        var ventas = new VentasEnMemoria();
        var servicio = Escenario.Servicio(ventas);

        var primera = servicio.RegistrarEnContingencia(Escenario.Borrador(), "000101", "00-000101", usuarioId: 1);
        var segunda = servicio.RegistrarEnContingencia(Escenario.Borrador(), "000102", "00-000102", usuarioId: 1);

        Assert.Equal("VTA-000001", primera.Numero);
        Assert.Equal("VTA-000002", segunda.Numero);
        Assert.All([primera, segunda], v => Assert.Equal(EstadoVenta.PendienteTransmitir, v.Estado));
    }

    [Fact]
    public void Si_otra_caja_toma_el_numero_se_reintenta_con_el_siguiente()
    {
        var ventas = new VentasEnMemoria { RivalEnElPrimerAdd = true };
        var servicio = Escenario.Servicio(ventas);

        var factura = servicio.EmitirFactura(Escenario.Borrador(), usuarioId: 1);

        Assert.Equal("VTA-000002", factura.Numero);
        Assert.Equal(2, ventas.GetAll().Count());
    }

    [Fact]
    public void Factura_emitida_queda_con_numero_fiscal_y_control_del_emisor()
    {
        var ventas = new VentasEnMemoria();
        var servicio = Escenario.Servicio(ventas);

        var factura = servicio.EmitirFactura(Escenario.Borrador(), usuarioId: 1);

        Assert.Equal("F00000001", factura.NumeroFiscal);
        Assert.Equal("00-00000001", factura.NumeroControl);
        Assert.Equal(400m, factura.Total);
    }

    // ---------------------------------------------------------------- Precio fijo

    [Fact]
    public void El_precio_de_la_factura_es_el_del_catalogo_aunque_la_pantalla_mande_otro()
    {
        var servicio = Escenario.Servicio(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Lineas[0].PrecioUnitarioUsd = 1m;     // la pantalla intenta cobrar 1 US$
        borrador.Lineas[0].Alicuota = TipoAlicuota.General;

        var factura = servicio.EmitirFactura(borrador, usuarioId: 1);

        var linea = Assert.Single(factura.Lineas);
        Assert.Equal(10m, linea.PrecioUnitarioUsd);
        Assert.Equal(TipoAlicuota.Exento, linea.Alicuota);
        Assert.Equal("Mezcla de pintura a la medida", linea.Descripcion);
        Assert.Equal(400m, factura.Total);
    }

    [Fact]
    public void Un_articulo_sin_precio_no_se_factura()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        montaje.Articulos.GetById(Escenario.AceiteId)!.PrecioVenta = 0m;
        var borrador = Escenario.Borrador();
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "L", 1)];

        var ex = Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(borrador, usuarioId: 1));
        Assert.Contains("no tiene precio", ex.Message);
    }

    [Fact]
    public void Un_renglon_que_no_esta_en_el_catalogo_no_se_factura()
    {
        var servicio = Escenario.Servicio(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Lineas[0].ArticuloId = null;

        Assert.Throws<InvalidOperationException>(() => servicio.EmitirFactura(borrador, usuarioId: 1));
    }

    // ---------------------------------------------------------------- Servicios

    [Fact]
    public void Un_servicio_se_factura_sin_existencia_y_no_sale_del_almacen()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());

        var factura = montaje.Ventas.EmitirFactura(Escenario.Borrador(), usuarioId: 1);

        Assert.True(Assert.Single(factura.Lineas).EsServicio);
        Assert.Empty(montaje.Salidas.GetAll());
    }

    [Fact]
    public void Factura_mixta_descuenta_solo_el_bien()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        // 1 servicio exento (10 US$ = Bs 400) + 2 L de aceite en la general (2 × 5 US$ = Bs 400 + 16 % = 464).
        borrador.Lineas = [Escenario.Renglon(Escenario.ServicioMezclaId, "serv", 1), Escenario.Renglon(Escenario.AceiteId, "L", 2)];
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 864m }];

        var factura = montaje.Ventas.EmitirFactura(borrador, usuarioId: 1);

        Assert.Equal(864m, factura.Total);
        var salida = Assert.Single(montaje.Salidas.GetAll());
        var linea = Assert.Single(salida.Lineas);
        Assert.Equal(Escenario.AceiteId, linea.ArticuloId);
        Assert.Equal(2m, linea.Cantidad);
    }

    [Fact]
    public void La_nota_de_credito_de_un_servicio_no_reingresa_nada_al_almacen()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var factura = montaje.Ventas.EmitirFactura(Escenario.Borrador(), usuarioId: 1);
        var entradasAntes = montaje.Entradas.GetAll().Count();

        var nota = montaje.Ventas.EmitirNotaCredito(factura, [(factura.Lineas[0], 1m)], "Servicio mal hecho", usuarioId: 1);

        Assert.Equal(400m, nota.Total);
        Assert.Equal(entradasAntes, montaje.Entradas.GetAll().Count());
    }

    // ---------------------------------------------------------------- Granel

    [Fact]
    public void A_granel_se_factura_con_3_decimales_y_el_almacen_descuenta_lo_mismo()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        // 0,125 L de aceite a 5 US$ = 0,625 US$ → Bs 25,00 + 16 % = 29,00.
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "L", 0.125m)];
        borrador.Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 29m }];

        var factura = montaje.Ventas.EmitirFactura(borrador, usuarioId: 1);

        Assert.Equal(0.125m, Assert.Single(factura.Lineas).Cantidad);
        Assert.Equal(29m, factura.Total);
        Assert.Equal(0.125m, Assert.Single(Assert.Single(montaje.Salidas.GetAll()).Lineas).Cantidad);
    }

    [Fact]
    public void Mas_de_3_decimales_se_rechaza()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Lineas = [Escenario.Renglon(Escenario.AceiteId, "L", 0.1255m)];

        var ex = Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(borrador, usuarioId: 1));
        Assert.Contains("3 decimales", ex.Message);
    }

    [Fact]
    public void Lo_que_no_es_a_granel_solo_se_vende_en_cantidades_enteras()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Lineas = [Escenario.Renglon(Escenario.ServicioMezclaId, "serv", 1.5m)];

        var ex = Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(borrador, usuarioId: 1));
        Assert.Contains("unidad entera", ex.Message);
    }
}
