using ASO_ADMINIS.Desktop.BD;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ASO_ADMINIS.Tests;

/// <summary>
/// La actualización de la base al abrir (<see cref="Esquema"/>), contra una base LocalDB propia.
/// En la colección SQL para no cargar LocalDB a la vez que las demás pruebas de integración.
/// </summary>
[Collection("SQL")]
public sealed class EsquemaSqlTests
{
    /// <summary>La última migración que traía la 0.4.0.</summary>
    private const string MigracionDeLa040 = "20261113182646_QuitarPresentacionesArticulo";

    [FactSql]
    public void BancoCreditoFaseDos_Actualiza_base_anterior_sin_cambiar_importes_ni_conciliaciones()
    {
        var cadena = $"Server=(localdb)\\MSSQLLocalDB;Database=AsoPruebaEsquema_{Guid.NewGuid():N};" +
                     "Trusted_Connection=True;TrustServerCertificate=True;";
        using var db = new AsoAdminisDbContext(cadena);
        try
        {
            db.GetService<IMigrator>().Migrate("20261202004010_AgruparPuntoDeVentaPorTurno");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Clientes (OrganizacionId, Rif, Nombre, DireccionFiscal, Telefono, Correo, Activo)
                VALUES (1, N'V-51111111', N'Cliente anterior', N'Caracas', N'', N'', 1);

                INSERT INTO MovimientosBanco (OrganizacionId, CuentaId, CuentaNombre, Fecha, Tipo, Monto, Concepto,
                    Referencia, Categoria, Origen, Estado, FechaConciliacion, ConciliadoPorId, CreadoPorId, FechaCreacion)
                VALUES (1, 1, N'Banco anterior', '20261101', 0, 500, N'Abono', N'ANT-1', 7, 0, 1, '20261102', 9, 9, '20261101');
                """);
            var aplicadas = Esquema.Actualizar(cadena);
            Assert.Contains(aplicadas, nombre => nombre.EndsWith("_CompletarBancoYCredito", StringComparison.Ordinal));
            Assert.Contains(aplicadas, nombre => nombre.EndsWith("_AutorizarVentasYRegistrarCortesias", StringComparison.Ordinal));
            Assert.Null(db.Clientes.IgnoreQueryFilters().Single().LimiteCreditoBs);
            var movimiento = db.MovimientosBanco.IgnoreQueryFilters().Single();
            Assert.Equal(500m, movimiento.Monto);
            Assert.Equal(new DateTime(2026, 11, 2), movimiento.FechaConciliacion);
            Assert.Equal(9, movimiento.ConciliadoPorId);
        }
        finally
        {
            db.Database.EnsureDeleted();
        }
    }

    [FactSql]
    public void La_migracion_conserva_las_compras_y_los_creditos_anteriores()
    {
        var cadena = $"Server=(localdb)\\MSSQLLocalDB;Database=AsoPruebaEsquema_{Guid.NewGuid():N};" +
                     "Trusted_Connection=True;TrustServerCertificate=True;";
        using var db = new AsoAdminisDbContext(cadena);
        try
        {
            db.GetService<IMigrator>().Migrate("20261201200448_AgregarDescuentosCasheaYReembolsos");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO FacturasProveedor (OrganizacionId, NumeroDocumento, ProveedorId, ProveedorNombre,
                    Descripcion, FechaEmision, FechaVencimiento, Monto, Estado, FechaPago, TasaBcvPago,
                    MontoPagoBs, MonedaPago, CreadoPorId, FechaCreacion)
                VALUES (1, N'VIEJA-PAGADA', 1, N'Proveedor', N'Compra', '20261101', '20261120', 10, 1,
                    '20261110', 40, 400, N'US$', 1, '20261101'),
                    (1, N'VIEJA-PENDIENTE', 1, N'Proveedor', N'Compra', '20261101', '20261120', 200, 0,
                    NULL, NULL, NULL, NULL, 1, '20261101');

                INSERT INTO CuentasPorCobrar (OrganizacionId, VentaId, ClienteId, NumeroFactura, ClienteRif,
                    ClienteNombre, FechaEmision, FechaVencimiento, TotalFacturaBs, PagoInicialBs, SaldoBs,
                    TasaCambioEmision, Estado, CreadoPorId, FechaCreacion)
                VALUES (1, 101, 1, N'VIEJA-CREDITO', N'V11111111', N'Cliente', '20261101', '20261120',
                    200, 50, 120, 40, 0, 1, '20261101');
                """);
            db.Database.Migrate();

            var facturas = db.FacturasProveedor.IgnoreQueryFilters().ToDictionary(f => f.NumeroDocumento);
            Assert.Equal(400m, facturas["VIEJA-PAGADA"].MontoPagoBs);
            Assert.Equal(0m, facturas["VIEJA-PAGADA"].Saldo);
            Assert.Null(facturas["VIEJA-PENDIENTE"].MonedaDeuda);
            Assert.Equal(200m, facturas["VIEJA-PENDIENTE"].Saldo);
            var cuenta = db.CuentasPorCobrar.IgnoreQueryFilters().Single();
            Assert.Equal(1, cuenta.NumeroCuotas);
            var cuota = Assert.Single(ASO_ADMINIS.Desktop.Services.PlanCuotasCredito.Cuotas(cuenta, []));
            Assert.Equal(new DateTime(2026, 11, 20), cuota.Vence);
            Assert.Equal(120m, cuota.SaldoBs);
        }
        finally
        {
            db.Database.EnsureDeleted();
        }
    }

    [FactSql]
    public void La_migracion_de_gastos_fijos_conserva_los_importes_anteriores()
    {
        var cadena = $"Server=(localdb)\\MSSQLLocalDB;Database=AsoPruebaEsquema_{Guid.NewGuid():N};" +
                     "Trusted_Connection=True;TrustServerCertificate=True;";
        using var db = new AsoAdminisDbContext(cadena);
        try
        {
            db.GetService<IMigrator>().Migrate("20261126032613_AgregarCuentasPorCobrar");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO GastosVarios
                    (OrganizacionId, Numero, Fecha, Categoria, Concepto, Beneficiario, Referencia,
                     Moneda, Monto, TasaCambio, MontoBs, CuentaNombre, Estado,
                     CreadoPorId, CreadoPorNombre, FechaCreacion)
                VALUES (1, 'GAS-000001', '20261130', N'Local', N'Alquiler', N'', N'',
                        1, 10, 45, 450, N'', 0, 1, N'Prueba', '20261130');
                """);
            db.Database.Migrate();

            var gasto = db.GastosVarios.IgnoreQueryFilters().Single();
            Assert.Equal(450m, gasto.MontoBs);
            Assert.Equal(45m, gasto.TasaCambio);
            Assert.Null(gasto.TasaBcvPago);
            Assert.Null(gasto.ConceptoGastoFijoId);
        }
        finally
        {
            db.Database.EnsureDeleted();
        }
    }

    [FactSql]
    public void Varias_cajas_que_abren_a_la_vez_no_chocan_al_migrar()
    {
        // Lo que pasó al publicar la 0.5.0: dos instancias vieron las mismas migraciones
        // pendientes y la segunda falló con "Column name 'CajaId' in table 'Ventas' is specified
        // more than once".
        var cadena = $"Server=(localdb)\\MSSQLLocalDB;Database=AsoPruebaEsquema_{Guid.NewGuid():N};" +
                     "Trusted_Connection=True;TrustServerCertificate=True;";
        using (var db = new AsoAdminisDbContext(cadena))
            db.GetService<IMigrator>().Migrate(MigracionDeLa040);

        try
        {
            int pendientes;
            using (var db = new AsoAdminisDbContext(cadena))
                pendientes = db.Database.GetPendingMigrations().Count();
            Assert.True(pendientes > 0);

            const int cajas = 4;
            using var largada = new Barrier(cajas);
            var resultados = Enumerable.Range(0, cajas)
                .Select(_ => Task.Run(() =>
                {
                    largada.SignalAndWait();
                    return Esquema.Actualizar(cadena);
                }))
                .ToArray();
            Task.WaitAll(resultados);

            // Una sola aplicó todo; las demás esperaron y no encontraron nada que hacer.
            Assert.Single(resultados, t => t.Result.Count > 0);
            Assert.Equal(pendientes, resultados.Sum(t => t.Result.Count));
            using (var db = new AsoAdminisDbContext(cadena))
                Assert.Empty(db.Database.GetPendingMigrations());
        }
        finally
        {
            using var db = new AsoAdminisDbContext(cadena);
            db.Database.EnsureDeleted();
        }
    }

    [FactSql]
    public void Con_la_base_al_dia_no_aplica_nada()
    {
        var cadena = $"Server=(localdb)\\MSSQLLocalDB;Database=AsoPruebaEsquema_{Guid.NewGuid():N};" +
                     "Trusted_Connection=True;TrustServerCertificate=True;";
        try
        {
            // Sin base: la crea entera.
            Assert.NotEmpty(Esquema.Actualizar(cadena));
            Assert.Empty(Esquema.Actualizar(cadena));
        }
        finally
        {
            using var db = new AsoAdminisDbContext(cadena);
            db.Database.EnsureDeleted();
        }
    }
}
