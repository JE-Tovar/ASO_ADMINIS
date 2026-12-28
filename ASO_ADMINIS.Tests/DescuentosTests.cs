using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Tests;

public class DescuentosTests
{
    [Fact]
    public void El_descuento_general_se_aplica_sobre_el_neto_de_los_renglones()
    {
        var descuentos = CalculoFiscal.DescuentosPorLinea([100m, 50m], [10m, 0m], 20m);
        Assert.Equal(new[] { 28m, 10m }, descuentos);
    }

    [Fact]
    public void El_reparto_conserva_el_centavo_y_resuelve_empates_en_el_orden_de_los_renglones()
    {
        var descuentos = CalculoFiscal.DescuentosPorLinea([0.01m, 0.01m, 0.01m], [0m, 0m, 0m], 50m);
        Assert.Equal(new[] { 0.01m, 0.01m, 0m }, descuentos);
    }

    [Fact]
    public void Rechaza_porcentajes_fuera_del_rango()
    {
        Assert.Throws<ArgumentException>(() => CalculoFiscal.DescuentosPorLinea([100m], [101m], 0m));
        Assert.Throws<ArgumentException>(() => CalculoFiscal.DescuentosPorLinea([100m], [0m], -1m));
    }

    [Fact]
    public void Emision_revalida_aprobacion_y_la_nota_revierte_importe_neto()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var venta = Escenario.Borrador();
        venta.DescuentoGeneralPorcentaje = 10;
        venta.Pagos[0].MontoBs = 360m;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));

        venta.Aprobaciones[AccionProtegidaVenta.Descuento] =
            montaje.Ventas.AutorizarAccion(venta, AccionProtegidaVenta.Descuento, Escenario.ClaveMaestra);
        venta.Lineas[0].Cantidad = 2m;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
        venta.Lineas[0].Cantidad = 1m;
        var factura = montaje.Ventas.EmitirFactura(venta, 1);
        Assert.Equal(360m, factura.Total);
        Assert.Equal(montaje.Sesion.UsuarioActual!.Id, factura.DescuentoAprobadoPorId);
        Assert.Equal(40m, factura.DescuentoTotalBs);

        var primera = montaje.Ventas.EmitirNotaCredito(factura, [(factura.Lineas[0], 0.333m)], "Devolución parcial", 1);
        var segunda = montaje.Ventas.EmitirNotaCredito(factura, [(factura.Lineas[0], 0.667m)], "Devolución restante", 1);
        Assert.Equal(factura.Total, primera.Total + segunda.Total);
        Assert.Equal(factura.DescuentoTotalBs, primera.DescuentoTotalBs + segunda.DescuentoTotalBs);
    }

    [Fact]
    public void Regla_automatica_solo_aplica_a_contado_con_un_medio_y_sin_descuento_manual()
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.EfectivoBs, Porcentaje = 10m });
        var montaje = Escenario.Montar(new VentasEnMemoria(), reglas: reglas);
        var venta = Escenario.Borrador();
        montaje.Ventas.Preparar(venta);
        Assert.Equal(360m, venta.Total);
        venta.Pagos.Add(new VentaPago { Metodo = MetodoPago.EfectivoBs, MontoBs = 10m });
        venta.Pagos.Add(new VentaPago { Metodo = MetodoPago.Debito, MontoBs = 0m });
        montaje.Ventas.Preparar(venta);
        Assert.Equal(360m, venta.Total);
        venta.Pagos[2].MontoBs = 10m;
        montaje.Ventas.Preparar(venta);
        Assert.Equal(400m, venta.Total);
        venta.Pagos.RemoveAt(2);
        venta.Pagos.RemoveAt(1);
        venta.Pagos[0].MontoBs = 100m;
        venta.CondicionPago = CondicionVenta.Credito;
        venta.FechaPrimeraCuota = DateTime.Today.AddDays(15);
        var credito = montaje.Ventas.EmitirFactura(Escenario.AutorizarCredito(montaje.Ventas, venta), 1);
        Assert.Equal(400m, credito.Total);
        Assert.Equal(0m, credito.DescuentoAutomaticoPorcentaje);
        Assert.Equal(300m, montaje.CuentasPorCobrar.DeLaFactura(credito.Id)!.SaldoBs);

        venta.CondicionPago = CondicionVenta.Contado;
        venta.DescuentoGeneralPorcentaje = 5;
        montaje.Ventas.Preparar(venta);
        Assert.Equal(380m, venta.Total);
        Assert.Equal(0m, venta.DescuentoAutomaticoPorcentaje);
    }

    [Fact]
    public void Vista_previa_y_cobrar_resto_distinguen_medio_adicional_y_credito()
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.EfectivoBs, Porcentaje = 10m });
        var montaje = Escenario.Montar(new VentasEnMemoria(), reglas: reglas);
        var articulos = montaje.Articulos.GetAll().ToList();
        var editor = new VentaEditorViewModel(new Venta(), articulos, montaje.Clientes, montaje.Ventas, 40m, dialogos: new ConfirmarCierre());
        var cliente = new Cliente { Rif = "V-11111111", Nombre = "Cliente de prueba", DireccionFiscal = "Caracas" };
        editor.UsarCliente(cliente);
        editor.AgregarArticulo(articulos.First(a => a.Tipo == TipoArticulo.Servicio));
        var primero = editor.Pagos[0];
        primero.MetodoSeleccionado = primero.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoBs);
        Assert.Equal($"Bs. {360m:N2}", editor.TotalTexto);
        editor.CobrarRestoCommand.Execute(null);
        Assert.Equal(360m, primero.MontoValor);

        primero.Monto = "100";
        editor.AgregarPagoCommand.Execute(null);
        var segundo = editor.Pagos[1];
        segundo.MetodoSeleccionado = segundo.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoBs);
        editor.CobrarRestoCommand.Execute(null);
        Assert.Equal(260m, segundo.MontoValor);
        segundo.MetodoSeleccionado = segundo.MetodosPago.Single(m => m.Valor == MetodoPago.Debito);
        Assert.Equal("0", segundo.Monto);
        Assert.Equal(100m, primero.MontoValor);
        Assert.Equal($"Bs. {360m:N2}", editor.TotalTexto);
        editor.CobrarRestoCommand.Execute(null);
        Assert.Equal(300m, segundo.MontoValor);
        Assert.Equal($"Bs. {400m:N2}", editor.TotalTexto);
        Assert.Equal(400m, montaje.Ventas.EmitirFactura(editor.ObtenerResultado(), 1).Total);

        segundo.MetodoSeleccionado = segundo.MetodosPago.Single(m => m.Valor == MetodoPago.Zelle);
        primero.Monto = "360";
        editor.GuardarCommand.Execute(null);
        Assert.Null(editor.ErrorValidacion);
        Assert.Single(editor.ObtenerResultado().Pagos);

        editor.QuitarPagoCommand.Execute(segundo);
        primero.Monto = "100";
        editor.CondicionSeleccionada = editor.Condiciones.Single(c => c.Valor == CondicionVenta.Credito);
        Assert.Equal($"Bs. {400m:N2}", editor.TotalTexto);
        Assert.Equal(0m, editor.ObtenerResultado().DescuentoAutomaticoPorcentaje);
    }

    [Fact]
    public void El_descuento_por_Zelle_muestra_su_origen_en_el_editor_y_conserva_el_porcentaje_emitido()
    {
        var reglas = new FuenteEnMemoria<ReglaDescuentoPago>();
        var regla = reglas.Add(new ReglaDescuentoPago { Metodo = MetodoPago.Zelle, Porcentaje = 5m });
        var ventas = new VentasEnMemoria();
        var montaje = Escenario.Montar(ventas, reglas: reglas);
        var articulos = montaje.Articulos.GetAll().ToList();
        var editor = new VentaEditorViewModel(Escenario.Borrador(), articulos, montaje.Clientes, montaje.Ventas, 40m);
        editor.UsarCliente(new Cliente { Rif = "V-11111111", Nombre = "Cliente de prueba", DireccionFiscal = "Caracas" });
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.ServicioMezclaId));
        Assert.Single(editor.DesgloseTotal);

        var zelle = editor.Pagos[0];
        zelle.MetodoSeleccionado = zelle.MetodosPago.Single(m => m.Valor == MetodoPago.Zelle);
        Assert.Equal(("Descuento previsto por Zelle · 5 %", -20m),
            (editor.DesgloseTotal[1].Concepto, editor.DesgloseTotal[1].Monto));
        zelle.Monto = "8";
        Assert.Equal(("Descuento por Zelle · 5 %", -20m),
            (editor.DesgloseTotal[1].Concepto, editor.DesgloseTotal[1].Monto));

        editor.AgregarPagoCommand.Execute(null);
        var efectivo = editor.Pagos[1];
        efectivo.MetodoSeleccionado = efectivo.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoBs);
        efectivo.Monto = "80";
        Assert.Single(editor.DesgloseTotal);
        editor.QuitarPagoCommand.Execute(efectivo);
        zelle.Referencia = "Z-123";
        editor.CobrarRestoCommand.Execute(null);
        var emitida = montaje.Ventas.EmitirFactura(editor.ObtenerResultado(), 1);

        regla.Porcentaje = 9m;
        reglas.Update(regla);
        var guardada = Assert.IsType<Venta>(ventas.GetById(emitida.Id));
        var detalle = new VentaDetalleViewModel(guardada);
        Assert.Equal("Descuento por Zelle · 5 %", detalle.DescuentoOrigenTexto);
        Assert.Contains(detalle.Totales, fila => fila.Concepto == "Descuento aplicado" && fila.Monto == 20m);
    }

    [Fact]
    public void Se_distingue_el_descuento_general_de_los_porcentajes_por_renglon_y_la_cortesia()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var articulos = montaje.Articulos.GetAll().ToList();
        var editor = new VentaEditorViewModel(new Venta(), articulos, montaje.Clientes, montaje.Ventas, 40m);
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.ServicioMezclaId));
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.AceiteId), 1m);
        editor.Lineas[0].Descuento = "15";
        editor.Lineas[1].Descuento = "5";
        Assert.Equal("Descuento manual por artículo", editor.DesgloseTotal[1].Concepto);
        editor.DescuentoGeneral = "10";

        Assert.Equal("Descuento manual general · 10 %", editor.DesgloseTotal[1].Concepto);
        Assert.Equal("Manual · 15 %", editor.Lineas[0].AjusteTexto);
        Assert.Equal("Manual · 5 %", editor.Lineas[1].AjusteTexto);
        var calculada = editor.ObtenerResultado();
        var detalle = new VentaDetalleViewModel(calculada);
        Assert.Equal("Descuento manual general · 10 %", detalle.DescuentoOrigenTexto);
        Assert.StartsWith("Manual · 15 %", calculada.Lineas[0].DescuentoTexto);
        Assert.StartsWith("Manual · 5 %", calculada.Lineas[1].DescuentoTexto);

        editor.Lineas[0].EsCortesia = true;
        Assert.Equal("Cortesía", editor.Lineas[0].AjusteTexto);
        Assert.Equal("Cortesía", editor.ObtenerResultado().Lineas[0].DescuentoTexto);
    }

    [Theory]
    [InlineData(TipoDocumentoVenta.Factura)]
    [InlineData(TipoDocumentoVenta.OrdenEntrega)]
    public void El_desglose_reconcilia_el_subtotal_el_descuento_y_los_impuestos(TipoDocumentoVenta tipo)
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        montaje.OrganizacionActual.ContribuyenteEspecial = true;
        var articulos = montaje.Articulos.GetAll().ToList();
        var editor = new VentaEditorViewModel(new Venta { Tipo = tipo }, articulos, montaje.Clientes, montaje.Ventas, 40m);
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.ServicioMezclaId));
        editor.AgregarArticulo(articulos.Single(a => a.Id == Escenario.AceiteId), 1m);
        editor.DescuentoGeneral = "10";
        var pago = editor.Pagos[0];
        pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == MetodoPago.Zelle);
        pago.Monto = "10";

        var filas = editor.DesgloseTotal.Select(fila => (fila.Concepto, fila.Monto)).ToArray();
        (string, decimal)[] pasos =
        [
            ("Subtotal antes de descuentos e impuestos", 600m),
            ("Descuento manual general · 10 %", -60m),
            ("Subtotal después del descuento", 540m)
        ];
        if (tipo == TipoDocumentoVenta.Factura)
        {
            Assert.Equal([.. pasos, ("IVA 16 %", 28.80m), ("Subtotal con IVA", 568.80m), ("IGTF 3 %", 12m)], filas);
            Assert.Equal($"Sobre Bs. {180m:N2}", editor.DesgloseTotal[3].Detalle);
            Assert.Equal($"Bs. {580.80m:N2}", editor.TotalTexto);
        }
        else
        {
            Assert.Equal(pasos, filas);
            Assert.Equal($"Bs. {540m:N2}", editor.TotalTexto);
        }
    }

    [Theory]
    [InlineData(0, "Origen y porcentaje del descuento no registrados")]
    [InlineData(5, "Descuento automático · 5 % · Medio de origen no registrado")]
    public void El_detalle_de_una_venta_antigua_muestra_los_datos_disponibles(int porcentaje, string origen)
    {
        var venta = new Venta
        {
            DescuentoAutomaticoPorcentaje = porcentaje,
            Lineas = [new VentaLinea { DescuentoBs = 20m }]
        };
        var detalle = new VentaDetalleViewModel(venta);
        Assert.Equal(origen, detalle.DescuentoOrigenTexto);
        Assert.Contains(detalle.Totales, fila => fila.Concepto == "Descuento aplicado" && fila.Monto == 20m);
    }
    [Theory]
    [InlineData(TipoDocumentoVenta.Factura, 464, 64)]
    [InlineData(TipoDocumentoVenta.OrdenEntrega, 400, 0)]
    public void El_documento_elegido_define_el_cobro_y_las_acciones_del_resumen(
        TipoDocumentoVenta tipo, int total, int iva)
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var articulos = montaje.Articulos.GetAll().ToList();
        var servicio = articulos.Single(a => a.Id == Escenario.ServicioMezclaId);
        servicio.Alicuota = TipoAlicuota.General;
        var dialogos = new ConfirmarCierre();
        var editor = new VentaEditorViewModel(new Venta { Tipo = tipo }, articulos, montaje.Clientes,
            montaje.Ventas, 40m, dialogos: dialogos);
        editor.AgregarArticulo(servicio);
        var pago = editor.Pagos[0];
        pago.MetodoSeleccionado = pago.MetodosPago.Single(m => m.Valor == MetodoPago.EfectivoBs);
        editor.CobrarRestoCommand.Execute(null);

        Assert.Equal(total, pago.MontoValor);
        var cierre = new CierreVentaEditorViewModel(editor.ObtenerResultado(), montaje.Ventas, dialogos);
        Assert.Equal(total, cierre.Vista.Total);
        Assert.Equal(iva, cierre.Vista.TotalIva);
        Assert.Equal(tipo == TipoDocumentoVenta.Factura, cierre.OfrecerPortal);
        Assert.Equal(tipo == TipoDocumentoVenta.OrdenEntrega, cierre.OfrecerComprobante);
    }

    private sealed class ConfirmarCierre : IServicioDialogo
    {
        public bool MostrarEditor(CrudEditorViewModelBase editor) => editor is CierreVentaEditorViewModel;
        public bool Confirmar(string titulo, string mensaje) => true;
        public void Informar(string titulo, string mensaje) { }
    }
}
