using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed class RecetasVentaService(ICrudDataSource<RecetaVenta, int> recetas, IArticuloDataSource articulos, ISesionActual sesion)
{
    internal static void GuardarServicio(Articulo servicio, IArticuloDataSource catalogo, InventarioService inventario, ISesionActual sesion)
    {
        if (!servicio.EsServicio || !sesion.Puede(servicio.Id == 0 ? Permisos.Servicios.Crear : Permisos.Servicios.Editar))
            throw new InvalidOperationException("No tienes permiso para guardar este servicio.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var anterior = servicio.Id == 0 ? null : catalogo.GetById(servicio.Id);
            if (servicio.Id != 0 && anterior is not { EsServicio: true })
                throw new InvalidOperationException("El servicio ya no está disponible.");
            if (servicio.PorcentajeManoObra != anterior?.PorcentajeManoObra && !sesion.Puede(Permisos.Servicios.ConfigurarManoObra))
                throw new InvalidOperationException("No tienes permiso para configurar el porcentaje de mano de obra.");
            if (!inventario.Validar(servicio, out var error))
                throw new InvalidOperationException(error);
            if (anterior is null)
                catalogo.Add(servicio);
            else
                catalogo.Update(servicio);
        });
    }

    public IReadOnlyList<RecetaVenta> Listar(bool soloActivas)
    {
        if (!sesion.Puede(Permisos.Ver("Ventas.Recetas")) &&
            !(soloActivas && sesion.Puede(Permisos.Ventas.Crear)))
            throw new InvalidOperationException("No tienes permiso para consultar recetas.");

        return recetas.GetAll().Where(r => !soloActivas || r.Activa).OrderBy(r => r.Nombre).ToList();
    }

    public void Guardar(RecetaVenta receta)
    {
        if (!sesion.Puede(Permisos.Recetas.Administrar))
            throw new InvalidOperationException("No tienes permiso para administrar recetas.");

        receta.Nombre = receta.Nombre.Trim();
        if (receta.Nombre.Length is 0 or > 100)
            throw new InvalidOperationException("Indique un nombre para la receta de hasta 100 caracteres.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (recetas.GetAll().Any(r => r.Id != receta.Id &&
                r.Nombre.Equals(receta.Nombre, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Ya existe una receta con ese nombre.");

            if (receta.Activa)
                ValidarComposicion(articulos.GetById(receta.ServicioId),
                    receta.Materiales.Select(m => (articulos.GetById(m.ArticuloId), m.Cantidad)).ToList(),
                    permitirSinMateriales: true);

            if (receta.Id == 0)
                recetas.Add(receta);
            else
                recetas.Update(receta);
        });
    }

    internal static bool PorcentajeValido(decimal? valor) =>
        valor is > 0m and < 1000m && Math.Round(valor.Value, 2) == valor.Value;

    internal static bool CantidadValida(Articulo material, decimal cantidad) =>
        cantidad is > 0m and < 1_000_000_000_000_000m && Math.Round(cantidad, 3) == cantidad &&
        (material.EsGranel || decimal.Truncate(cantidad) == cantidad);

    internal static void ValidarComposicion(Articulo? servicio, IReadOnlyList<(Articulo? Articulo, decimal Cantidad)> materiales,
        bool permitirSinMateriales = false)
    {
        if (servicio is not { Activo: true, EsServicio: true } || !PorcentajeValido(servicio.PorcentajeManoObra))
            throw new InvalidOperationException("Seleccione un servicio activo con porcentaje de mano de obra configurado.");
        if (materiales.Count == 0 && !permitirSinMateriales)
            throw new InvalidOperationException("Agregue al menos un material a la receta.");
        foreach (var (articulo, cantidad) in materiales)
        {
            if (articulo is not { Activo: true, EsServicio: false })
                throw new InvalidOperationException($"Retire el material que ya no está disponible: {articulo?.Etiqueta ?? "artículo fuera del catálogo"}.");
            if (articulo.PrecioVenta <= 0m)
                throw new InvalidOperationException($"Configure el precio de venta de {articulo.Etiqueta} en Inventario · Almacén.");
            if (!CantidadValida(articulo, cantidad))
                throw new InvalidOperationException($"Revise la cantidad de {articulo.Etiqueta} en {articulo.UnidadCorta}.");
        }
        if (materiales.Select(m => m.Articulo!.Id).Distinct().Count() != materiales.Count)
            throw new InvalidOperationException("Sume las cantidades de un mismo material dentro de la receta.");
    }
}
