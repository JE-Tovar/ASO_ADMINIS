using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class AgregarDescuentosCasheaYReembolsos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DescuentoAprobadoFecha",
                table: "Ventas",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescuentoAprobadoPor",
                table: "Ventas",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "DescuentoAprobadoPorId",
                table: "Ventas",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DescuentoAutomaticoPorcentaje",
                table: "Ventas",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DescuentoGeneralPorcentaje",
                table: "Ventas",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DescuentoBs",
                table: "VentaLineas",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DescuentoPorcentaje",
                table: "VentaLineas",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "RenglonFactura",
                table: "VentaLineas",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MovimientosCashea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    FacturaId = table.Column<int>(type: "int", nullable: false),
                    NotaCreditoId = table.Column<int>(type: "int", nullable: true),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Referencia = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ComisionBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ReducePendienteBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CuentaId = table.Column<int>(type: "int", nullable: true),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimientosCashea", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReembolsosVenta",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    FacturaId = table.Column<int>(type: "int", nullable: false),
                    NotaCreditoId = table.Column<int>(type: "int", nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Moneda = table.Column<int>(type: "int", nullable: false),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TasaBcv = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    CuentaId = table.Column<int>(type: "int", nullable: true),
                    TurnoId = table.Column<int>(type: "int", nullable: true),
                    Referencia = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Motivo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaAnulacion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AnuladoPorId = table.Column<int>(type: "int", nullable: true),
                    MotivoAnulacion = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReembolsosVenta", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReglasDescuentoPago",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Metodo = table.Column<int>(type: "int", nullable: false),
                    Porcentaje = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReglasDescuentoPago", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosCashea_OrganizacionId_FacturaId_Referencia",
                table: "MovimientosCashea",
                columns: new[] { "OrganizacionId", "FacturaId", "Referencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReembolsosVenta_OrganizacionId_NotaCreditoId",
                table: "ReembolsosVenta",
                columns: new[] { "OrganizacionId", "NotaCreditoId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReembolsosVenta_OrganizacionId_TurnoId",
                table: "ReembolsosVenta",
                columns: new[] { "OrganizacionId", "TurnoId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReglasDescuentoPago_OrganizacionId_Metodo",
                table: "ReglasDescuentoPago",
                columns: new[] { "OrganizacionId", "Metodo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovimientosCashea");

            migrationBuilder.DropTable(
                name: "ReembolsosVenta");

            migrationBuilder.DropTable(
                name: "ReglasDescuentoPago");

            migrationBuilder.DropColumn(
                name: "DescuentoAprobadoFecha",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoAprobadoPor",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoAprobadoPorId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoAutomaticoPorcentaje",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoGeneralPorcentaje",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoBs",
                table: "VentaLineas");

            migrationBuilder.DropColumn(
                name: "DescuentoPorcentaje",
                table: "VentaLineas");

            migrationBuilder.DropColumn(
                name: "RenglonFactura",
                table: "VentaLineas");
        }
    }
}
