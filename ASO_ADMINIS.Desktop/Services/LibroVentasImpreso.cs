using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

internal static class LibroVentasImpreso
{
    public static void Imprimir(LibroVentas libro, Organizacion organizacion)
    {
        var dialogo = new PrintDialog();
        if (dialogo.ShowDialog() != true)
            return;

        var documento = Documento(libro, organizacion, dialogo.PrintableAreaWidth, dialogo.PrintableAreaHeight);
        dialogo.PrintDocument(((IDocumentPaginatorSource)documento).DocumentPaginator, Titulo(libro));
    }

    internal static FlowDocument Documento(LibroVentas libro, Organizacion org, double ancho, double alto)
    {
        var documento = new FlowDocument
        {
            PageWidth = ancho,
            PageHeight = alto,
            PagePadding = new Thickness(32),
            ColumnWidth = ancho,
            FontFamily = new FontFamily("Arial"),
            FontSize = 11,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        var titulo = new Paragraph(new Run(Titulo(libro)))
        {
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            KeepWithNext = true
        };
        documento.Blocks.Add(titulo);
        documento.Blocks.Add(new Paragraph(new Run(
            $"{org.RazonSocial} · RIF {org.Rif}\n{libro.Desde:dd/MM/yyyy} al {libro.Hasta:dd/MM/yyyy} · Importes en Bs."))
        {
            KeepWithNext = true
        });

        foreach (var fila in libro.Filas)
        {
            var encabezado = Campos(
                ("Op.", fila.Operacion.ToString()), ("Fecha", fila.FechaTexto),
                ("Tipo", fila.EsOrdenEntrega ? "Orden de entrega" : fila.TipoDocumento),
                ("N° interno", libro.EsGeneral ? fila.NumeroInterno : ""),
                ("Cliente", fila.NombreCliente), ("RIF / C.I.", fila.RifCliente));
            var parrafo = Entrada(encabezado);
            AgregarLinea(parrafo, Campos(
                ("Transacción", fila.TipoTransaccion), ("Factura", fila.NumeroFactura),
                ("Control", fila.NumeroControl), ("Nota", fila.NumeroNota),
                ("Factura afectada", fila.NumeroFacturaAfectada), ("Serial / Z", fila.SerialZ),
                ("Tasa BCV", fila.TasaBcvTexto)));
            AgregarImportes(parrafo, fila);
            documento.Blocks.Add(parrafo);
        }

        var totales = Entrada("Totales del período");
        AgregarImportes(totales, libro.Totales);
        documento.Blocks.Add(totales);
        return documento;
    }

    private static string Titulo(LibroVentas libro) =>
        libro.EsGeneral ? "Libro de ventas general" : "Libro de ventas fiscal";

    private static Paragraph Entrada(string encabezado) => new(new Bold(new Run(encabezado)))
    {
        KeepTogether = true,
        Margin = new Thickness(0, 0, 0, 8),
        Padding = new Thickness(0, 5, 0, 0),
        BorderThickness = new Thickness(0, 0.5, 0, 0),
        BorderBrush = Brushes.Gray
    };

    private static void AgregarImportes(Paragraph parrafo, FilaLibroVentas f)
    {
        string Monto(decimal bs) => bs == 0m ? string.Empty : bs.ToString("N2");
        string Porcentaje(decimal porcentaje) => porcentaje == 0m ? string.Empty : $"{porcentaje:0.##} %";

        AgregarLinea(parrafo, Campos(
            (f.EsOrdenEntrega ? "Total orden" : "Total con IVA", f.TotalConIva.ToString("N2")),
            ("Exentas / no sujetas", Monto(f.Exento)),
            ("IGTF", Monto(f.Igtf)), ("IVA retenido", Monto(f.IvaRetenido)),
            ("Comprobante de retención", f.ComprobanteRetencion)));
        AgregarLinea(parrafo, Campos(
            ("Base general", Monto(f.BaseGeneral)), ("Alícuota general", Porcentaje(f.PorcentajeGeneral)),
            ("IVA general", Monto(f.IvaGeneral)), ("Base reducida", Monto(f.BaseReducida)),
            ("Alícuota reducida", Porcentaje(f.PorcentajeReducida)), ("IVA reducido", Monto(f.IvaReducida)),
            ("Base adicional", Monto(f.BaseAdicional)), ("Alícuota adicional", Porcentaje(f.PorcentajeAdicional)),
            ("IVA adicional", Monto(f.IvaAdicional))));
    }

    private static string Campos(params (string Etiqueta, string Valor)[] campos) =>
        string.Join("  ·  ", campos.Where(c => !string.IsNullOrWhiteSpace(c.Valor))
            .Select(c => $"{c.Etiqueta} {c.Valor}"));

    private static void AgregarLinea(Paragraph parrafo, string texto)
    {
        if (texto.Length == 0)
            return;
        parrafo.Inlines.Add(new LineBreak());
        parrafo.Inlines.Add(new Run(texto));
    }
}
