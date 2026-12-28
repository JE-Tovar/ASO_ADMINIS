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
            montaje.Ventas.AutorizarAccion(venta, AccionProtegidaVenta.Credito, "0428"));
        Escenario.AutorizarCredito(montaje.Ventas, venta);
        (montaje.OrganizacionActual.ClaveVentasHash, montaje.OrganizacionActual.ClaveVentasSalt) =
            Passwords.Crear("718305");
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));

        venta.Aprobaciones[AccionProtegidaVenta.Credito] =
            montaje.Ventas.AutorizarAccion(venta, AccionProtegidaVenta.Credito, "718305");
        venta.NumeroCuotas = 2;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
        venta.NumeroCuotas = 1;
        Assert.NotNull(montaje.Ventas.EmitirFactura(venta, 1).CreditoAutorizadoFecha);
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
    }

    [Theory]
    [InlineData("427")]
    [InlineData("Venta2026")]
    [InlineData("0427 ")]
    [InlineData("１２３４")]
    public void Las_autorizaciones_rechazan_claves_fuera_del_formato_aunque_coincidan(string clave)
    {
        var montaje = Escenario.Montar(new VentasEnMemoria());
        (montaje.OrganizacionActual.ClaveVentasHash, montaje.OrganizacionActual.ClaveVentasSalt) =
            Passwords.Crear(clave);

        var error = Assert.Throws<InvalidOperationException>(() =>
            montaje.Ventas.AutorizarAccion(Escenario.Borrador(), AccionProtegidaVenta.Descuento, clave));

        Assert.Contains("al menos 4 dígitos del 0 al 9", error.Message);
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
    public void Cashea_conserva_los_pagos_al_cerrar_y_actualiza_la_factura_al_reabrir()
    {
        var ordenes = new FuenteEnMemoria<OrdenCashea>();
        var montaje = Escenario.Montar(new VentasEnMemoria(), ordenesCashea: ordenes);
        var dialogo = new DialogoCasheaCancelado();
        var articulos = montaje.Articulos.GetAll().ToList();
        var articulo = articulos.First(a => a.Tipo == TipoArticulo.Servicio);
        var editor = new VentaEditorViewModel(new Venta(), articulos,
            montaje.Clientes, montaje.Ventas, 40m, dialogos: dialogo);
        Assert.DoesNotContain(editor.Pagos[0].MetodosPago, m => m.Valor == MetodoPago.Cashea);
        editor.AgregarArticulo(articulo);
        dialogo.AlMostrar = cashea =>
        {
            cashea.Numero = "CAS-101";
            cashea.Inicial = "100";
            var transferencia = cashea.Pagos[0];
            transferencia.MetodoSeleccionado = transferencia.MetodosPago.Single(m => m.Valor == MetodoPago.Transferencia);
            transferencia.Monto = "60";
            transferencia.Referencia = "TR-101";
            cashea.AgregarPagoCommand.Execute(null);
            var debito = cashea.Pagos[1];
            debito.MetodoSeleccionado = debito.MetodosPago.Single(m => m.Valor == MetodoPago.Debito);
            Assert.Equal(300m, decimal.Parse(cashea.Financiado));
        };
        Assert.True(editor.HabilitarCasheaCommand.CanExecute(null));
        editor.HabilitarCasheaCommand.Execute(null);

        editor.ClienteNombre = "Cliente actualizado";
        editor.AgregarArticulo(articulo, 1m);
        dialogo.AlMostrar = cashea =>
        {
            Assert.Equal("CAS-101", cashea.Numero);
            Assert.Equal("100", cashea.Inicial);
            Assert.Equal("TR-101", cashea.Pagos[0].Referencia);
            Assert.Equal("60", cashea.Pagos[0].Monto);
            Assert.Equal(MetodoPago.Debito, cashea.Pagos[1].MetodoSeleccionado?.Valor);
            Assert.Empty(cashea.Pagos[1].Monto);
            Assert.Contains("Cliente actualizado", cashea.Cliente);
            Assert.Equal(700m, decimal.Parse(cashea.Financiado));
        };
        editor.HabilitarCasheaCommand.Execute(null);
        Assert.Empty(ordenes.GetAll());
        Assert.DoesNotContain(editor.Pagos, p => p.EsPagoCashea);
        Assert.True(editor.HabilitarCasheaCommand.CanExecute(null));

        var otraVenta = new VentaEditorViewModel(new Venta(), articulos,
            montaje.Clientes, montaje.Ventas, 40m, dialogos: dialogo);
        otraVenta.AgregarArticulo(articulo);
        dialogo.AlMostrar = cashea => Assert.Empty(cashea.Numero);
        otraVenta.HabilitarCasheaCommand.Execute(null);
    }

    private sealed class DialogoCasheaCancelado : IServicioDialogo
    {
        public Action<OrdenCasheaEditorViewModel>? AlMostrar { get; set; }
        public bool MostrarEditor(CrudEditorViewModelBase editor)
        {
            if (editor is CierreVentaEditorViewModel)
                return true;
            AlMostrar?.Invoke(Assert.IsType<OrdenCasheaEditorViewModel>(editor));
            return false;
        }
        public bool Confirmar(string titulo, string mensaje) => false;
        public void Informar(string titulo, string mensaje) { }
    }
}
