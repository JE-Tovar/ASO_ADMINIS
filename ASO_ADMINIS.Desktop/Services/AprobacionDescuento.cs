using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

internal sealed class AprobacionDescuento(Venta borrador, Usuario usuario, int organizacionId)
{
    private readonly decimal _tasa = borrador.TasaCambioUsada;
    private readonly decimal _general = borrador.DescuentoGeneralPorcentaje;
    private readonly Renglon[] _renglones = borrador.Lineas.Select(Renglon.De).ToArray();

    public int UsuarioId { get; } = usuario.Id;
    public string Nombre { get; } = usuario.NombreCompleto;
    public DateTime Fecha { get; } = DateTime.Now;

    public bool Corresponde(Venta venta, int organizacion) =>
        organizacion == organizacionId && venta.TasaCambioUsada == _tasa &&
        venta.DescuentoGeneralPorcentaje == _general &&
        _renglones.SequenceEqual(venta.Lineas.Select(Renglon.De));

    private sealed record Renglon(int? Articulo, decimal Cantidad, decimal Precio, TipoAlicuota Alicuota, decimal Descuento)
    {
        public static Renglon De(VentaLinea l) =>
            new(l.ArticuloId, l.Cantidad, l.PrecioUnitarioUsd, l.Alicuota, l.DescuentoPorcentaje);
    }
}
