using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

internal sealed class PrecioRecetaCambioException() : InvalidOperationException(
    "Cambió el precio, el porcentaje o el IVA de una receta. Revise el total antes de emitir.");

public sealed partial class VentasService
{
    internal void VerificarPreciosRecetas(Venta borrador)
    {
        if (!borrador.Lineas.Any(l => l.GrupoRecetaId.HasValue))
            return;
        var actual = borrador.Clonar();
        FijarDesdeCatalogo(actual);
        Preparar(actual);
        ExigirImportesRecetasConfirmados(borrador, actual);
    }

    internal IReadOnlyList<Articulo> CatalogoParaRecetas() => _inventario.ParaVender();

    private static string? ErrorRecetas(Venta factura)
    {
        if (factura.Lineas.Any(l => l.GrupoRecetaId is null && l.PorcentajeManoObra is not null))
            return "La mano de obra porcentual requiere una receta.";
        foreach (var grupo in factura.Lineas.Where(l => l.GrupoRecetaId.HasValue).GroupBy(l => l.GrupoRecetaId))
        {
            var servicios = grupo.Where(l => l.EsServicio).ToArray();
            if (grupo.Key == Guid.Empty || servicios is not [var servicio] || servicio.Cantidad != 1m ||
                !RecetasVentaService.PorcentajeValido(servicio.PorcentajeManoObra) ||
                string.IsNullOrWhiteSpace(servicio.NombreReceta) || servicio.NombreReceta.Length > 100 ||
                grupo.Any(l => l.NombreReceta != servicio.NombreReceta) ||
                !grupo.Any(l => !l.EsServicio) ||
                grupo.Where(l => !l.EsServicio).GroupBy(l => l.ArticuloId).Any(g => g.Count() > 1) ||
                grupo.Any(l => !l.EsServicio && l.PorcentajeManoObra is not null))
                return "Cada receta debe tener materiales y un servicio con porcentaje de mano de obra vigente.";
        }
        return null;
    }

    private static void CalcularManoDeObra(Venta factura, Organizacion organizacion)
    {
        foreach (var grupo in factura.Lineas.Where(l => l.GrupoRecetaId.HasValue).GroupBy(l => l.GrupoRecetaId))
        {
            var baseMateriales = grupo.Where(l => !l.EsServicio).Sum(l => l.Monto);
            foreach (var servicio in grupo.Where(l => l.EsServicio))
            {
                servicio.PrecioUnitario = CalculoFiscal.Redondear(baseMateriales * (servicio.PorcentajeManoObra ?? 0m) / 100m);
                servicio.PrecioUnitarioUsd = factura.TasaCambioUsada > 0m
                    ? CalculoFiscal.Redondear(servicio.PrecioUnitario / factura.TasaCambioUsada)
                    : 0m;
                CalculoFiscal.CalcularLinea(servicio, organizacion, factura.TasaCambioUsada,
                    precioEnUsd: false, aplicaIva: !factura.EsOrdenEntrega);
            }
        }
    }

    private static void ExigirImportesRecetasConfirmados(Venta borrador, Venta preparada)
    {
        if (!preparada.Lineas.Any(l => l.GrupoRecetaId.HasValue))
            return;
        foreach (var (anterior, actual) in borrador.Lineas.Zip(preparada.Lineas))
        {
            if (anterior.PrecioUnitario != actual.PrecioUnitario || anterior.PorcentajeManoObra != actual.PorcentajeManoObra
                || anterior.Alicuota != actual.Alicuota || anterior.PorcentajeIva != actual.PorcentajeIva)
                throw new PrecioRecetaCambioException();
        }
    }
}
