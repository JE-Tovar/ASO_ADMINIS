using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

internal enum AccionProtegidaVenta
{
    Credito,
    Cortesia,
    Descuento
}

internal sealed class AprobacionVenta(
    Venta venta, AccionProtegidaVenta accion, Usuario operador, int organizacionId, string versionClave)
{
    private readonly Huella _huella = Huella.De(venta, accion);
    private readonly Renglon[] _renglones = Renglones(venta, accion);
    private bool _consumida;

    public int UsuarioId { get; } = operador.Id;
    public string Operador { get; } = operador.NombreCompleto;
    public DateTime Fecha { get; } = DateTime.Now;

    public bool Corresponde(Venta actual, int organizacion, int usuario, string version) =>
        !_consumida && organizacion == organizacionId && usuario == UsuarioId && version == versionClave &&
        _huella == Huella.De(actual, accion) && _renglones.SequenceEqual(Renglones(actual, accion));

    public void Consumir() => _consumida = true;

    private static Renglon[] Renglones(Venta venta, AccionProtegidaVenta accion) =>
        venta.Lineas.Select(l => new Renglon(l.ArticuloId, l.Cantidad, l.PrecioUnitarioUsd, l.Alicuota,
            accion == AccionProtegidaVenta.Descuento ? l.DescuentoPorcentaje : 0m, l.EsCortesia,
            l.GrupoRecetaId, l.PorcentajeManoObra, l.GrupoRecetaId.HasValue ? l.PrecioUnitario : 0m)).ToArray();

    private sealed record Renglon(int? Articulo, decimal Cantidad, decimal Precio, TipoAlicuota Alicuota,
        decimal Descuento, bool Cortesia, Guid? GrupoReceta, decimal? ManoObra, decimal PrecioBsReceta);

    private sealed record Huella(Guid Id, TipoDocumentoVenta Tipo, decimal Tasa, string Datos,
        decimal Importe, DateTime? PrimeraCuota, int Cuotas, FrecuenciaCuotas Frecuencia)
    {
        public static Huella De(Venta venta, AccionProtegidaVenta accion) => accion switch
        {
            AccionProtegidaVenta.Credito => new(venta.BorradorId, venta.Tipo, venta.TasaCambioUsada,
                IdentificacionCliente.Normalizar(venta.ClienteRif) ?? venta.ClienteRif.Trim(), CalculoFiscal.Pendiente(venta),
                (venta.FechaPrimeraCuota ?? venta.FechaVencimientoCredito)?.Date,
                venta.NumeroCuotas, venta.FrecuenciaCuotas),
            AccionProtegidaVenta.Cortesia => new(venta.BorradorId, venta.Tipo, venta.TasaCambioUsada,
                venta.MotivoCortesia.Trim(), 0m, null, 0, default),
            _ => new(venta.BorradorId, venta.Tipo, venta.TasaCambioUsada, string.Empty,
                venta.DescuentoGeneralPorcentaje, null, 0, default)
        };
    }
}
