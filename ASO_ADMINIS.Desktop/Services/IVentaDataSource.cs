using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>
/// Documentos fiscales de venta. <c>Update</c> y <c>Delete</c> lanzan: un documento emitido
/// es inalterable. Lo único que cambia después de emitir tiene su método propio.
/// </summary>
public interface IVentaDataSource : ICrudDataSource<Venta, int>
{
    PaginaRegistroVentas ConsultarRegistro(FiltroRegistroVentas filtro, int pagina, int? documento = null);
    ResumenRegistroVentas ResumirRegistro(AmbitoRegistroVentas ambito, DateTime hoy);

    /// <summary>Un documento de contingencia ya transmitido al emisor fiscal.</summary>
    void MarcarTransmitido(int id, DateTime cuando, string constancia = "");
    void RegistrarFinContingencia(int id, DateTime fecha);
    void ArchivarOriginal(OriginalFiscal archivo);
    OriginalFiscal? ObtenerOriginal(int ventaId);

    /// <summary>Estampa el reporte Z en los documentos que cerró (solo los que aún no tenían).</summary>
    void EstamparZ(IReadOnlyCollection<int> ids, int numeroZ);
}
