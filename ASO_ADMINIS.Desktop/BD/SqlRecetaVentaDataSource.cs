using System.Linq.Expressions;
using ASO_ADMINIS.Desktop.Models;
using Microsoft.EntityFrameworkCore;

namespace ASO_ADMINIS.Desktop.BD;

internal sealed class SqlRecetaVentaDataSource : SqlAgregadoDataSource<RecetaVenta, int>
{
    protected override IQueryable<RecetaVenta> Incluir(IQueryable<RecetaVenta> consulta) =>
        consulta.Include(r => r.Materiales);

    protected override Expression<Func<RecetaVenta, bool>> PorId(int id) => r => r.Id == id;

    protected override IEnumerable<object> HijosDe(RecetaVenta raiz) => raiz.Materiales;

    protected override void CopiarHijos(RecetaVenta destino, RecetaVenta origen) =>
        destino.Materiales = origen.Materiales;
}
