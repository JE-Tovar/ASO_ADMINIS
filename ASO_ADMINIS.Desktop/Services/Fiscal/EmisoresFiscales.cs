using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services.Fiscal;

public static class EmisoresFiscales
{
    public static IEmisorFiscal Crear()
    {
        var tipo = AppConfig.Valor("EmisorFiscal:Tipo");
        return new EmisorNoDisponible(tipo is null or "" or "Simulado" or "Ninguno"
            ? "No hay una máquina fiscal configurada."
            : "No hay un conector instalado para el emisor fiscal configurado.");
    }

    private sealed class EmisorNoDisponible(string detalle) : IEmisorFiscal
    {
        public string Nombre => "Emisor fiscal no disponible";
        public bool TieneReportesXZ => false;
        public bool EsFiscal => false;
        public EstadoEmisor ProbarConexion() => new(false, detalle);
        public ResultadoFiscal Emitir(Venta documento, Organizacion emisor) => throw new EmisorFiscalException(detalle);
        public string TransmitirContingencia(Venta documento, Organizacion emisor, ArchivoFiscalRecibido? escaneo = null) => throw new EmisorFiscalException(detalle);
        public ResumenFiscal ReporteX(string caja) => throw new EmisorFiscalException(detalle);
        public ResumenFiscal ReporteZ(string caja) => throw new EmisorFiscalException(detalle);
    }
}
