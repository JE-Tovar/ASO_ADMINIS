using System.Collections.ObjectModel;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Configuration;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Navigation;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

public sealed class RecetasVentaViewModel : PantallaViewModelBase
{
    private readonly ISesionActual _sesion = SesionActual.Instancia;
    private readonly IServicioDialogo _dialogos = new ServicioDialogo();
    private readonly RecetasVentaService _servicio;
    private RecetaVenta? _seleccionada;

    public RecetasVentaViewModel(Modulo modulo, Submodulo submodulo) : base(modulo, submodulo)
    {
        _servicio = DataSourceFactory.CrearRecetas(_sesion);
        NuevaCommand = new RelayCommand(() => Editar(null), PuedeAdministrar);
        EditarCommand = new RelayCommand(() => Editar(Seleccionada), () => Seleccionada is not null && PuedeAdministrar());
        Recargar();
    }

    public ICommand NuevaCommand { get; }
    public ICommand EditarCommand { get; }
    public ObservableCollection<RecetaVenta> Recetas { get; } = [];

    public RecetaVenta? Seleccionada
    {
        get => _seleccionada;
        set { if (SetProperty(ref _seleccionada, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    private bool PuedeAdministrar() => _sesion.Puede(Permisos.Recetas.Administrar);

    public override void Recargar()
    {
        var id = Seleccionada?.Id;
        Recetas.Clear();
        if (!_sesion.Puede(Permisos.Ver("Ventas.Recetas")))
            return;
        foreach (var receta in _servicio.Listar(soloActivas: false))
            Recetas.Add(receta);
        Seleccionada = Recetas.FirstOrDefault(r => r.Id == id);
    }

    private void Editar(RecetaVenta? receta)
    {
        var fuente = DataSourceFactory.CrearArticulos();
        var articulos = fuente.GetAll().ToList();
        var inventario = new InventarioService(fuente,
            DataSourceFactory.CrearEntradasInventario(), DataSourceFactory.CrearSalidasInventario());
        inventario.RellenarExistencias(articulos);
        var editor = new RecetaEditorViewModel(articulos, true, inicial: receta, guardar: _servicio.Guardar,
            etiquetas: FormatoEtiqueta.Vigente());
        if (_dialogos.MostrarEditor(editor))
            Recargar();
    }
}

public sealed class RecetaEditorViewModel : CrudEditorViewModelBase
{
    private readonly IReadOnlyDictionary<int, Articulo> _articulos;
    private readonly RecetaVenta? _inicial;
    private readonly Action<RecetaVenta>? _guardar;
    private readonly bool _editarGrupo;
    private Articulo? _servicio;
    private string _nombre = string.Empty;

    public RecetaEditorViewModel(IReadOnlyList<Articulo> articulos, bool esPlantilla,
        RecetaVenta? inicial = null, Action<RecetaVenta>? guardar = null,
        FormatoEtiqueta? etiquetas = null, bool editarGrupo = false)
    {
        _articulos = articulos.ToDictionary(x => x.Id);
        _inicial = inicial;
        _guardar = guardar;
        _editarGrupo = editarGrupo;
        EsPlantilla = esPlantilla;
        Servicios = [.. articulos.Where(a => a.Activo && a.EsServicio &&
            RecetasVentaService.PorcentajeValido(a.PorcentajeManoObra)).OrderBy(a => a.Descripcion)];
        Buscador = new BuscadorArticulosViewModel(
            [.. articulos.Where(a => a.Activo && !a.EsServicio)], AgregarMaterial, etiquetas);
        QuitarCommand = new RelayCommand<RenglonRecetaEditor>(fila => Materiales.Remove(fila));
        if (inicial is not null)
            Cargar(inicial);
    }

    public override string Titulo => EsPlantilla ? (_inicial is null ? "Nueva receta" : "Editar receta")
        : _editarGrupo ? "Editar receta del documento" : "Agregar receta al documento";
    public override string TextoAccion => EsPlantilla ? "Guardar" : _editarGrupo ? "Aplicar cambios" : "Agregar";
    public override double AnchoEditor => Ancho.Amplio;
    public bool EsPlantilla { get; }
    public bool Activa { get; set; } = true;
    public string Nombre { get => _nombre; set => SetProperty(ref _nombre, value); }
    public IReadOnlyList<Articulo> Servicios { get; }
    public ObservableCollection<RenglonRecetaEditor> Materiales { get; } = [];
    public BuscadorArticulosViewModel Buscador { get; }
    public ICommand QuitarCommand { get; }
    public RecetaVenta? Resultado { get; private set; }

    public Articulo? Servicio
    {
        get => _servicio;
        set
        {
            if (SetProperty(ref _servicio, value))
                OnPropertyChanged(nameof(PorcentajeTexto));
        }
    }

    public string PorcentajeTexto => Servicio?.PorcentajeManoObra is { } p
        ? $"{p:0.##} % del subtotal de materiales antes de IVA y descuentos"
        : "El porcentaje se configura en Ventas · Servicios.";

    private void Cargar(RecetaVenta receta)
    {
        Nombre = receta.Nombre;
        Servicio = Servicios.FirstOrDefault(a => a.Id == receta.ServicioId);
        if (EsPlantilla)
            Activa = receta.Activa;
        Materiales.Clear();
        foreach (var material in receta.Materiales)
            Materiales.Add(new RenglonRecetaEditor(material.ArticuloId, _articulos.GetValueOrDefault(material.ArticuloId),
                material.Cantidad.ToString("0.###")));
    }

    private void AgregarMaterial(Articulo articulo, decimal? cantidad)
    {
        var existente = Materiales.FirstOrDefault(x => x.ArticuloId == articulo.Id);
        if (existente is not null)
        {
            if (cantidad.HasValue || !articulo.EsGranel)
                existente.Cantidad = (existente.CantidadValor + (cantidad ?? 1m)).ToString("0.###");
            return;
        }

        Materiales.Add(new RenglonRecetaEditor(articulo.Id, articulo,
            cantidad?.ToString("0.###") ?? (articulo.EsGranel ? string.Empty : "1")));
    }

    protected override bool Validar(out string? error)
    {
        try
        {
            var nombre = Nombre.Trim();
            if (!EsPlantilla && nombre.Length == 0)
            {
                nombre = Servicio?.Descripcion ?? string.Empty;
                if (nombre.Length > 100)
                    nombre = nombre[..100];
            }
            if (nombre.Length is 0 or > 100)
                throw new InvalidOperationException("Indique un nombre para la receta de hasta 100 caracteres.");
            if (!EsPlantilla || Activa)
                RecetasVentaService.ValidarComposicion(Servicio, [.. Materiales.Select(m => (m.Articulo, m.CantidadValor))],
                    permitirSinMateriales: EsPlantilla);

            var receta = new RecetaVenta
            {
                Id = EsPlantilla ? _inicial?.Id ?? 0 : 0, Version = EsPlantilla ? _inicial?.Version : null,
                Nombre = nombre, Activa = Activa, ServicioId = Servicio?.Id ?? _inicial?.ServicioId ?? 0,
                Materiales = [.. Materiales.Select(m => new MaterialRecetaVenta
                    { ArticuloId = m.ArticuloId, Cantidad = m.CantidadValor })]
            };
            _guardar?.Invoke(receta);
            Resultado = receta;
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

public sealed class RenglonRecetaEditor(int articuloId, Articulo? articulo, string cantidad) : ViewModelBase
{
    private string _cantidad = cantidad;
    public int ArticuloId { get; } = articuloId;
    public Articulo? Articulo { get; } = articulo;
    public string Codigo => Articulo?.Codigo ?? $"#{ArticuloId}";
    public string Descripcion => Articulo?.Descripcion ?? "Artículo no disponible";
    public string Disponible => Articulo is { Activo: true, EsServicio: false } ? Articulo.DisponibleTexto : "No disponible";
    public string Precio => Articulo is null ? "—" : Articulo.PrecioVenta > 0m ? Articulo.PrecioVentaTexto : "Sin precio";
    public bool FaltaExistencia => Articulo is not { Activo: true, EsServicio: false } ||
        Articulo.Existencia <= 0m || CantidadValor > Articulo.Existencia;
    public string Cantidad
    {
        get => _cantidad;
        set { if (SetProperty(ref _cantidad, value)) OnPropertyChanged(nameof(FaltaExistencia)); }
    }
    public decimal CantidadValor => decimal.TryParse(Cantidad, out var valor) ? valor : 0m;
}
