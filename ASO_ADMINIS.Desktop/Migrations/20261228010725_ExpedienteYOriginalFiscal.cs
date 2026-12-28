using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class ExpedienteYOriginalFiscal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConstanciaContingencia",
                table: "Ventas",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "FichaFiscalJson",
                table: "Ventas",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "FinContingencia",
                table: "Ventas",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferenciaFiscalJson",
                table: "Ventas",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "CondicionFrenteAlIva",
                table: "Organizaciones",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MedioFiscalPrincipal",
                table: "Organizaciones",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "OriginalesFiscales",
                columns: table => new
                {
                    VentaId = table.Column<int>(type: "int", nullable: false),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    Extension = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    Contenido = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    ArchivadoEl = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OriginalesFiscales", x => x.VentaId);
                    table.ForeignKey(
                        name: "FK_OriginalesFiscales_Ventas_VentaId",
                        column: x => x.VentaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER dbo.TR_OriginalesFiscales_Inalterables
                ON dbo.OriginalesFiscales
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 50032, ''El original fiscal archivado es inalterable.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OriginalesFiscales");

            migrationBuilder.DropColumn(
                name: "ConstanciaContingencia",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FichaFiscalJson",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FinContingencia",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ReferenciaFiscalJson",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CondicionFrenteAlIva",
                table: "Organizaciones");

            migrationBuilder.DropColumn(
                name: "MedioFiscalPrincipal",
                table: "Organizaciones");
        }
    }
}
