using System.Collections.Generic;
using System.Linq;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.BD;

/// <summary>Catálogo de artículos (bienes y servicios), ordenado por código.</summary>
public class SqlArticuloDataSource : SqlCrudDataSource<Articulo, int>, IArticuloDataSource
{
    public IReadOnlySet<int> IdsConFoto()
    {
        using var db = new AsoAdminisDbContext();
        return db.Set<FotoArticulo>().Select(f => f.ArticuloId).ToHashSet();
    }

    public byte[]? LeerFoto(int articuloId)
    {
        using var db = new AsoAdminisDbContext();
        return db.Set<FotoArticulo>().Where(f => f.ArticuloId == articuloId)
            .Select(f => f.Datos).SingleOrDefault();
    }

    public override Articulo Add(Articulo item) => item.CambiarFoto
        ? UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var guardado = base.Add(item);
            GuardarFoto(guardado);
            return guardado;
        })
        : base.Add(item);

    public override void Update(Articulo item)
    {
        if (!item.CambiarFoto)
        {
            base.Update(item);
            return;
        }

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            base.Update(item);
            GuardarFoto(item);
            return true;
        });
    }

    private static void GuardarFoto(Articulo item)
    {
        using var db = new AsoAdminisDbContext();
        var fotos = db.Set<FotoArticulo>();
        var actual = fotos.SingleOrDefault(f => f.ArticuloId == item.Id);
        if (item.FotoPendiente is { Length: > 0 } datos)
        {
            if (actual is null)
                fotos.Add(new FotoArticulo { ArticuloId = item.Id, Datos = datos });
            else
                actual.Datos = datos;
        }
        else if (actual is not null)
            fotos.Remove(actual);

        db.SaveChanges();
    }
    protected override IQueryable<Articulo> Ordenar(IQueryable<Articulo> consulta)
        => consulta.OrderBy(a => a.Codigo);

    public IEnumerable<Articulo> GetActivos()
        => Consultar(q => q.Where(a => a.Activo).OrderBy(a => a.Codigo));
}
