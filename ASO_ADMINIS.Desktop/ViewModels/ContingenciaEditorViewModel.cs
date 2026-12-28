using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class ContingenciaEditorViewModel : CrudEditorViewModelBase
{
    private readonly string error;
    private readonly Func<VentasService.DatosContingencia, Venta> _registrar;
    private bool _papelEmitido;
    private readonly Venta _documento;
    private Services.Fiscal.ArchivoFiscalRecibido? _escaneo;

    internal ContingenciaEditorViewModel(string error, Venta factura, VentasService ventas, bool permitirOde,
        Func<VentasService.DatosContingencia, Venta> registrar)
    {
        this.error = error;
        _registrar = registrar;
        _documento = factura;
        AdjuntarEscaneoCommand = new RelayCommand(() =>
        {
            try
            {
                if (EscaneoFiscal.ElegirPdf(out var nombre) is not { } escaneo)
                    return;
                _escaneo = escaneo;
                EscaneoTexto = nombre;
                OnPropertyChanged(nameof(EscaneoTexto));
                ErrorValidacion = null;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
            {
                ErrorValidacion = ex.Message;
            }
        });
        var sugerencia = ventas.SugerenciaContingencia();
        PuedeRegistrar = ventas.PuedeContingencia && sugerencia is not null;
        PuedeUsarOde = permitirOde;
        Ficha = DatosFacturaParaCaptura.Crear(factura, ventas.DatosEmisorParaCaptura);
        UsarOdeCommand = new RelayCommand(() =>
        {
            UsarOde = true;
            Cerrar(true);
        }, () => !PapelEmitido && !IntentoCaptura);
        _numeroControl = sugerencia?.NumeroControl ?? string.Empty;
        TalonarioTexto = sugerencia is null
            ? "No hay talonarios de contingencia con números libres. Un administrador tiene que cargar el rango autorizado en Administración · Contingencia."
            : $"Talonario {sugerencia.Rango.RangoTexto} ({sugerencia.Rango.Imprenta}): quedan {sugerencia.Quedan}. " +
              "Se propone el siguiente libre; corríjalo si usó otro formato.";
        PocosQuedan = sugerencia is null || sugerencia.PocosQuedan;
    }

    /// <summary>Qué talonario se usa y cuántos quedan.</summary>
    public string TalonarioTexto { get; }

    /// <summary>El talonario se acaba (o no hay): se resalta para que se pida otro a tiempo.</summary>
    public bool PocosQuedan { get; }

    public override string Titulo => "Emitir en contingencia";
    public override string TextoAccion => "Registrar en contingencia";

    public string Explicacion => $"{error}\n\n" + (PuedeRegistrar
        ? "Si la situación admite contingencia, llene el formato de imprenta autorizada y registre los datos del papel."
        : "Se necesita permiso de contingencia y un talonario autorizado con controles disponibles.");

    public override double AnchoEditor => Ancho.Estandar;
    public bool PuedeRegistrar { get; }
    public bool PuedeUsarOde { get; }
    public bool UsarOde { get; private set; }
    public ICommand UsarOdeCommand { get; }
    public ICommand AdjuntarEscaneoCommand { get; }
    public string EscaneoTexto { get; private set; } = string.Empty;
    public string Ficha { get; }
    public string Motivo { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; } = DateTime.Today;
    public string Hora { get; set; } = DateTime.Now.ToString("HH:mm:ss");
    public bool PapelEmitido
    {
        get => _papelEmitido;
        set
        {
            if (SetProperty(ref _papelEmitido, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    internal bool IntentoCaptura { get; private set; }
    internal Venta? Registrada { get; private set; }

    private string _numeroDocumento = string.Empty;
    public string NumeroDocumento
    {
        get => _numeroDocumento;
        set => SetProperty(ref _numeroDocumento, value);
    }

    private string _numeroControl = string.Empty;
    public string NumeroControl
    {
        get => _numeroControl;
        set => SetProperty(ref _numeroControl, value);
    }

    protected override bool Validar(out string? mensaje)
    {
        if (!PuedeRegistrar || !PapelEmitido)
        {
            mensaje = "Confirme que el documento se emitió en un formato autorizado por una causa de contingencia aplicable.";
            return false;
        }
        if (NumeroDocumento.Trim().Length is 0 or > 30 || string.IsNullOrWhiteSpace(NumeroControl) ||
            Motivo.Trim().Length is 0 or > 300)
        {
            mensaje = "Indique la serie y el folio, el control preimpreso y la causa de contingencia.";
            return false;
        }
        if (Fecha is not { } fecha || !TimeOnly.TryParse(Hora, out var hora) ||
            fecha.Date + hora.ToTimeSpan() > DateTime.Now)
        {
            mensaje = "Indique la fecha y hora en que se emitió el documento físico.";
            return false;
        }

        IntentoCaptura = true;
        try
        {
            Registrada = _registrar(new(NumeroDocumento, NumeroControl, fecha.Date + hora.ToTimeSpan(), Motivo,
                _escaneo, (_documento.Total, _documento.TotalIva, _documento.Igtf)));
            mensaje = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            mensaje = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateException or Microsoft.Data.SqlClient.SqlException)
        {
            Registro.Error(ex, "Error al registrar la factura de contingencia");
            mensaje = "No se confirmó el registro. Consulte el folio en Ventas antes de reintentar.";
            return false;
        }
    }
}
