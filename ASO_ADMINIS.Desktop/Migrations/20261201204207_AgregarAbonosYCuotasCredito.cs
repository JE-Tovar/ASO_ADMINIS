using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class AgregarAbonosYCuotasCredito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FechaPrimeraCuota",
                table: "Ventas",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FrecuenciaCuotas",
                table: "Ventas",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "NumeroCuotas",
                table: "Ventas",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "AplicacionSaldoId",
                table: "MovimientosCuentaPorCobrar",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MonedaDeuda",
                table: "FacturasProveedor",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAbonado",
                table: "FacturasProveedor",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaPrimeraCuota",
                table: "CuentasPorCobrar",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FrecuenciaCuotas",
                table: "CuentasPorCobrar",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "NumeroCuotas",
                table: "CuentasPorCobrar",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "AbonosProveedor",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    FacturaProveedorId = table.Column<int>(type: "int", nullable: false),
                    CuentaId = table.Column<int>(type: "int", nullable: false),
                    CuentaNombre = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Referencia = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    MonedaPago = table.Column<int>(type: "int", nullable: false),
                    MonedaDeuda = table.Column<int>(type: "int", nullable: false),
                    MontoPago = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MontoAplicado = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TasaBcv = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaAnulacion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    MotivoAnulacion = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    UsuarioAnulacionId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbonosProveedor", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AplicacionesSaldoCliente",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    CuentaOrigenId = table.Column<int>(type: "int", nullable: false),
                    CuentaDestinoId = table.Column<int>(type: "int", nullable: false),
                    ClienteId = table.Column<int>(type: "int", nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaReversion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    MotivoReversion = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    UsuarioReversionId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AplicacionesSaldoCliente", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AbonosProveedor_OrganizacionId_FacturaProveedorId",
                table: "AbonosProveedor",
                columns: new[] { "OrganizacionId", "FacturaProveedorId" });

            migrationBuilder.CreateIndex(
                name: "IX_AplicacionesSaldoCliente_OrganizacionId_CuentaDestinoId",
                table: "AplicacionesSaldoCliente",
                columns: new[] { "OrganizacionId", "CuentaDestinoId" });

            migrationBuilder.CreateIndex(
                name: "IX_AplicacionesSaldoCliente_OrganizacionId_CuentaOrigenId",
                table: "AplicacionesSaldoCliente",
                columns: new[] { "OrganizacionId", "CuentaOrigenId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AbonosProveedor");

            migrationBuilder.DropTable(
                name: "AplicacionesSaldoCliente");

            migrationBuilder.DropColumn(
                name: "FechaPrimeraCuota",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FrecuenciaCuotas",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NumeroCuotas",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "AplicacionSaldoId",
                table: "MovimientosCuentaPorCobrar");

            migrationBuilder.DropColumn(
                name: "MonedaDeuda",
                table: "FacturasProveedor");

            migrationBuilder.DropColumn(
                name: "MontoAbonado",
                table: "FacturasProveedor");

            migrationBuilder.DropColumn(
                name: "FechaPrimeraCuota",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "FrecuenciaCuotas",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "NumeroCuotas",
                table: "CuentasPorCobrar");
        }
    }
}
