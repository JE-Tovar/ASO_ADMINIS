using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASO_ADMINIS.Desktop.Migrations
{
    /// <inheritdoc />
    public partial class AutorizarVentasYRegistrarCortesias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CortesiaAutorizadaFecha",
                table: "Ventas",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreditoAutorizadoFecha",
                table: "Ventas",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoCortesia",
                table: "Ventas",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "EsCortesia",
                table: "VentaLineas",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ClaveVentasHash",
                table: "Organizaciones",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ClaveVentasSalt",
                table: "Organizaciones",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CortesiaAutorizadaFecha",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CreditoAutorizadoFecha",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MotivoCortesia",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EsCortesia",
                table: "VentaLineas");

            migrationBuilder.DropColumn(
                name: "ClaveVentasHash",
                table: "Organizaciones");

            migrationBuilder.DropColumn(
                name: "ClaveVentasSalt",
                table: "Organizaciones");
        }
    }
}
