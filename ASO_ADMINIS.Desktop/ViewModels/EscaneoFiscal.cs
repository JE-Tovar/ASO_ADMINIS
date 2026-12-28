using System.IO;
using Microsoft.Win32;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.ViewModels;

internal static class EscaneoFiscal
{
    internal static ArchivoFiscalRecibido? ElegirPdf(out string nombre)
    {
        nombre = string.Empty;
        var selector = new OpenFileDialog
        {
            Title = "Adjuntar escaneo del documento de papel", Filter = "Documento PDF (*.pdf)|*.pdf"
        };
        if (selector.ShowDialog() != true)
            return null;

        using var archivo = File.OpenRead(selector.FileName);
        if (archivo.Length is <= 0 or > ArchivoFiscalRecibido.MaximoBytes)
            throw new InvalidOperationException("Adjunte un PDF de hasta 10 MB.");
        var bytes = new byte[(int)archivo.Length];
        archivo.ReadExactly(bytes);
        var escaneo = new ArchivoFiscalRecibido(".pdf", bytes);
        escaneo.Validar();
        nombre = Path.GetFileName(selector.FileName);
        return escaneo;
    }
}
