using System.IO;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Tests;

public class TasaYCostoTests
{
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
