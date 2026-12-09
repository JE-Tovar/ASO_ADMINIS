using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed class DescuentosPorPagoService(
    ICrudDataSource<ReglaDescuentoPago, int> reglas,
    ISesionActual sesion,
    Func<Organizacion?>? organizacion = null)
{
    public bool PuedeConfigurar =>
        sesion.UsuarioActual is { Activo: true, DebeCambiarPassword: false } usuario &&
        (organizacion is null ? Ambito.Actual : organizacion()) is { } org &&
        usuario.OrganizacionId == org.Id &&
        usuario.Rol is Rol.AdministradorOrganizacion or Rol.Desarrollador;

    public IReadOnlyList<ReglaDescuentoPago> Listar()
    {
        ExigirPermiso();
        return reglas.GetAll().ToList();
    }

    public void Guardar(MetodoPago metodo, decimal porcentaje)
    {
        ExigirPermiso();
        if (!Enum.IsDefined(metodo) || metodo == MetodoPago.Cashea)
            throw new InvalidOperationException("Selecciona un medio disponible para descuentos automáticos.");
        if (porcentaje is < 0m or >= 100m || decimal.Round(porcentaje, 2) != porcentaje)
            throw new InvalidOperationException("Indique un porcentaje entre 0 y 99,99, con hasta dos decimales.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var regla = reglas.GetAll().SingleOrDefault(r => r.Metodo == metodo);
            if (regla is null && porcentaje > 0)
                reglas.Add(new ReglaDescuentoPago { Metodo = metodo, Porcentaje = porcentaje });
            else if (regla is not null && porcentaje == 0)
                reglas.Delete(regla.Id);
            else if (regla is not null)
            {
                regla.Porcentaje = porcentaje;
                reglas.Update(regla);
            }
        });
    }

    private void ExigirPermiso()
    {
        if (!PuedeConfigurar)
            throw new InvalidOperationException("Solo un administrador puede configurar descuentos por medio de pago.");
    }
}
