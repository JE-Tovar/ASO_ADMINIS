using ASO_ADMINIS.Desktop.BD;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using Microsoft.EntityFrameworkCore;

namespace ASO_ADMINIS.Tests;

public sealed class RegistroVentasTests
{
    [Fact]
    public void La_pagina_del_documento_se_calcula_dentro_del_filtro_y_usa_id_para_desempatar()
    {
        var dia = new DateTime(2026, 12, 27);
        var ventas = Enumerable.Range(1, 110).Select(id => new Venta
        {
            Id = id, Fecha = dia, Numero = $"VTA-{id}", CajaId = id == 110 ? 2 : 1
        }).AsQueryable();
        var filtro = new FiltroRegistroVentas(new(false, 1), "Hoy", "", dia);
        var filtradas = ConsultaRegistroVentas.Filtrar(ventas, filtro);

        var confirmada = ConsultaRegistroVentas.Paginar(filtradas, 1, documento: 9);
        Assert.Equal(3, confirmada.Numero);
        Assert.Equal(109, confirmada.Total);
        Assert.Equal(Enumerable.Range(1, 9).Reverse(), confirmada.Documentos.Select(v => v.Id));

        var otraCaja = ConsultaRegistroVentas.Paginar(filtradas, 2, documento: 110);
        Assert.Equal(2, otraCaja.Numero);
        Assert.DoesNotContain(otraCaja.Documentos, v => v.Id == 110);
    }

    [Theory]
    [InlineData("mixto", 2)]
    [InlineData("TARJETA", 1)]
    [InlineData("transferencia", 2)]
    [InlineData("no indicado", 3)]
    public void Busca_en_renglones_y_medios_antes_de_seleccionar_la_pagina(string texto, int id)
    {
        var ventas = new[]
        {
            new Venta { Id = 1, Lineas = [new VentaLinea { Codigo = "REP-TARJETA" }],
                Pagos = [new VentaPago { Metodo = MetodoPago.EfectivoBs }] },
            new Venta { Id = 2, Pagos =
                [new VentaPago { Metodo = MetodoPago.EfectivoBs }, new VentaPago { Metodo = MetodoPago.Transferencia }] },
            new Venta { Id = 3 },
            new Venta { Id = 4, Tipo = TipoDocumentoVenta.NotaCredito }
        };
        var filtro = new FiltroRegistroVentas(new(true, null), "Todos", texto, DateTime.Today);
        var pagina = ConsultaRegistroVentas.Paginar(ConsultaRegistroVentas.Filtrar(ventas.AsQueryable(), filtro), 1, null);

        Assert.Equal(id, Assert.Single(pagina.Documentos).Id);
    }

    [Fact]
    public void El_resumen_resta_notas_y_cobros_previos_e_informa_pendientes_fuera_del_dia()
    {
        var hoy = new DateTime(2027, 5, 15);
        var ventas = new[]
        {
            new Venta { Fecha = hoy, CajaId = 1, Tipo = TipoDocumentoVenta.OrdenEntrega, Total = 100m },
            new Venta { Fecha = hoy, CajaId = 1, DocumentoAfectadoId = 1, Total = 116m, Vuelto = 5m,
                Pagos = [new VentaPago { MontoBs = 105m, RegistradoEnOrdenEntrega = true }] },
            new Venta { Fecha = hoy.AddDays(-1), CajaId = 1, Tipo = TipoDocumentoVenta.NotaCredito, Total = 20m,
                Estado = EstadoVenta.PendienteTransmitir, EnContingencia = true, FinContingencia = hoy.AddDays(-1),
                FichaFiscalJson = System.Text.Json.JsonSerializer.Serialize(new FichaEmisionFiscal(
                    "", "", "", CondicionIva.Ordinario, "", MedioFiscal.Talonario, "", "",
                    MedioPrincipal: MedioFiscal.PortalSeniat)) },
            new Venta { Fecha = hoy, CajaId = 2, Total = 100m, Estado = EstadoVenta.PendienteTransmitir }
        };

        var resumen = ConsultaRegistroVentas.Resumir(ventas.AsQueryable(), new(false, 1), hoy);

        Assert.Equal(96m, resumen.TotalMes);
        Assert.Equal(1, resumen.FacturasMes);
        Assert.Equal(1, resumen.OrdenesMes);
        Assert.Equal(1, resumen.Pendientes);
        Assert.True(resumen.HayContingencias);
        Assert.True(resumen.PlazoProximo);
    }

    [Theory]
    [InlineData("efectivo")]
    [InlineData("VTA-001")]
    public void La_pagina_y_los_importes_previos_se_traducen_a_sql_server(string busqueda)
    {
        using var db = new AsoAdminisDbContext("Server=(localdb)\\MSSQLLocalDB;Database=SoloTraduccionSQL;Integrated Security=true");
        var dia = new DateTime(2026, 12, 27);
        var ventas = db.Ventas.IgnoreQueryFilters().AsNoTracking();
        var filtro = new FiltroRegistroVentas(new(false, 1), "Hoy", busqueda, dia);

        var sql = ConsultaRegistroVentas.OrdenarPagina(ConsultaRegistroVentas.Filtrar(ventas, filtro).AsSplitQuery(), 2)
            .ToQueryString();
        Assert.Contains("OFFSET", sql);
        Assert.Contains("FETCH NEXT", sql);
        Assert.Contains("[CajaId]", sql);
        Assert.Contains("EXISTS", sql);

        var mes = ConsultaRegistroVentas.DocumentosDelMes(ventas, dia);
        Assert.Contains("[RegistradoEnOrdenEntrega]", ConsultaRegistroVentas.PagosDeOrdenesFacturadas(mes).ToQueryString());
    }
}
