using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class AgregarGastosFijosYTasaBcv : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConceptoGastoFijoId",
                table: "GastosVarios",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaBcvPago",
                table: "GastosVarios",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MonedaPago",
                table: "FacturasProveedor",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoPagoBs",
                table: "FacturasProveedor",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaBcvPago",
                table: "FacturasProveedor",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ConceptosGastosFijos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    Nombre = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Categoria = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Beneficiario = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Activo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConceptosGastosFijos", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GastosVarios_OrganizacionId_ConceptoGastoFijoId",
                table: "GastosVarios",
                columns: new[] { "OrganizacionId", "ConceptoGastoFijoId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConceptosGastosFijos_OrganizacionId",
                table: "ConceptosGastosFijos",
                column: "OrganizacionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConceptosGastosFijos");

            migrationBuilder.DropIndex(
                name: "IX_GastosVarios_OrganizacionId_ConceptoGastoFijoId",
                table: "GastosVarios");

            migrationBuilder.DropColumn(
                name: "ConceptoGastoFijoId",
                table: "GastosVarios");

            migrationBuilder.DropColumn(
                name: "TasaBcvPago",
                table: "GastosVarios");

            migrationBuilder.DropColumn(
                name: "MonedaPago",
                table: "FacturasProveedor");

            migrationBuilder.DropColumn(
                name: "MontoPagoBs",
                table: "FacturasProveedor");

            migrationBuilder.DropColumn(
                name: "TasaBcvPago",
                table: "FacturasProveedor");
        }
    }
}
