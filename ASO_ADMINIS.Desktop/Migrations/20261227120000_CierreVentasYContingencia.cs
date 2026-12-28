using ASO_ADMINIS.Desktop.BD;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ASO_ADMINIS.Desktop.Migrations;

[DbContext(typeof(AsoAdminisDbContext))]
[Migration("20261227120000_CierreVentasYContingencia")]
public sealed class CierreVentasYContingencia : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "MotivoContingencia", table: "Ventas", type: "nvarchar(300)",
            maxLength: 300, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<bool>(name: "RegistradoEnOrdenEntrega", table: "VentaPagos", type: "bit",
            nullable: false, defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "MotivoContingencia", table: "Ventas");
        migrationBuilder.DropColumn(name: "RegistradoEnOrdenEntrega", table: "VentaPagos");
    }
}
