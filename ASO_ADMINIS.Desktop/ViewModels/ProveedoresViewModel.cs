using System;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Página "Proveedores" de Ventas · Clientes-Proveedores: maestro de proveedores. Mismo
/// patrón que la página "Clientes": listado único, sin conmutador de padrones (el conmutador
/// es el de la pantalla contenedora); el encabezado lo pinta ella.
/// </summary>
public sealed class ProveedoresViewModel : PantallaCrudViewModel<Proveedor, int>
{
    private readonly IProveedorDataSource _proveedores;

    public ProveedoresViewModel(Modulo modulo, Submodulo submodulo)
        : this(modulo, submodulo, DataSourceFactory.CrearProveedores(), new ServicioDialogo(), SesionActual.Instancia)
    {
    }

    private ProveedoresViewModel(Modulo modulo,
                                 Submodulo submodulo,
                                 IProveedorDataSource proveedores,
                                 IServicioDialogo dialogos,
                                 ISesionActual sesion)
        : base(modulo, submodulo, proveedores, dialogos, sesion)
    {
        _proveedores = proveedores;
    }

    protected override string ModuloPermiso => "Proveedores";

    protected override bool CoincideBusqueda(Proveedor item, string texto) =>
        item.Nombre.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.Rif.Contains(texto, StringComparison.OrdinalIgnoreCase)
        || item.Telefono.Contains(texto, StringComparison.OrdinalIgnoreCase);

    protected override Proveedor CrearNuevo() => new() { Activo = true };

    protected override CrudEditorViewModelBase<Proveedor> CrearEditor(Proveedor item) =>
        new ProveedorEditorViewModel(item, _proveedores);
}
