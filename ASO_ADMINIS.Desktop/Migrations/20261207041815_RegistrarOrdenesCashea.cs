using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class RegistrarOrdenesCashea : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrdenesCashea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Numero = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Estado = table.Column<int>(type: "int", nullable: false),
                    IntentoEmision = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BorradorJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InicialBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FinanciadoBs = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Cliente = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Caja = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CajaId = table.Column<int>(type: "int", nullable: true),
                    TurnoId = table.Column<int>(type: "int", nullable: true),
                    ConfirmadaPorId = table.Column<int>(type: "int", nullable: false),
                    ConfirmadaEl = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FacturaId = table.Column<int>(type: "int", nullable: true),
                    NumeroFiscal = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VinculadaPorId = table.Column<int>(type: "int", nullable: true),
                    VinculadaEl = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevisadaPorId = table.Column<int>(type: "int", nullable: true),
                    RevisadaEl = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdenesCashea", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrdenesCashea_Ventas_FacturaId",
                        column: x => x.FacturaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_FacturaId",
                table: "OrdenesCashea",
                column: "FacturaId");

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_OrganizacionId_FacturaId",
                table: "OrdenesCashea",
                columns: new[] { "OrganizacionId", "FacturaId" },
                unique: true,
                filter: "[FacturaId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_OrganizacionId_Numero",
                table: "OrdenesCashea",
                columns: new[] { "OrganizacionId", "Numero" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrdenesCashea");
        }
    }
}
