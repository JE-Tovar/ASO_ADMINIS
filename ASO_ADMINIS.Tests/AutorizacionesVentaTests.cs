using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.ViewModels;

namespace ASO_ADMINIS.Tests;

public class AutorizacionesVentaTests
{
    [Fact]
    public void El_cambio_de_clave_invalida_el_credito_pendiente()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var venta = Escenario.Borrador();
        venta.CondicionPago = CondicionVenta.Credito;
        venta.FechaPrimeraCuota = DateTime.Today.AddDays(15);
        venta.Pagos.Clear();

        Assert.Throws<InvalidOperationException>(() =>
            montaje.Ventas.AutorizarAccion(venta, AccionProtegidaVenta.Credito, "incorrecta"));
        Escenario.AutorizarCredito(montaje.Ventas, venta);
        (montaje.OrganizacionActual.ClaveVentasHash, montaje.OrganizacionActual.ClaveVentasSalt) =
            Passwords.Crear("OtraClave2026");
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));

        venta.Aprobaciones[AccionProtegidaVenta.Credito] =
            montaje.Ventas.AutorizarAccion(venta, AccionProtegidaVenta.Credito, "OtraClave2026");
        venta.NumeroCuotas = 2;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
        venta.NumeroCuotas = 1;
        Assert.NotNull(montaje.Ventas.EmitirFactura(venta, 1).CreditoAutorizadoFecha);
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void La_cortesia_aprobada_convierte_la_factura_y_descuenta_solo_los_bienes(bool completa)
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var borrador = Escenario.Borrador();
        borrador.Lineas.Add(Escenario.Renglon(Escenario.AceiteId, "L", 2m));
        var editor = new AccionVentaEditorViewModel(borrador, montaje.Ventas, descuentos: false)
        {
            Accion = "Cortesía", Todos = completa, Motivo = "Muestra de lanzamiento",
            TomarClave = () => Escenario.ClaveMaestra
        };
        editor.Filas[1].Cortesia = true;
        editor.GuardarCommand.Execute(null);
        Assert.Null(editor.Resultado);
        Assert.Equal(TipoDocumentoVenta.Factura, borrador.Tipo);

        editor.ConvertirAOrden = true;
        editor.GuardarCommand.Execute(null);
        var propuesta = Assert.IsType<Venta>(editor.Resultado);
        var orden = montaje.Ventas.RegistrarOrdenEntrega(propuesta, 1);

        Assert.Equal(completa ? 0m : 400m, orden.Total);
        Assert.Equal(completa ? 0 : 1, orden.Pagos.Count);
        Assert.NotNull(orden.CortesiaAutorizadaFecha);
        Assert.Empty(montaje.CuentasPorCobrarFuente.GetAll());
        var salida = Assert.Single(montaje.Salidas.GetAll());
        Assert.Equal(2m, Assert.Single(salida.Lineas).Cantidad);
        var comprobante = ComprobanteNoFiscal.De(orden, montaje.OrganizacionActual, "", false);
        Assert.Equal(completa ? 2 : 1, comprobante.Renglones.Count(r => r.Descripcion.Contains("Cortesía")));
        Assert.Contains(comprobante.Datos, dato => dato.Valor == "Muestra de lanzamiento");
    }

    [Fact]
    public void El_boton_de_cashea_agrega_un_pago_que_se_puede_quitar()
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        var editor = new VentaEditorViewModel(new Venta(), montaje.Articulos.GetAll().ToList(),
            montaje.Clientes, montaje.Ventas, 40m);
        Assert.DoesNotContain(editor.Pagos[0].MetodosPago, m => m.Valor == MetodoPago.Cashea);
        editor.HabilitarCasheaCommand.Execute(null);
        var pago = Assert.Single(editor.Pagos, p => p.EsPagoCashea);
        Assert.False(editor.HabilitarCasheaCommand.CanExecute(null));
        editor.QuitarPagoCommand.Execute(pago);
        Assert.True(editor.HabilitarCasheaCommand.CanExecute(null));
    }
}
