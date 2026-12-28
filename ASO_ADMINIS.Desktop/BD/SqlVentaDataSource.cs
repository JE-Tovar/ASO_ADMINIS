using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using Microsoft.EntityFrameworkCore;

namespace ASO_ADMINIS.Desktop.BD;

/// <summary>
/// Documentos fiscales de venta. Renglones y pagos son colecciones propias (<c>OwnsMany</c>),
/// así que vienen solos con la raíz.
///
/// Un documento emitido es inalterable (ver <c>AsoAdminisDbContext.ProtegerDocumentosFiscales</c>):
/// no hay <see cref="Update"/> ni <see cref="Delete"/>. Las dos únicas escrituras legítimas
/// después de emitir tienen su método, que carga la fila rastreada y toca solo su campo.
/// </summary>
public class SqlVentaDataSource : SqlCrudDataSource<Venta, int>, IVentaDataSource
{
    public PaginaRegistroVentas ConsultarRegistro(FiltroRegistroVentas filtro, int pagina, int? documento = null)
    {
        using var context = new AsoAdminisDbContext();
        var consulta = ConsultaRegistroVentas.Filtrar(context.Ventas.AsNoTracking(), filtro);
        return ConsultaRegistroVentas.Paginar(consulta.AsSplitQuery(), pagina, documento);
    }

    public ResumenRegistroVentas ResumirRegistro(AmbitoRegistroVentas ambito, DateTime hoy)
    {
        using var context = new AsoAdminisDbContext();
        return ConsultaRegistroVentas.Resumir(context.Ventas.AsNoTracking(), ambito, hoy);
    }

    public override void Update(Venta item) =>
        throw new InvalidOperationException("Un documento fiscal no se modifica: se corrige con una nota de crédito o de débito.");

    public override void Delete(int id) =>
        throw new InvalidOperationException("Un documento fiscal no se elimina: se corrige con una nota de crédito.");

    public void MarcarTransmitido(int id, DateTime cuando, string constancia = "")
    {
        using var context = new AsoAdminisDbContext();
        var venta = context.Ventas.First(v => v.Id == id);
        venta.Estado = EstadoVenta.Registrada;
        venta.FechaTransmision = cuando;
        venta.ConstanciaContingencia = constancia;
        context.SaveChanges();
    }

    public void RegistrarFinContingencia(int id, DateTime fecha)
    {
        using var context = new AsoAdminisDbContext();
        var venta = context.Ventas.First(v => v.Id == id && v.Estado == EstadoVenta.PendienteTransmitir);
        venta.FinContingencia = fecha;
        context.SaveChanges();
    }

    public void ArchivarOriginal(OriginalFiscal archivo)
    {
        using var context = new AsoAdminisDbContext();
        var organizacionId = OrganizacionDelDocumentoFiscal(context, archivo.VentaId).SingleOrDefault();
        if (organizacionId is null)
            throw new InvalidOperationException("El original no corresponde a un documento fiscal de esta organización.");
        new Services.Fiscal.ArchivoFiscalRecibido(archivo.Extension, archivo.Contenido).Validar();
        archivo.OrganizacionId = organizacionId.Value;
        context.OriginalesFiscales.Add(archivo);
        context.SaveChanges();
    }

    internal static IQueryable<int?> OrganizacionDelDocumentoFiscal(AsoAdminisDbContext context, int ventaId) =>
        context.Ventas.Where(v => v.Id == ventaId && v.Tipo != TipoDocumentoVenta.OrdenEntrega)
            .Select(v => (int?)v.OrganizacionId);

    public OriginalFiscal? ObtenerOriginal(int ventaId)
    {
        using var context = new AsoAdminisDbContext();
        return context.OriginalesFiscales.SingleOrDefault(a => a.VentaId == ventaId);
    }

    public void EstamparZ(IReadOnlyCollection<int> ids, int numeroZ)
    {
        using var context = new AsoAdminisDbContext();
        foreach (var venta in context.Ventas.Where(v => ids.Contains(v.Id) && v.NumeroZ == null))
            venta.NumeroZ = numeroZ;
        context.SaveChanges();
    }
}
