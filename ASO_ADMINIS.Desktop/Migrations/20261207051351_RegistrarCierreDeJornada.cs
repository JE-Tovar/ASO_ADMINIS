using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class RegistrarCierreDeJornada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SinArqueo",
                table: "Turnos",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "JornadasCaja",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizacionId = table.Column<int>(type: "int", nullable: false),
                    CajaId = table.Column<int>(type: "int", nullable: false),
                    Dia = table.Column<DateTime>(type: "date", nullable: false),
                    Estado = table.Column<int>(type: "int", nullable: false),
                    RequiereZ = table.Column<bool>(type: "bit", nullable: false),
                    IntentoZ = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IntentadoEl = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SerialEmisor = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CierreZId = table.Column<int>(type: "int", nullable: true),
                    CerradaEl = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CerradaPorId = table.Column<int>(type: "int", nullable: true),
                    RevisadaPorId = table.Column<int>(type: "int", nullable: true),
                    RevisadaEl = table.Column<DateTime>(type: "datetime2", nullable: true),
                    MotivoRevision = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JornadasCaja", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JornadasCaja_Cajas_CajaId",
                        column: x => x.CajaId,
                        principalTable: "Cajas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JornadasCaja_CierresZ_CierreZId",
                        column: x => x.CierreZId,
                        principalTable: "CierresZ",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JornadasCaja_CajaId",
                table: "JornadasCaja",
                column: "CajaId");

            migrationBuilder.CreateIndex(
                name: "IX_JornadasCaja_CierreZId",
                table: "JornadasCaja",
                column: "CierreZId");

            migrationBuilder.CreateIndex(
                name: "IX_JornadasCaja_OrganizacionId_CajaId_Dia",
                table: "JornadasCaja",
                columns: new[] { "OrganizacionId", "CajaId", "Dia" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JornadasCaja");

            migrationBuilder.DropColumn(
                name: "SinArqueo",
                table: "Turnos");
        }
    }
}
