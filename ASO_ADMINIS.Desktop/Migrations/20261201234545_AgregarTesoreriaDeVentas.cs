using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class AgregarTesoreriaDeVentas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaId",
                table: "VentaPagos",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EntregasEfectivo",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    TurnoId = table.Column<int>(type: "int", nullable: false),
                    Moneda = table.Column<int>(type: "int", nullable: false),
                    MontoEntregado = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FondoRetenido = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntregasEfectivo", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntregasEfectivo_Turnos_TurnoId",
                        column: x => x.TurnoId,
                        principalTable: "Turnos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IngresosTesoreria",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Tipo = table.Column<int>(type: "int", nullable: false),
                    Comision = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IngresosTesoreria", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AplicacionesIngresoTesoreria",
                columns: table => new
                {
                    Origen = table.Column<int>(type: "int", nullable: false),
                    OrigenId = table.Column<int>(type: "int", nullable: false),
                    IngresoTesoreriaId = table.Column<int>(type: "int", nullable: false),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AplicacionesIngresoTesoreria", x => new { x.IngresoTesoreriaId, x.Origen, x.OrigenId });
                    table.ForeignKey(
                        name: "FK_AplicacionesIngresoTesoreria_IngresosTesoreria_IngresoTesoreriaId",
                        column: x => x.IngresoTesoreriaId,
                        principalTable: "IngresosTesoreria",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EntregasEfectivo_OrganizacionId_TurnoId_Moneda",
                table: "EntregasEfectivo",
                columns: new[] { "OrganizacionId", "TurnoId", "Moneda" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntregasEfectivo_TurnoId",
                table: "EntregasEfectivo",
                column: "TurnoId");

            migrationBuilder.CreateIndex(
                name: "IX_IngresosTesoreria_OrganizacionId",
                table: "IngresosTesoreria",
                column: "OrganizacionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AplicacionesIngresoTesoreria");

            migrationBuilder.DropTable(
                name: "EntregasEfectivo");

            migrationBuilder.DropTable(
                name: "IngresosTesoreria");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaId",
                table: "VentaPagos");
        }
    }
}
