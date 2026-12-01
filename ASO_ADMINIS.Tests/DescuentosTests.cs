using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.Models;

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
        var usuarios = new UsuariosEnMemoria();
        var (hash, salt) = Passwords.Crear("Clave2026");
        var admin = usuarios.Add(new Usuario
        {
            NombreUsuario = "admin", NombreCompleto = "Administrador", OrganizacionId = 1,
            Activo = true, Rol = Rol.AdministradorOrganizacion, PasswordHash = hash, PasswordSalt = salt
        });
        var montaje = Escenario.Montar(new VentasEnMemoria(), usuarios: usuarios);
        var venta = Escenario.Borrador();
        venta.DescuentoGeneralPorcentaje = 10;
        venta.Pagos[0].MontoBs = 360m;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));

        venta.AprobacionDescuento = montaje.Ventas.AutorizarDescuento(venta, "admin", "Clave2026");
        venta.Lineas[0].Cantidad = 2m;
        Assert.Throws<InvalidOperationException>(() => montaje.Ventas.EmitirFactura(venta, 1));
        venta.Lineas[0].Cantidad = 1m;
        var factura = montaje.Ventas.EmitirFactura(venta, 1);
        Assert.Equal(360m, factura.Total);
        Assert.Equal(admin.Id, factura.DescuentoAprobadoPorId);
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
        venta.Pagos.Add(new VentaPago { Metodo = MetodoPago.Debito, MontoBs = 10m });
        montaje.Ventas.Preparar(venta);
        Assert.Equal(400m, venta.Total);
        venta.Pagos.RemoveAt(1);
        venta.DescuentoGeneralPorcentaje = 5;
        montaje.Ventas.Preparar(venta);
        Assert.Equal(380m, venta.Total);
        Assert.Equal(0m, venta.DescuentoAutomaticoPorcentaje);
    }
}
