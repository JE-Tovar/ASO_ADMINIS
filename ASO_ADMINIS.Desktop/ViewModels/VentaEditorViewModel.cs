using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services;

namespace ASO_ADMINIS.Desktop.ViewModels;

/// <summary>
/// Emisión de una factura: cliente, renglones (carrito) y pagos (uno o varios), con el
/// desglose fiscal en vivo — bases por alícuota, IVA, IGTF y total.
///
/// El cálculo NO vive aquí: el editor arma el borrador y le pide a
/// <see cref="VentasService.Preparar"/> que lo calcule, que es exactamente lo que el servicio
/// repite al emitir. Así lo que se ve es lo que se emite. La validación de fondo (existencia,
/// cliente, cuadre de pagos) también es del servicio.
///
/// Los montos van en Bs a la tasa BCV vigente al abrir el editor. El precio de cada renglón NO
/// se escribe: es el del artículo o servicio en su catálogo (en US$), y el servicio lo vuelve a
/// fijar desde la base al emitir. Los pagos en divisa se escriben en US$.
/// </summary>
public sealed class VentaEditorViewModel : CrudEditorViewModelBase<Venta>
{
    private readonly Venta _original;
    private readonly VentasService _servicio;
    private readonly decimal _tasa;
    private readonly IServicioDialogo _dialogos;
    private readonly FormatoEtiqueta? _etiquetas;
    private LineaVentaEditorViewModel? _lineaSeleccionada;
    private int _siguienteReceta = 1;
    private string _descuentoGeneral = string.Empty;
    private OrdenCasheaEditorViewModel? _editorCashea;
    private Venta? _borradorCashea;

    public string DescuentoGeneral
    {
        get => _descuentoGeneral;
        set { if (SetProperty(ref _descuentoGeneral, value)) Recalcular(); }
    }

    internal static decimal LeerDescuento(string texto) =>
        string.IsNullOrWhiteSpace(texto) ? 0m : decimal.TryParse(texto, out var porcentaje) ? porcentaje : -1m;

    public VentaEditorViewModel(Venta original,
                                IReadOnlyList<Articulo> articulos,
                                ClientesService clientes,
                                VentasService servicio,
                                decimal? tasaCambio,
                                FormatoEtiqueta? etiquetas = null,
                                IServicioDialogo? dialogos = null,
                                Func<IReadOnlyList<RecetaVenta>>? leerRecetas = null)
    {
        _original = original.Clonar();
        _servicio = servicio;
        _tasa = tasaCambio ?? 0m;
        _dialogos = dialogos ?? new ServicioDialogo();
        _etiquetas = etiquetas;

        Articulos = articulos;
        _clientes = clientes;
        Condiciones = [new OpcionCondicion(CondicionVenta.Contado, "Contado"), new OpcionCondicion(CondicionVenta.Credito, "Crédito")];
        _condicionSeleccionada = Condiciones[0];

        ElegirClienteCommand = new RelayCommand<Cliente>(c => { if (c is not null) UsarCliente(c); });
        ConfirmarClienteCommand = new RelayCommand(ConfirmarCliente);
        BajarClienteCommand = new RelayCommand(() => MoverSugerencia(+1));
        SubirClienteCommand = new RelayCommand(() => MoverSugerencia(-1));
        CerrarSugerenciasCommand = new RelayCommand(() => MostrarSugerencias = false);
        LimpiarClienteCommand = new RelayCommand(LimpiarCliente);

        Lineas.CollectionChanged += AlCambiarColeccion;
        Pagos.CollectionChanged += AlCambiarColeccion;

        Buscador = new BuscadorArticulosViewModel(
            [.. articulos.Where(a => !a.EsServicioDeReceta)], AgregarArticulo, etiquetas,
            recetas: leerRecetas?.Invoke(), alElegirReceta: receta => AbrirReceta(receta));
        QuitarLineaCommand = new RelayCommand<LineaVentaEditorViewModel>(QuitarLinea);
        EditarRecetaCommand = new RelayCommand(() =>
        {
            if (LineaSeleccionada?.GrupoRecetaId is { } grupo)
                EditarReceta(grupo);
        }, () => PuedeEditarVenta && LineaSeleccionada?.GrupoRecetaId is not null);
        AgregarPagoCommand = new RelayCommand(() => Pagos.Add(NuevoPago()));
        QuitarPagoCommand = new RelayCommand<PagoVentaEditorViewModel>(p => { if (p is not null) Pagos.Remove(p); });
        CobrarRestoCommand = new RelayCommand(CobrarResto);
        CreditoYCortesiasCommand = new RelayCommand(() => MostrarAccion(false), () => Lineas.Count > 0);
        AplicarDescuentosCommand = new RelayCommand(() => MostrarAccion(true), () => Lineas.Count > 0 && !EsCortesiaCompleta);
        HabilitarCasheaCommand = new RelayCommand(HabilitarCashea, () =>
            _servicio.CasheaDisponible && PuedeEditarVenta && !EsCredito &&
            !EsCortesiaCompleta && Lineas.Any(l => l.ArticuloSeleccionado is not null));

        Pagos.Add(NuevoPago());
        Recalcular();
    }

    public ICommand CreditoYCortesiasCommand { get; }
    public ICommand AplicarDescuentosCommand { get; }
    public ICommand HabilitarCasheaCommand { get; }
    public ICommand EditarRecetaCommand { get; }
    public LineaVentaEditorViewModel? LineaSeleccionada
    {
        get => _lineaSeleccionada;
        set { if (SetProperty(ref _lineaSeleccionada, value)) CommandManager.InvalidateRequerySuggested(); }
    }
    public bool EsCortesiaCompleta => _calculado.EsCortesiaCompleta;
    public bool PuedeEditarVenta => _borradorCashea is null;
    public bool MuestraPagos => !EsCortesiaCompleta && PuedeEditarVenta;
    public string CasheaConfirmadaTexto => _borradorCashea?.Pagos.FirstOrDefault(p => p.Metodo == MetodoPago.Cashea) is { } pago
        ? $"Orden {pago.Referencia} · Inicial Bs. {_borradorCashea.Total - pago.MontoBs:N2} · Financiado Bs. {pago.MontoBs:N2}"
        : string.Empty;
    public string CondicionTexto => EsCortesiaCompleta ? "Cortesía completa" : CondicionSeleccionada.Texto;

    private void MostrarAccion(bool descuentos)
    {
        var editor = new AccionVentaEditorViewModel(ObtenerResultado(), _servicio, descuentos);
        if (_dialogos.MostrarEditor(editor) && editor.Resultado is { } resultado)
            AplicarAccion(resultado);
    }

    internal void AplicarAccion(Venta resultado)
    {
        var cambioTipo = _original.Tipo != resultado.Tipo;
        _original.Tipo = resultado.Tipo;
        _original.MotivoCortesia = resultado.MotivoCortesia;
        _original.Aprobaciones.Clear();
        foreach (var aprobacion in resultado.Aprobaciones)
            _original.Aprobaciones.Add(aprobacion.Key, aprobacion.Value);

        foreach (var (vm, linea) in Lineas.Where(l => l.ArticuloSeleccionado is not null).Zip(resultado.Lineas))
        {
            vm.EsCortesia = linea.EsCortesia;
            vm.Descuento = linea.DescuentoPorcentaje.ToString("0.##");
        }
        DescuentoGeneral = resultado.DescuentoGeneralPorcentaje.ToString("0.##");
        if (resultado.EsCortesiaCompleta)
            Pagos.Clear();
        if (resultado.CondicionPago == CondicionVenta.Credito)
        {
            if (Pagos.FirstOrDefault(p => p.EsPagoCashea && p.MontoValor <= 0m) is { } pagoVacio)
                Pagos.Remove(pagoVacio);
            FechaVencimiento = (resultado.FechaPrimeraCuota ?? resultado.FechaVencimientoCredito)!.Value;
            NumeroCuotas = resultado.NumeroCuotas.ToString();
            Frecuencia = Frecuencias.Single(f => f.Valor == resultado.FrecuenciaCuotas);
        }
        CondicionSeleccionada = Condiciones.Single(c => c.Valor == resultado.CondicionPago);
        if (cambioTipo)
        {
            foreach (var nombre in new[] { nameof(EsFactura), nameof(EmisorTexto) })
                OnPropertyChanged(nombre);
        }
        Recalcular();
    }

    private void HabilitarCashea()
    {
        var factura = ObtenerResultado();
        if (!ConfirmarPreciosRecetas(factura, out var error))
        {
            _dialogos.Informar("Revise la receta", error!);
            return;
        }
        var cierre = new CierreVentaEditorViewModel(factura, _servicio, _dialogos, paraCashea: true);
        if (!_dialogos.MostrarEditor(cierre))
            return;
        factura = cierre.Vista;
        if (_editorCashea is null)
            _editorCashea = new OrdenCasheaEditorViewModel(factura, _servicio, _dialogos);
        else
            _editorCashea.ActualizarFactura(factura);

        if (!_dialogos.MostrarEditor(_editorCashea) || _editorCashea.Confirmada is not { } confirmada)
            return;

        _borradorCashea = confirmada;
        _editorCashea = null;
        OnPropertyChanged(nameof(PuedeEditarVenta));
        OnPropertyChanged(nameof(CasheaConfirmadaTexto));
        Recalcular();
    }

    public bool EsFactura => !_original.EsOrdenEntrega;
    public override string Titulo => "Nueva venta";
    public override string TextoAccion => "Cerrar venta";
    internal CierreVentaEditorViewModel? CierreConfirmado { get; private set; }
    internal Venta? VentaConfirmada { get; private set; }

    internal bool PuedeCambiarAOrdenEntrega => _borradorCashea is null || _servicio.PuedePasarCasheaAOrden(_borradorCashea);

    internal bool CambiarAOrdenEntrega()
    {
        if (!PuedeCambiarAOrdenEntrega)
            return false;
        if (_borradorCashea is not null)
        {
            _borradorCashea.Tipo = TipoDocumentoVenta.OrdenEntrega;
            _servicio.Preparar(_borradorCashea);
        }
        CambiarTipoParaCierre(TipoDocumentoVenta.OrdenEntrega);
        return true;
    }

    private void CambiarTipoParaCierre(TipoDocumentoVenta tipo)
    {
        _original.Tipo = tipo;
        OnPropertyChanged(nameof(EsFactura));
        OnPropertyChanged(nameof(EmisorTexto));
        Recalcular();
    }
    public override double AnchoEditor => Ancho.Amplio;

    /// <summary>Trabajo de mostrador: abre maximizada, con los renglones a todo el alto.</summary>
    public override bool AbreMaximizado => true;

    public IReadOnlyList<Articulo> Articulos { get; }

    public string TasaTexto => _tasa > 0
        ? $"Tasa BCV: Bs. {_tasa:N4} por US$ · los precios son los del catálogo, en US$ sin IVA."
        : "Sin tasa de cambio registrada: no se puede facturar hasta actualizarla.";

    public string EmisorTexto => $"Vista previa: {Venta.TextoDe(_original.Tipo)}";

    public sealed record OpcionCondicion(CondicionVenta Valor, string Texto);
    public IReadOnlyList<OpcionCondicion> Condiciones { get; }

    private OpcionCondicion _condicionSeleccionada = new(CondicionVenta.Contado, "Contado");
    public OpcionCondicion CondicionSeleccionada
    {
        get => _condicionSeleccionada;
        set
        {
            if (!SetProperty(ref _condicionSeleccionada, value))
                return;
            OnPropertyChanged(nameof(EsCredito));
            OnPropertyChanged(nameof(TituloPagos));
            Recalcular();
        }
    }

    public bool EsCredito => CondicionSeleccionada.Valor == CondicionVenta.Credito;
    public string TituloPagos => EsCredito ? "Pagos iniciales (opcionales)" : "Pagos";

    private DateTime _fechaVencimiento = DateTime.Today.AddDays(30);
    private string _numeroCuotas = "1";
    private OpcionFrecuencia _frecuencia = new(FrecuenciaCuotas.Mensual, "Mensual");
    public sealed record OpcionFrecuencia(FrecuenciaCuotas Valor, string Texto);
    public IReadOnlyList<OpcionFrecuencia> Frecuencias { get; } =
        [new(FrecuenciaCuotas.Mensual, "Mensual"), new(FrecuenciaCuotas.Semanal, "Semanal"),
         new(FrecuenciaCuotas.Quincenal, "Cada 15 días")];
    public string NumeroCuotas
    {
        get => _numeroCuotas;
        set { if (SetProperty(ref _numeroCuotas, value)) Recalcular(); }
    }
    private int CantidadCuotas => int.TryParse(NumeroCuotas, out var cantidad) ? cantidad : 0;
    public OpcionFrecuencia Frecuencia
    {
        get => _frecuencia;
        set { if (value is not null && SetProperty(ref _frecuencia, value)) Recalcular(); }
    }
    public string PlanCuotasTexto
    {
        get
        {
            var saldo = CalculoFiscal.Pendiente(_calculado);
            return PlanCuotasCredito.Validar(CantidadCuotas, saldo, Frecuencia.Valor,
                FechaVencimiento, DateTime.Today, out var ultima, out _) && saldo > 0m
                ? $"Capital Bs {saldo:N2} · última cuota {ultima:dd/MM/yyyy}" : "";
        }
    }
    public DateTime FechaVencimiento
    {
        get => _fechaVencimiento;
        set { if (SetProperty(ref _fechaVencimiento, value)) Recalcular(); }
    }

    // ---------------------------------------------------------------- Cliente
    //
    // Los cinco datos se escriben aquí. El campo RIF/C.I. sugiere clientes de la lista mientras se
    // escribe (por identificación o por nombre) y autocompleta si lo escrito es exactamente la
    // identificación de uno. Al emitir, VentasService da de alta al cliente nuevo o pone al día
    // su ficha (ClientesService.RegistrarDesdeFactura).

    private readonly ClientesService _clientes;

    /// <summary>El cliente de la lista cuyos datos se cargaron (null = nuevo o sin escribir).</summary>
    private Cliente? _clienteCargado;

    public ICommand ElegirClienteCommand { get; }
    public ICommand ConfirmarClienteCommand { get; }
    public ICommand BajarClienteCommand { get; }
    public ICommand SubirClienteCommand { get; }
    public ICommand CerrarSugerenciasCommand { get; }
    public ICommand LimpiarClienteCommand { get; }

    public ObservableCollection<Cliente> Sugerencias { get; } = [];

    private Cliente? _sugerenciaSeleccionada;
    public Cliente? SugerenciaSeleccionada
    {
        get => _sugerenciaSeleccionada;
        set => SetProperty(ref _sugerenciaSeleccionada, value);
    }

    private bool _mostrarSugerencias;
    public bool MostrarSugerencias
    {
        get => _mostrarSugerencias;
        set => SetProperty(ref _mostrarSugerencias, value);
    }

    private bool _cargando;

    private string _clienteRif = string.Empty;
    public string ClienteRif
    {
        get => _clienteRif;
        set
        {
            if (!SetProperty(ref _clienteRif, value ?? string.Empty))
                return;
            OnPropertyChanged(nameof(ClienteRifAyuda));
            if (_cargando)
                return;

            // Si cambió la identificación, el cliente cargado ya no es el de esta factura. Lo que se
            // había autocompletado y nadie tocó se borra: al teclear una cédula, "V-1234567" puede
            // ser otra persona a medio camino de "V-12345678", y sus datos no deben quedarse.
            if (_clienteCargado is { } anterior && !ClientesService.MismaIdentificacion(anterior.Rif, _clienteRif))
            {
                _clienteCargado = null;
                _cargando = true;
                try
                {
                    if (ClienteNombre == anterior.Nombre) ClienteNombre = string.Empty;
                    if (ClienteDireccion == anterior.DireccionFiscal) ClienteDireccion = string.Empty;
                    if (ClienteTelefono == anterior.Telefono) ClienteTelefono = string.Empty;
                    if (ClienteCorreo == anterior.Correo) ClienteCorreo = string.Empty;
                }
                finally
                {
                    _cargando = false;
                }
            }

            // Identificación exacta de alguien de la lista: se carga en el acto.
            if (_clienteCargado is null && _clientes.PorIdentificacion(_clienteRif) is { } exacto)
            {
                UsarCliente(exacto);
                return;
            }

            ActualizarSugerencias();
            AvisarEstadoCliente();
        }
    }

    public string ClienteRifAyuda => string.IsNullOrWhiteSpace(ClienteRif)
        ? "Busque por RIF, cédula, pasaporte (PAS-00AB123) o nombre."
        : IdentificacionCliente.Normalizar(ClienteRif) is null
            ? "Buscando por nombre: elija de la lista o escriba la identificación."
            : IdentificacionCliente.Error(ClienteRif) ?? $"✓ {IdentificacionCliente.TipoTexto(ClienteRif)}";

    private string _clienteNombre = string.Empty;
    public string ClienteNombre
    {
        get => _clienteNombre;
        set => SetProperty(ref _clienteNombre, value);
    }

    private string _clienteDireccion = string.Empty;
    public string ClienteDireccion
    {
        get => _clienteDireccion;
        set => SetProperty(ref _clienteDireccion, value);
    }

    private string _clienteTelefono = string.Empty;
    public string ClienteTelefono
    {
        get => _clienteTelefono;
        set => SetProperty(ref _clienteTelefono, value);
    }

    private string _clienteCorreo = string.Empty;
    public string ClienteCorreo
    {
        get => _clienteCorreo;
        set
        {
            if (SetProperty(ref _clienteCorreo, value))
                OnPropertyChanged(nameof(ClienteCorreoAyuda));
        }
    }

    public string ClienteCorreoAyuda => ClientesService.CorreoValido(ClienteCorreo)
        ? "Opcional."
        : "No parece un correo (nombre@dominio.com).";

    public bool EsConsumidorFinal => string.IsNullOrWhiteSpace(ClienteRif);
    public bool EsClienteRegistrado => _clienteCargado is not null;
    public bool EsClienteNuevo => !EsConsumidorFinal && _clienteCargado is null && IdentificacionCliente.Normalizar(ClienteRif) is not null;

    public string EstadoClienteTexto => EsConsumidorFinal
        ? "Faltan los datos del cliente"
        : EsClienteRegistrado
            ? "Cliente registrado"
            : EsClienteNuevo
                ? "Cliente nuevo: se agregará a la lista al emitir"
                : "Identificación incompleta";

    private void AvisarEstadoCliente()
    {
        OnPropertyChanged(nameof(EsConsumidorFinal));
        OnPropertyChanged(nameof(EsClienteRegistrado));
        OnPropertyChanged(nameof(EsClienteNuevo));
        OnPropertyChanged(nameof(EstadoClienteTexto));
        OnPropertyChanged(nameof(ExposicionCreditoTexto));
    }

    /// <summary>Rellena los cinco campos con la ficha del cliente (y normaliza su RIF a la vista).</summary>
    public void UsarCliente(Cliente cliente)
    {
        _cargando = true;
        try
        {
            _clienteCargado = cliente;
            _deudaCliente = _servicio.DeudaVigenteCliente(cliente.Id);
            ClienteRif = cliente.Rif;
            ClienteNombre = cliente.Nombre;
            ClienteDireccion = cliente.DireccionFiscal;
            ClienteTelefono = cliente.Telefono;
            ClienteCorreo = cliente.Correo;
        }
        finally
        {
            _cargando = false;
        }

        Sugerencias.Clear();
        MostrarSugerencias = false;
        AvisarEstadoCliente();
    }

    private void LimpiarCliente()
    {
        _cargando = true;
        try
        {
            _clienteCargado = null;
            ClienteRif = string.Empty;
            ClienteNombre = string.Empty;
            ClienteDireccion = string.Empty;
            ClienteTelefono = string.Empty;
            ClienteCorreo = string.Empty;
        }
        finally
        {
            _cargando = false;
        }

        Sugerencias.Clear();
        MostrarSugerencias = false;
        AvisarEstadoCliente();
    }

    private void ActualizarSugerencias()
    {
        Sugerencias.Clear();
        foreach (var c in _clientes.Sugerencias(ClienteRif))
            Sugerencias.Add(c);
        SugerenciaSeleccionada = Sugerencias.FirstOrDefault();
        MostrarSugerencias = Sugerencias.Count > 0;
    }

    /// <summary>Enter en el campo RIF/C.I.: elige la sugerencia resaltada, o normaliza lo escrito.</summary>
    public void ConfirmarCliente()
    {
        if (MostrarSugerencias && SugerenciaSeleccionada is { } elegido)
        {
            UsarCliente(elegido);
            return;
        }

        MostrarSugerencias = false;
        if (IdentificacionCliente.Normalizar(ClienteRif) is { } normal && normal != ClienteRif)
            ClienteRif = normal;
    }

    private void MoverSugerencia(int paso)
    {
        if (Sugerencias.Count == 0)
            return;
        if (!MostrarSugerencias)
        {
            MostrarSugerencias = true;
            return;
        }

        var i = SugerenciaSeleccionada is null ? -1 : Sugerencias.IndexOf(SugerenciaSeleccionada);
        SugerenciaSeleccionada = Sugerencias[Math.Clamp(i + paso, 0, Sugerencias.Count - 1)];
    }

    // ---------------------------------------------------------------- Renglones y pagos

    public ObservableCollection<LineaVentaEditorViewModel> Lineas { get; } = [];
    public ObservableCollection<PagoVentaEditorViewModel> Pagos { get; } = [];

    /// <summary>Barra de búsqueda de los renglones (código, descripción o categoría).</summary>
    public BuscadorArticulosViewModel Buscador { get; }

    public ICommand QuitarLineaCommand { get; }
    public ICommand AgregarPagoCommand { get; }
    public ICommand QuitarPagoCommand { get; }
    public ICommand CobrarRestoCommand { get; }

    /// <summary>
    /// Lo que hace el buscador al elegir.
    /// <list type="bullet">
    /// <item>Con cantidad (escrita como "1,25*código" o leída de la etiqueta de la balanza): se
    /// suma al renglón del artículo en su unidad base, o se abre uno con esa cantidad.</item>
    /// <item>Sin cantidad y a granel: siempre un renglón nuevo con la cantidad vacía, y el cursor
    /// salta a ella (<see cref="Controls.Enfoque"/>): lo que se pesa no viene de a 1.</item>
    /// <item>Sin cantidad y por unidad: suma 1 (cómodo con lector de código de barras).</item>
    /// </list>
    /// </summary>
    public void AgregarArticulo(Articulo articulo, decimal? cantidad = null)
    {
        if (articulo.EsServicioDeReceta)
            return;
        if (cantidad is null && articulo.EsGranel)
        {
            var pesar = NuevaLinea();
            pesar.ArticuloSeleccionado = articulo;
            pesar.Cantidad = string.Empty;
            pesar.PideCantidad = true;
            Lineas.Add(pesar);
            return;
        }

        var suma = cantidad ?? 1m;
        var existente = Lineas.FirstOrDefault(l => l.GrupoRecetaId is null && l.ArticuloSeleccionado?.Id == articulo.Id);
        if (existente is not null)
        {
            var actual = decimal.TryParse(existente.Cantidad, out var c) ? c : 0m;
            existente.Cantidad = (actual + suma).ToString("0.###");
            return;
        }

        var linea = NuevaLinea();
        linea.ArticuloSeleccionado = articulo;
        linea.Cantidad = suma.ToString("0.###");
        Lineas.Add(linea);
    }

    private void EditarReceta(Guid grupo)
    {
        var actuales = Lineas.Where(l => l.GrupoRecetaId == grupo).ToList();
        if (actuales.FirstOrDefault(l => l.EsManoDeObra) is not { } trabajo)
            return;

        AbrirReceta(new RecetaVenta
        {
            Nombre = trabajo.NombreReceta,
            ServicioId = trabajo.ArticuloSeleccionado!.Id,
            Materiales = [.. actuales.Where(l => !l.EsManoDeObra).Select(l => new MaterialRecetaVenta
                { ArticuloId = l.ArticuloSeleccionado!.Id, Cantidad = l.CantidadValor })]
        }, grupo);
    }

    private void AbrirReceta(RecetaVenta inicial, Guid? id = null)
    {
        if (!PuedeEditarVenta)
            return;

        try
        {
            var catalogo = _servicio.CatalogoParaRecetas();
            var editor = new RecetaEditorViewModel(catalogo, false, inicial: inicial,
                etiquetas: _etiquetas, editarGrupo: id.HasValue);
            if (_dialogos.MostrarEditor(editor) && editor.Resultado is { } receta)
            {
                PonerReceta(receta, id, catalogo);
                LineaSeleccionada = null;
            }
        }
        catch (InvalidOperationException ex)
        {
            _dialogos.Informar("No se pudo abrir la receta", ex.Message);
        }
    }

    internal void PonerReceta(RecetaVenta receta, Guid? grupoAnterior = null, IReadOnlyList<Articulo>? catalogo = null)
    {
        if (!PuedeEditarVenta)
            return;
        var articulos = (catalogo ?? Articulos).ToDictionary(a => a.Id);
        RecetasVentaService.ValidarComposicion(articulos.GetValueOrDefault(receta.ServicioId),
            [.. receta.Materiales.Select(m => (articulos.GetValueOrDefault(m.ArticuloId), m.Cantidad))]);
        var anteriores = grupoAnterior is { } anterior ? Lineas.Where(l => l.GrupoRecetaId == anterior).ToList() : [];
        var pos = anteriores.Count > 0 ? Lineas.IndexOf(anteriores[0]) : Lineas.Count;
        var grupo = grupoAnterior ?? Guid.NewGuid();
        var numero = anteriores.FirstOrDefault()?.NumeroReceta ?? _siguienteReceta++;
        foreach (var linea in anteriores)
            Lineas.Remove(linea);

        void Insertar(int id, decimal cantidad)
        {
            var previa = anteriores.FirstOrDefault(l => l.ArticuloSeleccionado?.Id == id);
            var nueva = NuevaLinea();
            nueva.GrupoRecetaId = grupo;
            nueva.NombreReceta = receta.Nombre;
            nueva.NumeroReceta = numero;
            nueva.ArticuloSeleccionado = articulos[id];
            nueva.Cantidad = cantidad.ToString("0.###");
            nueva.Descuento = previa?.Descuento ?? string.Empty;
            nueva.EsCortesia = previa?.EsCortesia ?? false;
            Lineas.Insert(pos++, nueva);
        }

        foreach (var material in receta.Materiales)
            Insertar(material.ArticuloId, material.Cantidad);
        Insertar(receta.ServicioId, 1m);
    }

    private void QuitarLinea(LineaVentaEditorViewModel linea)
    {
        if (linea.GrupoRecetaId is { } grupo &&
            (linea.EsManoDeObra || Lineas.Count(l => l.GrupoRecetaId == grupo && !l.EsManoDeObra) == 1))
        {
            if (_dialogos.Confirmar("Quitar receta", "Se retirarán la mano de obra y los materiales de esta receta."))
                foreach (var miembro in Lineas.Where(l => l.GrupoRecetaId == grupo).ToList())
                    Lineas.Remove(miembro);
            return;
        }
        Lineas.Remove(linea);
    }

    internal void RefrescarArticulosRecetas()
    {
        var catalogo = _servicio.CatalogoParaRecetas().ToDictionary(a => a.Id);
        foreach (var linea in Lineas)
            if (linea.ArticuloSeleccionado is { } articulo && catalogo.TryGetValue(articulo.Id, out var vigente))
                linea.ArticuloSeleccionado = vigente;
        Recalcular();
    }

    private bool ConfirmarPreciosRecetas(Venta factura, out string? error)
    {
        try
        {
            _servicio.VerificarPreciosRecetas(factura);
            error = null;
            return true;
        }
        catch (PrecioRecetaCambioException ex)
        {
            RefrescarArticulosRecetas();
            error = ex.Message;
            return false;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool SinLineas => Lineas.Count == 0;

    private LineaVentaEditorViewModel NuevaLinea()
    {
        var linea = new LineaVentaEditorViewModel(Articulos, _tasa);
        linea.Cambio += (_, _) => Recalcular();
        return linea;
    }

    private PagoVentaEditorViewModel NuevoPago()
    {
        var pago = new PagoVentaEditorViewModel(_tasa);
        pago.Cambio += (_, _) => Recalcular();
        return pago;
    }

    private void AlCambiarColeccion(object? remitente, NotifyCollectionChangedEventArgs e) => Recalcular();

    /// <summary>Pone en el último pago (o en uno nuevo) lo que falta por cobrar.</summary>
    private void CobrarResto()
    {
        var pago = Pagos.LastOrDefault(p => p.MontoValor == 0) ?? Pagos.LastOrDefault() ?? NuevoPago();
        var falta = CalculoFiscal.Pendiente(_calculado);
        if (pago.MetodoSeleccionado is { } medio && !_calculado.Pagos.Any(p => p.Metodo == medio.Valor && p.MontoBs > 0m))
        {
            var propuesta = Construir();
            _servicio.Preparar(propuesta, medio.Valor);
            falta = CalculoFiscal.Pendiente(propuesta);
        }
        if (falta <= 0.005m)
            return;

        if (!Pagos.Contains(pago))
            Pagos.Add(pago);

        if (pago.EsDivisa && _tasa > 0)
        {
            // En US$ y redondeando hacia arriba al centavo. Con IGTF el total crece al pagar en
            // divisa, así que se repite hasta cuadrar (converge en dos o tres vueltas). Cambiar
            // el monto recalcula solo, por el evento Cambio del pago.
            for (var vuelta = 0; vuelta < 5 && falta > 0.005m; vuelta++)
            {
                pago.Monto = (pago.MontoValor + Math.Ceiling(falta / _tasa * 100m) / 100m).ToString("0.##");
                falta = CalculoFiscal.Pendiente(_calculado);
            }
        }
        else
        {
            pago.Monto = (pago.MontoValor + falta).ToString("0.##");
        }
    }

    // ---------------------------------------------------------------- Desglose en vivo

    private Venta _calculado = new();
    public IReadOnlyList<RenglonDesglose> DesgloseTotal { get; private set; } = [];

    public sealed record RenglonDesglose(string Concepto, decimal Monto, string Detalle = "", bool EsAjuste = false)
    {
        public string MontoTexto => $"Bs. {Monto.ToString(EsAjuste ? "+#,##0.00;−#,##0.00;0.00" : "N2")}";
    }

    private void Recalcular()
    {
        _calculado = Construir();
        var origenDescuento = string.Empty;
        try
        {
            // Antes del primer pago, la selección permite mostrar el precio con el descuento previsto.
            MetodoPago[] previstos = _calculado.Pagos.Count == 0
                ? Pagos.Where(p => p.MetodoSeleccionado is not null)
                    .Select(p => p.MetodoSeleccionado!.Valor).Distinct().Take(2).ToArray()
                : [];
            MetodoPago? medioPrevisto = previstos is [var medio] ? medio : null;
            _servicio.Preparar(_calculado, medioPrevisto);
            origenDescuento = TextosDeVenta.OrigenDescuento(_calculado, medioPrevisto);
        }
        catch (InvalidOperationException)
        {
            // Sin organización activa (no debería pasar con sesión iniciada): no hay desglose.
        }

        DesgloseTotal = CrearDesgloseTotal(_calculado, origenDescuento);

        foreach (var (vm, linea) in Lineas.Where(l => l.ArticuloSeleccionado is not null)
                     .Zip(_calculado.Lineas))
            vm.MostrarCalculo(linea);

        foreach (var nombre in new[]
                 {
                     nameof(DesgloseTotal), nameof(TotalTexto), nameof(TotalUsdTexto), nameof(PagadoTexto), nameof(PendienteTexto),
                     nameof(PlanCuotasTexto), nameof(ExposicionCreditoTexto),
                     nameof(FaltaCobrar), nameof(HayVuelto), nameof(CobroCompleto), nameof(SinLineas),
                     nameof(EsCortesiaCompleta), nameof(CondicionTexto), nameof(MuestraPagos)
                 })
            OnPropertyChanged(nombre);
        CommandManager.InvalidateRequerySuggested();
    }

    private static IReadOnlyList<RenglonDesglose> CrearDesgloseTotal(Venta venta, string origenDescuento)
    {
        var descuento = venta.DescuentoTotalBs;
        var netoSinIva = venta.TotalConIva - venta.TotalIva;
        var exento = venta.MontoExento != 0m ? $"Incluye Bs. {venta.MontoExento:N2} exentos de IVA" : string.Empty;
        var filas = new List<RenglonDesglose>
        {
            new("Subtotal antes de descuentos e impuestos", netoSinIva + descuento, descuento == 0m ? exento : string.Empty)
        };

        if (descuento > 0m)
        {
            filas.Add(new(string.IsNullOrEmpty(origenDescuento) ? "Descuento" : origenDescuento, -descuento, EsAjuste: true));
            filas.Add(new("Subtotal después del descuento", netoSinIva, exento));
        }

        AgregarImpuesto("IVA", venta.PorcentajeGeneral, venta.BaseGeneral, venta.IvaGeneral);
        AgregarImpuesto("IVA", venta.PorcentajeReducida, venta.BaseReducida, venta.IvaReducida);
        AgregarImpuesto("IVA", venta.PorcentajeAdicional, venta.BaseAdicional, venta.IvaAdicional);
        if (venta.Igtf != 0m)
        {
            if (venta.TotalIva != 0m)
                filas.Add(new("Subtotal con IVA", venta.TotalConIva));
            AgregarImpuesto("IGTF", venta.PorcentajeIgtf, venta.BaseIgtf, venta.Igtf);
        }

        return filas;

        void AgregarImpuesto(string nombre, decimal porcentaje, decimal baseImponible, decimal monto)
        {
            if (baseImponible != 0m)
                filas.Add(new($"{nombre} {porcentaje:0.##} %", monto, $"Sobre Bs. {baseImponible:N2}", EsAjuste: true));
        }
    }

    public string TotalTexto => $"Bs. {_calculado.Total:N2}";
    public string TotalUsdTexto => _tasa > 0 ? $"≈ US$ {_calculado.Total / _tasa:N2}" : string.Empty;
    public string PagadoTexto => $"Bs. {_calculado.Pagos.Sum(p => p.MontoBs):N2}";
    private decimal _deudaCliente;
    public string ExposicionCreditoTexto => !EsCredito || _clienteCargado is not { } cliente ? string.Empty :
        $"Deuda vigente Bs {_deudaCliente:N2} · Crédito disponible " +
        (cliente.LimiteCreditoBs is { } limite ? $"Bs {Math.Max(0, limite - _deudaCliente):N2}" : "sin límite configurado") +
        $" · Saldo de esta venta Bs {Math.Max(0, CalculoFiscal.Pendiente(_calculado)):N2}";

    /// <summary>Para el color del chip de cobro: falta (ámbar), vuelto (azul) o completo (verde).</summary>
    public bool FaltaCobrar => CalculoFiscal.Pendiente(_calculado) > 0.005m;
    public bool HayVuelto => CalculoFiscal.Pendiente(_calculado) < -0.005m;
    public bool CobroCompleto => !FaltaCobrar && !HayVuelto && _calculado.Total > 0;

    public string PendienteTexto
    {
        get
        {
            var pendiente = CalculoFiscal.Pendiente(_calculado);
            if (EsCredito && pendiente > 0.005m)
                return $"Por cobrar: Bs. {pendiente:N2}";
            return pendiente switch
            {
                > 0.005m => $"Falta: Bs. {pendiente:N2}",
                < -0.005m => $"Vuelto: Bs. {-pendiente:N2}",
                _ => "Cobro completo"
            };
        }
    }

    // ---------------------------------------------------------------- Resultado

    private Venta Construir()
    {
        if (_borradorCashea is { } confirmada)
            return confirmada.Clonar();

        var venta = _original.Clonar();
        venta.CondicionPago = CondicionSeleccionada.Valor;
        venta.FechaVencimientoCredito = EsCredito ? FechaVencimiento.Date : null;
        venta.FechaPrimeraCuota = EsCredito ? FechaVencimiento.Date : null;
        venta.NumeroCuotas = EsCredito ? CantidadCuotas : 1;
        venta.FrecuenciaCuotas = EsCredito ? Frecuencia.Valor : FrecuenciaCuotas.Mensual;
        venta.TasaCambioUsada = _tasa;
        venta.DescuentoGeneralPorcentaje = LeerDescuento(DescuentoGeneral);
        venta.Fecha = DateTime.Now;
        // El servicio lo confirma (o lo da de alta) al emitir.
        venta.ClienteId = _clienteCargado?.Id;
        venta.ClienteRif = (IdentificacionCliente.Normalizar(ClienteRif) ?? ClienteRif).Trim();
        venta.ClienteNombre = ClienteNombre.Trim();
        venta.ClienteDireccion = ClienteDireccion.Trim();
        venta.ClienteTelefono = ClienteTelefono.Trim();
        venta.ClienteCorreo = ClienteCorreo.Trim();
        venta.Lineas = [.. Lineas.Where(l => l.ArticuloSeleccionado is not null).Select(l => l.Construir())];
        venta.Pagos = [.. Pagos.Where(p => p.MetodoSeleccionado is not null && p.MontoValor > 0).Select(p => p.Construir())];
        return venta;
    }

    protected override bool Validar(out string? error)
    {
        if (Lineas.Any(l => l.ArticuloSeleccionado is not null && !l.CantidadEsValida))
        {
            error = "Hay una cantidad que no es un número válido.";
            return false;
        }

        if (Pagos.Any(p => p.TieneMontoIngresado && (p.MetodoSeleccionado is null || p.MontoValor <= 0)))
        {
            error = "Cada pago necesita su método y un monto mayor que cero.";
            return false;
        }
        error = null;
        VentaConfirmada = null;
        CierreConfirmado = null;
        var cierre = new CierreVentaEditorViewModel(ObtenerResultado(), _servicio, _dialogos);
        if (!_dialogos.MostrarEditor(cierre))
            return false;
        if (_borradorCashea is not null)
        {
            if (!_servicio.Validar(_borradorCashea, out error))
                return false;
            VentaConfirmada = _borradorCashea;
            CierreConfirmado = cierre;
            return true;
        }

        var factura = ObtenerResultado();
        if (!ConfirmarPreciosRecetas(factura, out error))
            return false;
        if (factura.Total != cierre.Vista.Total)
        {
            error = "El total cambió. Revíselo y vuelva a confirmar el cierre.";
            return false;
        }
        if (!_servicio.Validar(factura, out error))
            return false;
        factura.ImportesConfirmados = (factura.Total, factura.TotalIva, factura.Igtf);
        VentaConfirmada = factura;
        CierreConfirmado = cierre;
        return true;
    }

    public override Venta ObtenerResultado()
    {
        if (_borradorCashea is not null)
            return _borradorCashea;

        var venta = Construir();
        _servicio.Preparar(venta);
        return venta;
    }
}

/// <summary>Un renglón del carrito mientras se escribe.</summary>
public sealed class LineaVentaEditorViewModel : ViewModelBase
{
    private readonly decimal _tasa;

    public event EventHandler? Cambio;

    public LineaVentaEditorViewModel(IReadOnlyList<Articulo> articulos, decimal tasa)
    {
        Articulos = articulos;
        _tasa = tasa;
    }

    public IReadOnlyList<Articulo> Articulos { get; }
    public Guid? GrupoRecetaId { get; set; }
    public string NombreReceta { get; set; } = string.Empty;
    public int NumeroReceta { get; set; }
    public bool EsDeReceta => GrupoRecetaId.HasValue;
    public bool EsManoDeObra => EsDeReceta && ArticuloSeleccionado?.EsServicio == true;
    public string DescripcionTexto => GrupoRecetaId is null ? ArticuloSeleccionado?.Descripcion ?? string.Empty
        : $"{ArticuloSeleccionado?.Descripcion} · {NombreReceta} ({NumeroReceta})";

    private Articulo? _articuloSeleccionado;
    public Articulo? ArticuloSeleccionado
    {
        get => _articuloSeleccionado;
        set
        {
            if (!SetProperty(ref _articuloSeleccionado, value))
                return;

            OnPropertyChanged(nameof(AlicuotaTexto));
            OnPropertyChanged(nameof(DescripcionTexto));
            OnPropertyChanged(nameof(EsManoDeObra));
            OnPropertyChanged(nameof(UnidadTexto));
            // El precio es el del catálogo y no se edita aquí: quien factura no lo cambia.
            OnPropertyChanged(nameof(PrecioUnitario));
            if (string.IsNullOrWhiteSpace(Cantidad) && value is not null)
                Cantidad = "1";
            Avisar();
        }
    }

    /// <summary>Unidad base del artículo ("pza", "kg", "serv"): se vende solo en ella.</summary>
    public string UnidadTexto => ArticuloSeleccionado?.UnidadCorta ?? string.Empty;

    private string _cantidad = string.Empty;
    private string _descuento = string.Empty;
    private bool _esCortesia;
    public bool EsCortesia
    {
        get => _esCortesia;
        set { if (SetProperty(ref _esCortesia, value)) Avisar(); }
    }

    private string _ajusteTexto = string.Empty;
    public string AjusteTexto
    {
        get => _ajusteTexto;
        private set => SetProperty(ref _ajusteTexto, value);
    }

    public string Descuento
    {
        get => _descuento;
        set { if (SetProperty(ref _descuento, value)) Avisar(); }
    }
    public string Cantidad
    {
        get => _cantidad;
        set { if (SetProperty(ref _cantidad, value)) Avisar(); }
    }

    private bool _pideCantidad;
    /// <summary>
    /// Renglón a granel recién agregado sin cantidad: el cursor salta a su celda de cantidad
    /// (Controls/Enfoque.AlCargar). Se apaga al escribirla.
    /// </summary>
    public bool PideCantidad
    {
        get => _pideCantidad;
        set => SetProperty(ref _pideCantidad, value);
    }

    /// <summary>Precio US$ sin IVA del catálogo, de solo lectura.</summary>
    public string PrecioUnitario => ArticuloSeleccionado is null
        ? string.Empty
        : EsManoDeObra ? $"{_precioCalculadoUsd:N2} · {ArticuloSeleccionado.PorcentajeManoObra:0.##} %"
        : PrecioValor > 0 ? PrecioValor.ToString("N2") : "Sin precio";

    private decimal _precioCalculadoUsd;
    public bool CantidadEsValida => decimal.TryParse(Cantidad, out var v) && v > 0;
    internal decimal CantidadValor => decimal.TryParse(Cantidad, out var v) ? v : 0m;
    private decimal PrecioValor => ArticuloSeleccionado?.PrecioVenta ?? 0m;

    public string AlicuotaTexto => ArticuloSeleccionado is { } a ? Alicuotas.Marca(a.Alicuota) : string.Empty;

    public string ExistenciaTexto => ArticuloSeleccionado?.DisponibleTexto ?? string.Empty;

    /// <summary>Se pinta en rojo si se pide más de lo disponible; el servicio lo vuelve a comprobar.</summary>
    public bool SePasa => ArticuloSeleccionado is { EsServicio: false } a && CantidadValor > a.Existencia;

    private string _montoTexto = string.Empty;
    public string MontoTexto
    {
        get => _montoTexto;
        private set => SetProperty(ref _montoTexto, value);
    }

    /// <summary>El editor le pasa el renglón ya calculado por el servicio.</summary>
    public void MostrarCalculo(VentaLinea calculada)
    {
        MontoTexto = calculada.Monto.ToString("N2");
        AjusteTexto = calculada.AjusteManualTexto;
        if (EsManoDeObra && _precioCalculadoUsd != calculada.PrecioUnitarioUsd)
        {
            _precioCalculadoUsd = calculada.PrecioUnitarioUsd;
            OnPropertyChanged(nameof(PrecioUnitario));
        }
    }

    public VentaLinea Construir() => new()
    {
        ArticuloId = ArticuloSeleccionado!.Id,
        EsServicio = ArticuloSeleccionado.EsServicio,
        Codigo = ArticuloSeleccionado.Codigo,
        Descripcion = ArticuloSeleccionado.Descripcion,
        GrupoRecetaId = GrupoRecetaId,
        NombreReceta = GrupoRecetaId is null ? string.Empty : NombreFacturable,
        PorcentajeManoObra = EsManoDeObra ? ArticuloSeleccionado.PorcentajeManoObra : null,
        PresentacionNombre = ArticuloSeleccionado.UnidadCorta,
        Factor = 1m,
        Cantidad = CantidadValor,
        DescuentoPorcentaje = VentaEditorViewModel.LeerDescuento(Descuento),
        EsCortesia = EsCortesia,
        PrecioUnitarioUsd = PrecioValor,
        Alicuota = ArticuloSeleccionado.Alicuota
    };

    private string NombreFacturable
    {
        get
        {
            var sufijo = $" ({NumeroReceta})";
            return NombreReceta[..Math.Min(NombreReceta.Length, 100 - sufijo.Length)] + sufijo;
        }
    }

    private void Avisar()
    {
        OnPropertyChanged(nameof(ExistenciaTexto));
        OnPropertyChanged(nameof(SePasa));
        if (ArticuloSeleccionado is null)
        {
            MontoTexto = string.Empty;
            AjusteTexto = string.Empty;
        }
        Cambio?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Un pago mientras se escribe. En divisa, el monto va en US$.</summary>
public sealed class PagoVentaEditorViewModel : ViewModelBase
{
    private readonly decimal _tasa;

    public event EventHandler? Cambio;

    public PagoVentaEditorViewModel(decimal tasa)
    {
        _tasa = tasa;
    }

    public sealed record OpcionMetodoPago(MetodoPago Valor, string Texto);

    public static IReadOnlyList<OpcionMetodoPago> Metodos { get; } =
        [.. Enum.GetValues<MetodoPago>().Select(m => new OpcionMetodoPago(m, Venta.TextoDe(m)))];

    private static readonly IReadOnlyList<OpcionMetodoPago> MetodosOrdinarios =
        [.. Metodos.Where(m => m.Valor != MetodoPago.Cashea)];
    private static readonly IReadOnlyList<OpcionMetodoPago> SoloCashea =
        [Metodos.Single(m => m.Valor == MetodoPago.Cashea)];
    public IReadOnlyList<OpcionMetodoPago> MetodosPago => EsPagoCashea ? SoloCashea : MetodosOrdinarios;

    // Sin preselección a propósito: un método por defecto se quedaría puesto sin que nadie lo
    // mirara, y el cuadre de caja por método saldría mal.
    private OpcionMetodoPago? _metodoSeleccionado;
    public OpcionMetodoPago? MetodoSeleccionado
    {
        get => _metodoSeleccionado;
        set
        {
            var anterior = _metodoSeleccionado?.Valor;
            var eraCashea = EsPagoCashea;
            if (!SetProperty(ref _metodoSeleccionado, value))
                return;
            if (anterior.HasValue && anterior != value?.Valor && !string.IsNullOrWhiteSpace(_monto))
                SetProperty(ref _monto, "0", nameof(Monto));
            OnPropertyChanged(nameof(EsDivisa));
            OnPropertyChanged(nameof(MonedaTexto));
            SetProperty(ref _referencia, string.Empty, nameof(Referencia));
            OnPropertyChanged(nameof(RequiereReferencia));
            if (eraCashea != EsPagoCashea)
            {
                OnPropertyChanged(nameof(EsPagoCashea));
                OnPropertyChanged(nameof(MetodosPago));
            }
            Avisar();
        }
    }

    public bool EsDivisa => MetodoSeleccionado is { } m && Venta.EsDivisa(m.Valor);
    public bool EsPagoCashea => MetodoSeleccionado?.Valor == MetodoPago.Cashea;
    public bool RequiereReferencia => MetodoSeleccionado is { } m && VentasService.RequiereReferenciaPago(m.Valor);
    public string MonedaTexto => EsDivisa ? "US$" : "Bs";

    private string _monto = string.Empty;
    public string Monto
    {
        get => _monto;
        set { if (SetProperty(ref _monto, value)) Avisar(); }
    }

    private string _referencia = string.Empty;
    public string Referencia
    {
        get => _referencia;
        set { if (SetProperty(ref _referencia, value)) Avisar(); }
    }

    public decimal MontoValor => decimal.TryParse(Monto, out var v) ? v : 0m;

    internal bool TieneMontoIngresado => !string.IsNullOrWhiteSpace(Monto) &&
        (!decimal.TryParse(Monto, out var monto) || monto != 0m);

    /// <summary>"US$ 40,93 = Bs. 1.637,20" en divisa; "Bs." en bolívares, para que se sepa en qué se escribe.</summary>
    public string EquivalenteTexto => MetodoSeleccionado is null
        ? string.Empty
        : EsDivisa
            ? (_tasa > 0 && MontoValor > 0 ? $"US$ → Bs. {MontoValor * _tasa:N2}" : "en US$")
            : "en Bs.";

    public VentaPago Construir() => new()
    {
        Metodo = MetodoSeleccionado!.Valor,
        MontoDivisa = EsDivisa ? MontoValor : 0m,
        MontoBs = EsDivisa ? CalculoFiscal.Redondear(MontoValor * _tasa) : MontoValor,
        Referencia = RequiereReferencia ? Referencia.Trim() : string.Empty
    };

    private void Avisar()
    {
        OnPropertyChanged(nameof(EquivalenteTexto));
        Cambio?.Invoke(this, EventArgs.Empty);
    }
}
