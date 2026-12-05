using System.IO;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Tests;

public class TasaYCostoTests
{
    [Fact]
    public void Libro_general_desglosa_el_Z_y_exporta_numeros_internos_solo_en_ese_modo()
    {
        var ventas = new VentasEnMemoria();
        var retenciones = new RetencionesEnMemoria();
        var fecha = new DateTime(2026, 12, 5);
        ventas.Add(new Venta { Fecha = fecha, Numero = "VTA-000001", NumeroFiscal = "F01", NumeroZ = 2, Total = 116m, BaseGeneral = 100m, IvaGeneral = 16m });
        ventas.Add(new Venta { Fecha = fecha.AddHours(1), Numero = "VTA-000002", NumeroFiscal = "F02", NumeroZ = 2, Total = 116m, BaseGeneral = 100m, IvaGeneral = 16m });
        ventas.Add(new Venta { Fecha = fecha.AddHours(2), Numero = "ODE-000003", Tipo = TipoDocumentoVenta.OrdenEntrega, Total = 100m });
        ventas.Add(new Venta { Fecha = fecha.AddHours(3), Numero = "VTA-000004", Tipo = TipoDocumentoVenta.NotaCredito, NumeroFiscal = "NC01", DocumentoAfectadoNumero = "F02", Total = 58m, BaseGeneral = 50m, IvaGeneral = 8m });
        retenciones.Add(new RetencionIvaRecibida { FechaComprobante = fecha, VentaId = 99, VentaNumeroFiscal = "ANT", MontoRetenido = 3m });

        var servicio = new LibroVentasService(ventas, retenciones);
        var fiscal = servicio.Generar(fecha, fecha);
        var general = servicio.Generar(fecha, fecha, ModoLibroVentas.General);

        Assert.Equal(new[] { "RZ", "NC", "RET" }, fiscal.Filas.Select(f => f.TipoDocumento));
        Assert.Equal("F01 al F02", fiscal.Filas[0].NumeroFactura);
        Assert.Equal(new[] { "FAC", "FAC", "ODE", "NC", "RET" }, general.Filas.Select(f => f.TipoDocumento));
        Assert.Empty(general.Filas[2].NumeroFactura);
        Assert.Empty(general.Filas[4].NumeroInterno);
        Assert.Equal(174m, fiscal.Totales.TotalConIva);
        Assert.Equal(274m, general.Totales.TotalConIva);
        Assert.Equal(fiscal.DebitoFiscal, general.DebitoFiscal);
        Assert.Equal(3m, general.Totales.IvaRetenido);

        var ruta = Path.GetTempFileName();
        try
        {
            LibroVentasService.ExportarCsv(fiscal, new Organizacion(), ruta);
            var csvFiscal = File.ReadAllText(ruta);
            Assert.DoesNotContain("N° interno", csvFiscal);
            Assert.DoesNotContain("VTA-", csvFiscal);
            Assert.DoesNotContain("ODE-", csvFiscal);

            LibroVentasService.ExportarCsv(general, new Organizacion(), ruta);
            var csvGeneral = File.ReadAllLines(ruta);
            Assert.EndsWith("\"N° interno\"", csvGeneral[4]);
            Assert.EndsWith("\"VTA-000001\"", csvGeneral[5]);
            Assert.EndsWith("\"ODE-000003\"", csvGeneral[7]);
            Assert.All(csvGeneral.Skip(5), fila => Assert.Equal(csvGeneral[4].Split(';').Length, fila.Split(';').Length));
        }
        finally
        {
            File.Delete(ruta);
        }
    }

    [Theory]
    [InlineData(52, "52,0000")]
    [InlineData(53, "Varias")]
    [InlineData(0, "")]
    public void Libro_conserva_la_tasa_guardada_y_la_exporta(int segundaTasa, string tasaResumen)
    {
        var ventas = new VentasEnMemoria();
        var fecha = new DateTime(2026, 11, 25);
        ventas.Add(new Venta { Numero = "1", Fecha = fecha, ClienteRif = "V12345678", TasaCambioUsada = 51.1234m });
        ventas.Add(new Venta { Numero = "2", Fecha = fecha.AddHours(1), NumeroZ = 1, TasaCambioUsada = 52 });
        ventas.Add(new Venta { Numero = "3", Fecha = fecha.AddHours(2), NumeroZ = 1, TasaCambioUsada = segundaTasa });
        var libro = new LibroVentasService(ventas, new RetencionesEnMemoria()).Generar(fecha, fecha);

        Assert.Equal(51.1234m, libro.Filas[0].TasaBcv);
        var ruta = Path.GetTempFileName();
        try
        {
            LibroVentasService.ExportarCsv(libro, new Organizacion(), ruta);
            var filas = File.ReadAllLines(ruta);
            Assert.EndsWith(";\"Tasa BCV (Bs/US$)\"", filas[4]);
            Assert.EndsWith(";51,1234", filas[5]);
            Assert.EndsWith(";" + tasaResumen, filas[6]);
            Assert.Equal(filas[4].Split(';').Length, filas[7].Split(';').Length);
        }
        finally
        {
            File.Delete(ruta);
        }
    }

    [Fact]
    public void Ultimo_costo_usa_la_compra_registrada_mas_reciente_por_unidad_base()
    {
        var entradas = new EntradasEnMemoria();
        var servicio = new InventarioService(new ArticulosEnMemoria(), entradas, new SalidasEnMemoria());
        var fecha = new DateTime(2026, 11, 25);

        void Agregar(DateTime dia, decimal precio, decimal factor, TipoEntrada tipo, EstadoEntrada estado) =>
            entradas.Add(new EntradaInventario
            {
                Fecha = dia, Tipo = tipo, Estado = estado,
                Lineas = [new EntradaInventarioLinea { ArticuloId = 1, PrecioUnitario = precio, Factor = factor }]
            });

        Agregar(fecha, 8, 1, TipoEntrada.CompraProveedor, EstadoEntrada.Registrada);
        Agregar(fecha, 60, 6, TipoEntrada.CompraExterna, EstadoEntrada.Registrada);
        Agregar(fecha.AddDays(1), 15, 1, TipoEntrada.CompraProveedor, EstadoEntrada.Anulada);
        Agregar(fecha.AddDays(1), 20, 1, TipoEntrada.DevolucionVenta, EstadoEntrada.Registrada);
        Agregar(fecha.AddDays(1), 25, 1, TipoEntrada.Ajuste, EstadoEntrada.Registrada);

        var costo = Assert.Single(servicio.UltimosCostosUnitariosUsd());
        Assert.Equal(1, costo.Key);
        Assert.Equal(10m, costo.Value);
    }
}
