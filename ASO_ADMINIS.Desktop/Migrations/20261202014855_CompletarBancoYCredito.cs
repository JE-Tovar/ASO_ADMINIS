using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class CompletarBancoYCredito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CargoClienteId",
                table: "MovimientosCuentaPorCobrar",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetencionIslrId",
                table: "MovimientosCuentaPorCobrar",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VencimientoCargo",
                table: "MovimientosCuentaPorCobrar",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LimiteCreditoBs",
                table: "Clientes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CargosCliente",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    CuentaPorCobrarId = table.Column<int>(type: "int", nullable: false),
                    Tipo = table.Column<int>(type: "int", nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Vencimiento = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Concepto = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Referencia = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    NotaDebitoId = table.Column<int>(type: "int", nullable: true),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaReversion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UsuarioReversionId = table.Column<int>(type: "int", nullable: true),
                    MotivoReversion = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CargosCliente", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CargosCliente_CuentasPorCobrar_CuentaPorCobrarId",
                        column: x => x.CuentaPorCobrarId,
                        principalTable: "CuentasPorCobrar",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RetencionesIslr",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    ClienteId = table.Column<int>(type: "int", nullable: false),
                    AgenteRif = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    Numero = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaReversion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UsuarioReversionId = table.Column<int>(type: "int", nullable: true),
                    MotivoReversion = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetencionesIslr", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AplicacionesRetencionIslr",
                columns: table => new
                {
                    CuentaPorCobrarId = table.Column<int>(type: "int", nullable: false),
                    RetencionIslrId = table.Column<int>(type: "int", nullable: false),
                    MontoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AplicacionesRetencionIslr", x => new { x.RetencionIslrId, x.CuentaPorCobrarId });
                    table.ForeignKey(
                        name: "FK_AplicacionesRetencionIslr_CuentasPorCobrar_CuentaPorCobrarId",
                        column: x => x.CuentaPorCobrarId,
                        principalTable: "CuentasPorCobrar",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AplicacionesRetencionIslr_RetencionesIslr_RetencionIslrId",
                        column: x => x.RetencionIslrId,
                        principalTable: "RetencionesIslr",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AplicacionesRetencionIslr_CuentaPorCobrarId",
                table: "AplicacionesRetencionIslr",
                column: "CuentaPorCobrarId");

            migrationBuilder.CreateIndex(
                name: "IX_CargosCliente_CuentaPorCobrarId",
                table: "CargosCliente",
                column: "CuentaPorCobrarId");

            migrationBuilder.CreateIndex(
                name: "IX_CargosCliente_OrganizacionId_CuentaPorCobrarId",
                table: "CargosCliente",
                columns: new[] { "OrganizacionId", "CuentaPorCobrarId" });

            migrationBuilder.CreateIndex(
                name: "IX_CargosCliente_OrganizacionId_NotaDebitoId",
                table: "CargosCliente",
                columns: new[] { "OrganizacionId", "NotaDebitoId" },
                unique: true,
                filter: "[NotaDebitoId] IS NOT NULL AND [FechaReversion] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIslr_OrganizacionId_AgenteRif_Numero",
                table: "RetencionesIslr",
                columns: new[] { "OrganizacionId", "AgenteRif", "Numero" },
                unique: true,
                filter: "[FechaReversion] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AplicacionesRetencionIslr");

            migrationBuilder.DropTable(
                name: "CargosCliente");

            migrationBuilder.DropTable(
                name: "RetencionesIslr");

            migrationBuilder.DropColumn(
                name: "CargoClienteId",
                table: "MovimientosCuentaPorCobrar");

            migrationBuilder.DropColumn(
                name: "RetencionIslrId",
                table: "MovimientosCuentaPorCobrar");

            migrationBuilder.DropColumn(
                name: "VencimientoCargo",
                table: "MovimientosCuentaPorCobrar");

            migrationBuilder.DropColumn(
                name: "LimiteCreditoBs",
                table: "Clientes");
        }
    }
}
