using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class ExpedienteContingenciaEditorViewModel : CrudEditorViewModelBase
{
    private readonly Venta _documento;
    private readonly VentasService _ventas;
    private ArchivoFiscalRecibido? _escaneo;
    private DateTime? _fechaRecuperacion;
    private bool _reporteRealizado;

    internal ExpedienteContingenciaEditorViewModel(Venta documento, VentasService ventas)
    {
        _documento = documento;
        _ventas = ventas;
        FechaRecuperacion = documento.FinContingencia;
        AdjuntarEscaneoCommand = new RelayCommand(() =>
        {
            try
            {
                if (EscaneoFiscal.ElegirPdf(out var nombre) is not { } archivo)
                    return;
                _escaneo = archivo;
                EscaneoTexto = nombre;
                OnPropertyChanged(nameof(EscaneoTexto));
                ErrorValidacion = null;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
            {
                ErrorValidacion = ex.Message;
            }
        });
    }

    public override string Titulo => $"Expediente · {_documento.NumeroComercial}";
    public DateTime? FechaRecuperacion
    {
        get => _fechaRecuperacion;
        set
        {
            if (SetProperty(ref _fechaRecuperacion, value))
                OnPropertyChanged(nameof(PlazoTexto));
        }
    }

    public bool PuedeFijarFecha => !_documento.FinContingencia.HasValue;
    public bool ReporteRealizado
    {
        get => _reporteRealizado;
        set => SetProperty(ref _reporteRealizado, value);
    }
    public string Constancia { get; set; } = string.Empty;
    public DateTime? FechaReporte { get; set; } = DateTime.Today;
    public string EscaneoTexto { get; private set; } = string.Empty;
    public ICommand AdjuntarEscaneoCommand { get; }
    public string PlazoTexto => VentasService.DiaLimiteReporteEnContingencia(_documento, FechaRecuperacion) is { } dia
        ? $"Fecha límite de reporte: {dia:dd/MM/yyyy}" : string.Empty;

    protected override bool Validar(out string? error)
    {
        if (FechaRecuperacion == _documento.FinContingencia && _escaneo is null && !ReporteRealizado)
        {
            error = "Indique la fecha de recuperación, adjunte el PDF o confirme el reporte realizado.";
            return false;
        }
        try
        {
            if (ReporteRealizado && FechaReporte is null)
            {
                error = "Indique la fecha en que se realizó el reporte.";
                return false;
            }
            _ventas.CompletarExpedienteContingencia(_documento.Id, FechaRecuperacion,
                ReporteRealizado ? Constancia : string.Empty, _escaneo, ReporteRealizado ? FechaReporte : null);
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateException or Microsoft.Data.SqlClient.SqlException)
        {
            Registro.Error(ex, "No se pudo guardar el expediente de contingencia de la venta {VentaId}", _documento.Id);
            error = "No se pudo confirmar el guardado. Revise el estado del expediente en Ventas antes de reintentar.";
            return false;
        }
    }
}
