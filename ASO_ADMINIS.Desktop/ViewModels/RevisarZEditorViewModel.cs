using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.ViewModels;

public enum ResultadoRevisionZ { SinEmitir, Emitido }

public sealed class RevisarZEditorViewModel(JornadaCaja jornada) : CrudEditorViewModelBase
{
    public override string Titulo => "Revisar reporte Z";
    public override string TextoAccion => "Registrar revisión";
    public override double AnchoEditor => Ancho.Estandar;
    public string Descripcion => $"Jornada del {jornada.Dia:dd/MM/yyyy} · máquina {jornada.SerialEmisor}";
    public string Motivo { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; } = DateTime.Today;
    public string Hora { get; set; } = string.Empty;
    public string Documentos { get; set; } = string.Empty;
    internal ResumenFiscal? Reporte { get; private set; }

    private ResultadoRevisionZ? _resultado;
    public ResultadoRevisionZ? Resultado
    {
        get => _resultado;
        set { if (SetProperty(ref _resultado, value)) OnPropertyChanged(nameof(PideReporte)); }
    }

    public bool PideReporte => Resultado == ResultadoRevisionZ.Emitido;
    public IReadOnlyList<ImporteReporte> Importes { get; } =
    [
        new("Exento"), new("Base general"), new("IVA general"), new("Base reducida"), new("IVA reducida"),
        new("Base adicional"), new("IVA adicional"), new("IGTF"), new("Total")
    ];

    protected override bool Validar(out string? error)
    {
        Reporte = null;
        if (Resultado is null || string.IsNullOrWhiteSpace(Motivo) || Motivo.Trim().Length > 500)
        {
            error = "Indica qué verificaste en la máquina y el motivo de la revisión.";
            return false;
        }
        if (PideReporte)
        {
            if (!int.TryParse(Numero, out var numero) || numero <= 0 ||
                !int.TryParse(Documentos, out var documentos) || documentos < 0 ||
                Fecha is not { } fecha || !TimeSpan.TryParseExact(Hora.Trim(), [@"hh\:mm", @"hh\:mm\:ss"], null, out var hora))
            {
                error = "Indica el número, los documentos, la fecha y la hora del reporte.";
                return false;
            }
            var valores = new decimal[Importes.Count];
            for (var i = 0; i < Importes.Count; i++)
            {
                if (!decimal.TryParse(Importes[i].Valor, out valores[i]) || valores[i] is <= -10000000000000000m or >= 10000000000000000m ||
                    decimal.Round(valores[i], 2) != valores[i])
                {
                    error = $"Indica el importe de {Importes[i].Etiqueta}, con hasta dos decimales.";
                    return false;
                }
            }
            Reporte = new ResumenFiscal(numero, fecha.Date + hora, documentos,
                valores[0], valores[1], valores[2], valores[3], valores[4], valores[5], valores[6], valores[7], valores[8]);
        }

        error = null;
        return true;
    }

    public sealed class ImporteReporte(string etiqueta)
    {
        public string Etiqueta { get; } = etiqueta;
        public string Valor { get; set; } = "0";
    }
}
