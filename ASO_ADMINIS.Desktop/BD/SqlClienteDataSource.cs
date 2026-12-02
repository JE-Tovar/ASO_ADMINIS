using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.BD;

public class SqlClienteDataSource : SqlCrudDataSource<Cliente, int>, IClienteDataSource
{
    public override void Update(Cliente item) => UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () => base.Update(item));
}
