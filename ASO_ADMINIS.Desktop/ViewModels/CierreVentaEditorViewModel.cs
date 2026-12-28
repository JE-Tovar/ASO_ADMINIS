using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class CierreVentaEditorViewModel : CrudEditorViewModelBase
{
    private readonly VentasService _ventas;
    private readonly bool _paraCashea;

    internal CierreVentaEditorViewModel(Venta borrador, VentasService ventas, IServicioDialogo dialogos, bool paraCashea = false)
    {
        _ventas = ventas;
        _paraCashea = paraCashea;
        Vista = borrador.Clonar();
        if (paraCashea)
            _ventas.Preparar(Vista, aplicarDescuentoAutomatico: false);
        AbrirPortalCommand = new RelayCommand(() =>
        {
            try { Process.Start(new ProcessStartInfo("https://www.seniat.gob.ve/") { UseShellExecute = true }); }
            catch (Win32Exception ex) { dialogos.Informar("Portal del SENIAT", ex.Message); }
        });
        CopiarDatosCommand = new RelayCommand(() =>
        {
            try { Clipboard.SetText(DatosFacturaParaCaptura.Crear(Vista, _ventas.DatosEmisorParaCaptura)); }
            catch (System.Runtime.InteropServices.ExternalException) { dialogos.Informar("Copiar datos", "El portapapeles está ocupado. Intente de nuevo."); }
        });
    }

    public override string Titulo => _paraCashea ? "Revisar importe para Cashea" : "Cerrar venta";
    public override string TextoAccion => _paraCashea ? "Continuar a Cashea" : "Confirmar documento";
    public ICommand AbrirPortalCommand { get; }
    public ICommand CopiarDatosCommand { get; }
    internal Venta Vista { get; }
    public string TipoTexto => Vista.TipoTexto;
    public bool EsFactura => !Vista.EsOrdenEntrega;
    public bool OfrecerComprobante => !_paraCashea && Vista.EsOrdenEntrega;
    public bool OfrecerPortal => !_paraCashea && EsFactura;
    public AccionComprobanteOde AccionOde { get; set; }
    public IReadOnlyList<OpcionComprobante> OpcionesOde { get; } =
    [
        new(AccionComprobanteOde.Ninguna, "Solo registrar"),
        new(AccionComprobanteOde.Ver, "Ver documento no fiscal"),
        new(AccionComprobanteOde.Imprimir, "Imprimir documento no fiscal")
    ];

    public sealed record OpcionComprobante(AccionComprobanteOde Valor, string Texto);
    public bool PuedeImprimir => !_paraCashea && EsFactura && _ventas.Emisor.PermiteImprimirCopia &&
        _ventas.Emisor.ProbarConexion().Disponible;
    public bool ImprimeAlEmitir => !_paraCashea && EsFactura && _ventas.Emisor.ImprimeAlEmitir &&
        _ventas.Emisor.ProbarConexion().Disponible;
    public bool Imprimir { get; set; }
    public bool PideDiferencia => Vista.FacturaDeOrdenEntrega && DiferenciaBs > 0m;
    private decimal DiferenciaBs => CalculoFiscal.Pendiente(Vista) + Vista.Vuelto;
    public PagoVentaEditorViewModel.OpcionMetodoPago? MedioDiferencia { get; set; }
    public IReadOnlyList<PagoVentaEditorViewModel.OpcionMetodoPago> MediosDiferencia { get; } =
        [.. PagoVentaEditorViewModel.Metodos.Where(m => m.Valor is MetodoPago.EfectivoBs ||
            TesoreriaService.EsPagoBancario(m.Valor) && !new VentaPago { Metodo = m.Valor }.EsDivisa)];
    public string ReferenciaDiferencia { get; set; } = string.Empty;
    internal VentaPago? Diferencia { get; private set; }

    public string Resumen
    {
        get
        {
            var totales = DatosFacturaParaCaptura.Totales(Vista);
            if (_paraCashea)
                return totales;
            var saldo = CalculoFiscal.Pendiente(Vista) + (Vista.FacturaDeOrdenEntrega ? Vista.Vuelto : 0m);
            return totales + (saldo < 0m
                ? $"\nVuelto previsto: Bs. {-saldo:N2}"
                : $"\nSaldo por cobrar: Bs. {saldo:N2}");
        }
    }

    protected override bool Validar(out string? error)
    {
        error = EsFactura && Vista.Lineas.Any(l => l.EsCortesia)
            ? "Cierre la cortesía como orden de entrega." : null;
        if (error is not null || !PideDiferencia)
            return error is null;
        if (MedioDiferencia is not { } medio ||
            VentasService.RequiereReferenciaPago(medio.Valor) && ReferenciaDiferencia.Trim().Length is 0 or > 60)
        {
            error = "Indique el medio y, cuando corresponda, la referencia del cobro de la diferencia.";
            return false;
        }
        Diferencia = new VentaPago
        {
            Metodo = medio.Valor, MontoBs = DiferenciaBs, Referencia = ReferenciaDiferencia.Trim()
        };
        return true;
    }
}

public enum AccionComprobanteOde
{
    Ninguna,
    Ver,
    Imprimir
}

internal static class DatosFacturaParaCaptura
{
    internal static string Totales(Venta venta)
    {
        var texto = $"Subtotal: Bs. {venta.Lineas.Sum(l => l.Monto + l.DescuentoBs):N2}\n" +
            $"Descuentos: Bs. {venta.DescuentoTotalBs:N2}\n";
        if (!venta.EsOrdenEntrega)
            texto += $"Exento: Bs. {venta.MontoExento:N2}\n" +
                $"Base general: Bs. {venta.BaseGeneral:N2} · IVA {venta.PorcentajeGeneral:0.##}%: Bs. {venta.IvaGeneral:N2}\n" +
                (venta.BaseReducida == 0m ? "" : $"Base reducida: Bs. {venta.BaseReducida:N2} · IVA {venta.PorcentajeReducida:0.##}%: Bs. {venta.IvaReducida:N2}\n") +
                (venta.BaseAdicional == 0m ? "" : $"Base adicional: Bs. {venta.BaseAdicional:N2} · IVA {venta.PorcentajeAdicional:0.##}%: Bs. {venta.IvaAdicional:N2}\n");
        if (venta.Igtf > 0m)
            texto += $"IGTF: Bs. {venta.Igtf:N2}\n";
        return texto + $"Total: Bs. {venta.Total:N2}";
    }

    internal static string Crear(Venta venta, string emisor) =>
        $"Datos del documento · {venta.TipoTexto}\n{emisor}\n\n" +
        $"Cliente: {venta.ClienteTexto}\n{venta.ClienteDireccion}\n{venta.ClienteCorreo}\n" +
        (TextosDeVenta.DocumentoAfectado(venta) is { Length: > 0 } afectado ? $"Documento afectado: {afectado}\n" : "") +
        $"\n{string.Join("\n", venta.Lineas.Select(l =>
            $"{l.Descripcion} · {l.Cantidad:0.###} × Bs. {l.PrecioUnitario:N2} · descuento Bs. {l.DescuentoBs:N2} · base Bs. {l.Monto:N2} · IVA Bs. {l.Iva:N2}"))}\n\n" +
        Totales(venta) + $"\nTasa BCV: {venta.TasaCambioUsada:N4} Bs./US$ · Referencia: US$ {venta.TotalUsd:N2}";
}
