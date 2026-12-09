using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>
/// Reglas del documento fiscal de venta: factura, nota de crédito y nota de débito.
///
/// <b>Orden de cada emisión:</b> validar → emitir en el <see cref="IEmisorFiscal"/> → guardar →
/// mover el almacén y ajustar CxC cuando corresponda. El emisor va antes de guardar porque es la operación que puede rechazar
/// (sin conexión, sin papel): si falla, no se guarda nada. Si lo que falla es el guardado
/// DESPUÉS de emitir, el documento ya existe para el fisco: se anota en un diario local
/// (%AppData%\ASO Adminis\diario-fiscal.jsonl) para conciliarlo a mano, y se avisa.
///
/// <b>Nada se anula.</b> Un documento emitido se corrige con una nota de crédito (devuelve
/// mercancía al almacén) o de débito (cargo adicional). La base lo hace cumplir además en
/// <c>AsoAdminisDbContext.SaveChanges</c>.
///
/// El almacén se mueve escribiendo directo contra las fuentes de Salidas/Entradas, no por sus
/// servicios: las reglas de un boleto (quién retira, a qué área) o de una compra (proveedor,
/// cuenta por pagar) no aplican a una venta.
/// </summary>
public sealed partial class VentasService
{
    private const string Prefijo = "VTA-";
    private const string PrefijoOrden = "ODE-";
    private const string PrefijoSalida = "SAL-";
    private const string PrefijoEntrada = "ENT-";

    private readonly IVentaDataSource _ventas;
    private readonly IArticuloDataSource _articulos;
    private readonly ISalidaInventarioDataSource _salidas;
    private readonly IEntradaInventarioDataSource _entradas;
    private readonly InventarioService _inventario;
    private readonly ISesionActual _sesion;
    private readonly IEmisorFiscal _emisor;
    private readonly Func<Organizacion?> _organizacion;
    private readonly Func<Caja?> _caja;
    private readonly Func<Turno?> _turno;
    private readonly ClientesService? _clientes;
    private readonly IRangoContingenciaDataSource? _rangos;
    private readonly CuentasPorCobrarService? _cuentasPorCobrar;
    private readonly Func<int, Organizacion?> _leerOrganizacion;
    private readonly ICrudDataSource<ReglaDescuentoPago, int>? _reglas;
    private readonly JornadasCaja? _jornadas;

    public VentasService(IVentaDataSource ventas,
                         IArticuloDataSource articulos,
                         ISalidaInventarioDataSource salidas,
                         IEntradaInventarioDataSource entradas,
                         InventarioService inventario,
                         ISesionActual sesion,
                         IEmisorFiscal emisor,
                         Func<Organizacion?>? organizacion = null,
                         Func<Caja?>? caja = null,
                         Func<Turno?>? turno = null,
                         ClientesService? clientes = null,
                         IRangoContingenciaDataSource? rangos = null,
                         CuentasPorCobrarService? cuentasPorCobrar = null,
                         ICrudDataSource<ReglaDescuentoPago, int>? reglas = null,
                         Func<int, Organizacion?>? leerOrganizacion = null,
                         ICrudDataSource<OrdenCashea, int>? ordenesCashea = null,
                         JornadasCaja? jornadas = null)
    {
        _ventas = ventas;
        _articulos = articulos;
        _salidas = salidas;
        _entradas = entradas;
        _inventario = inventario;
        _sesion = sesion;
        _emisor = emisor;
        _organizacion = organizacion ?? (() => Ambito.Actual);
        _caja = caja ?? (() => sesion.CajaActual);
        // Sin proveedor de turno no hay turno: fail-closed, no se factura. Quien construye el
        // servicio de verdad le pasa TurnosService.TurnoParaFacturar.
        _turno = turno ?? (() => null);
        _clientes = clientes;
        _rangos = rangos;
        _cuentasPorCobrar = cuentasPorCobrar;
        _reglas = reglas;
        _leerOrganizacion = leerOrganizacion ?? (_ => _organizacion());
        _ordenesCashea = ordenesCashea;
        _jornadas = jornadas;
    }

    public decimal DeudaVigenteCliente(int clienteId) => _cuentasPorCobrar?.DeudaVigente(clienteId) ?? 0m;

    internal static bool RequiereReferenciaPago(MetodoPago metodo) =>
        TesoreriaService.EsPagoDirecto(metodo) || metodo == MetodoPago.Cashea;

    internal AprobacionVenta AutorizarAccion(Venta borrador, AccionProtegidaVenta accion, string clave)
    {
        if (!_sesion.Puede(Permisos.Ventas.Crear) || _sesion.UsuarioActual is not { } operador)
            throw new InvalidOperationException("Se requiere una sesión con permiso para registrar ventas.");
        var configuracion = _leerOrganizacion(Emisora.Id);
        if (configuracion is null || string.IsNullOrEmpty(configuracion.ClaveVentasHash))
            throw new InvalidOperationException("Configura la clave maestra de ventas en Administración · Organización.");
        if (PoliticaSeguridad.ErrorClaveVentas(clave) is { } error)
            throw new InvalidOperationException($"{error} Si tu clave anterior tiene otro formato, cámbiala en Administración · Organización.");
        if (!Passwords.Verificar(clave, configuracion.ClaveVentasHash, configuracion.ClaveVentasSalt))
            throw new InvalidOperationException("La clave maestra de ventas es incorrecta.");

        var propuesta = borrador.Clonar();
        propuesta.Fecha = DateTime.Now;
        FijarDesdeCatalogo(propuesta);
        Preparar(propuesta);
        return new AprobacionVenta(propuesta, accion, operador, configuracion.Id, configuracion.ClaveVentasSalt);
    }

    public IEmisorFiscal Emisor => _emisor;

    private Organizacion Emisora =>
        _organizacion() ?? throw new InvalidOperationException("No hay organización activa.");

    public bool PercibeIgtf => _organizacion()?.ContribuyenteEspecial == true;
    // ---------------------------------------------------------------- Cálculo

    /// <summary>
    /// Completa renglones y totales de una factura en borrador con la tasa del documento. Lo
    /// usa el editor en vivo y lo repite <see cref="EmitirFactura"/> antes de emitir.
    /// </summary>
    public void Preparar(Venta factura, MetodoPago? medioPrevisto = null, bool aplicarDescuentoAutomatico = true)
    {
        var org = Emisora;
        foreach (var linea in factura.Lineas)
            CalculoFiscal.CalcularLinea(linea, org, factura.TasaCambioUsada, aplicaIva: !factura.EsOrdenEntrega);

        CalcularManoDeObra(factura, org);
        foreach (var linea in factura.Lineas.Where(l => l.EsCortesia))
        {
            linea.Monto = 0m;
            linea.Iva = 0m;
        }

        foreach (var pago in factura.Pagos.Where(p => p.EsDivisa))
            pago.MontoBs = CalculoFiscal.Redondear(pago.MontoDivisa * factura.TasaCambioUsada);

        factura.DescuentoAutomaticoPorcentaje = 0m;
        var manual = TieneDescuentoManual(factura);
        if (aplicarDescuentoAutomatico && _reglas is not null && !manual && !factura.EsCortesiaCompleta &&
            factura.CondicionPago == CondicionVenta.Contado)
        {
            var medios = factura.Pagos.Where(p => p.MontoBs > 0).Select(p => p.Metodo);
            if (medioPrevisto is { } previsto)
                medios = medios.Append(previsto);
            if (medios.Distinct().Take(2).ToArray() is [var metodo] && metodo != MetodoPago.Cashea)
                factura.DescuentoAutomaticoPorcentaje = _reglas.GetAll().FirstOrDefault(r => r.Metodo == metodo)?.Porcentaje ?? 0m;
        }

        if ((manual || factura.DescuentoAutomaticoPorcentaje > 0m) && PorcentajesValidos(factura) &&
            factura.Lineas.All(l => l.Monto >= 0))
        {
            var descuentos = CalculoFiscal.DescuentosPorLinea(factura.Lineas.Select(l => l.Monto).ToArray(),
                factura.Lineas.Select(l => l.EsCortesia ? 0m : l.DescuentoPorcentaje).ToArray(),
                factura.DescuentoGeneralPorcentaje + factura.DescuentoAutomaticoPorcentaje);
            for (var i = 0; i < factura.Lineas.Count; i++)
            {
                var linea = factura.Lineas[i];
                linea.DescuentoBs = descuentos[i];
                linea.RenglonFactura = i + 1;
                linea.Monto -= linea.DescuentoBs;
                linea.Iva = CalculoFiscal.Redondear(linea.Monto * linea.PorcentajeIva / 100m);
            }
        }
        else
        {
            var llevaRecetas = factura.Lineas.Any(l => l.GrupoRecetaId.HasValue);
            for (var i = 0; i < factura.Lineas.Count; i++)
            {
                var linea = factura.Lineas[i];
                linea.DescuentoBs = 0m;
                linea.RenglonFactura = llevaRecetas ? i + 1 : null;
            }
        }

        CalculoFiscal.Totalizar(factura, org, PercibeIgtf);
        if (factura.CondicionPago == CondicionVenta.Credito &&
            (factura.FechaPrimeraCuota ?? factura.FechaVencimientoCredito) is { } primera &&
            PlanCuotasCredito.Validar(factura.NumeroCuotas, CalculoFiscal.Pendiente(factura),
                factura.FrecuenciaCuotas, primera, factura.Fecha, out var ultima, out _))
        {
            factura.FechaPrimeraCuota = primera.Date;
            factura.FechaVencimientoCredito = ultima;
        }
    }

    private static bool TieneDescuentoManual(Venta v) =>
        v.DescuentoGeneralPorcentaje != 0m || v.Lineas.Any(l => l.DescuentoPorcentaje != 0m);

    private static bool PorcentajesValidos(Venta v)
    {
        static bool Valido(decimal p) => p is >= 0m and <= 100m && decimal.Round(p, 2) == p;
        return Valido(v.DescuentoGeneralPorcentaje) && v.Lineas.All(l => Valido(l.DescuentoPorcentaje));
    }

    private static IEnumerable<AccionProtegidaVenta> AccionesProtegidas(Venta venta)
    {
        if (venta.CondicionPago == CondicionVenta.Credito)
            yield return AccionProtegidaVenta.Credito;
        if (venta.Lineas.Any(l => l.EsCortesia))
            yield return AccionProtegidaVenta.Cortesia;
        if (TieneDescuentoManual(venta))
            yield return AccionProtegidaVenta.Descuento;
    }

    private bool ValidarAprobaciones(Venta venta, out string? error)
    {
        var acciones = AccionesProtegidas(venta).ToArray();
        if (acciones.Length > 0)
        {
            var org = _leerOrganizacion(Emisora.Id);
            var operador = _sesion.UsuarioActual?.Id;
            foreach (var accion in acciones)
            {
                if (org is not null && operador is { } id && (venta.CreadoPorId == 0 || venta.CreadoPorId == id)
                    && venta.Aprobaciones.TryGetValue(accion, out var aprobacion)
                    && aprobacion.Corresponde(venta, org.Id, id, org.ClaveVentasSalt))
                    continue;

                error = accion switch
                {
                    AccionProtegidaVenta.Credito => "Autorice el crédito con la clave maestra de ventas.",
                    AccionProtegidaVenta.Cortesia => "Autorice la cortesía con la clave maestra de ventas.",
                    _ => "Autorice los descuentos manuales con la clave maestra de ventas."
                };
                return false;
            }
        }
        error = null;
        return true;
    }

    private static void FijarAprobaciones(Venta venta)
    {
        var acciones = AccionesProtegidas(venta).ToHashSet();
        AprobacionVenta? De(AccionProtegidaVenta accion) => acciones.Contains(accion)
            ? venta.Aprobaciones[accion] : null;
        var descuento = De(AccionProtegidaVenta.Descuento);
        venta.DescuentoAprobadoPorId = descuento?.UsuarioId;
        venta.DescuentoAprobadoPor = descuento?.Operador ?? string.Empty;
        venta.DescuentoAprobadoFecha = descuento?.Fecha;
        venta.CreditoAutorizadoFecha = De(AccionProtegidaVenta.Credito)?.Fecha;
        venta.CortesiaAutorizadaFecha = De(AccionProtegidaVenta.Cortesia)?.Fecha;
        venta.Aprobaciones.Clear();
    }

    // ---------------------------------------------------------------- Validación

    /// <summary>Lo que debe cumplir el sistema antes de emitir cualquier documento.</summary>
    public bool PuedeEmitir(out string? error)
    {
        var org = _organizacion();
        if (org is null || !org.DatosFiscalesCompletos)
        {
            error = "Faltan los datos fiscales de la organización (razón social, RIF válido y dirección fiscal). " +
                    "Complételos en Administración · Organización.";
            return false;
        }

        if (_caja() is not { } caja)
        {
            error = "Tu usuario no tiene una caja activa asignada. Pídela al administrador en Administración · Usuarios.";
            return false;
        }

        error = _jornadas?.Impedimento(caja);
        return error is null;
    }

    /// <summary>
    /// Lo de <see cref="PuedeEmitir"/> más un turno abierto propio en la caja. Solo lo exige la
    /// factura: las notas y la contingencia las hace un supervisor, que no tiene por qué tener
    /// turno.
    /// </summary>
    public bool PuedeFacturar(out string? error)
    {
        if (!PuedeEmitir(out error))
            return false;

        if (_turno() is null)
        {
            error = $"No tienes un turno abierto en {_caja()!.Codigo}. Ábrelo en Ventas · Cierre del día " +
                    "(si la caja la tiene otro cajero, tiene que cerrar su turno primero).";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Valida una factura ya preparada contra la existencia REAL del momento, no la que tenía el
    /// formulario al abrirse — mismo criterio que <c>SalidasInventarioService.Validar</c>.
    /// </summary>
    public bool Validar(Venta factura, out string? error)
    {
        if (factura.EsOrdenEntrega && factura.Pagos.Any(p => p.Metodo == MetodoPago.Cashea))
        {
            error = "Cashea solo se admite al emitir una factura.";
            return false;
        }

        if (!PuedeEmitir(out error))
            return false;

        if (factura.TasaCambioUsada <= 0)
        {
            error = "No hay tasa de cambio BCV registrada: actualícela en Administración · Organización.";
            return false;
        }

        if (!ValidarCliente(factura, out error))
            return false;

        if (!PorcentajesValidos(factura))
        {
            error = "Revise los porcentajes de descuento.";
            return false;
        }
        if (factura.Lineas.Any(l => l.EsCortesia) &&
            (!factura.EsOrdenEntrega || factura.MotivoCortesia.Trim().Length is 0 or > 300))
        {
            error = "Registre la cortesía en una orden de entrega e indique el motivo (hasta 300 caracteres).";
            return false;
        }
        if (factura.EsCortesiaCompleta &&
            (factura.Pagos.Count > 0 || factura.CondicionPago != CondicionVenta.Contado || TieneDescuentoManual(factura)))
        {
            error = "Una cortesía completa se registra sin pagos, crédito ni descuentos.";
            return false;
        }
        if (!ValidarAprobaciones(factura, out error))
            return false;

        if (!factura.EsCortesiaCompleta &&
            (TieneDescuentoManual(factura) || factura.DescuentoAutomaticoPorcentaje > 0m) && factura.TotalConIva <= 0m)
        {
            error = "El total después del descuento debe ser mayor que cero.";
            return false;
        }

        if (factura.Lineas.Count == 0)
        {
            error = "Agregue al menos un artículo o servicio.";
            return false;
        }

        if (ErrorRecetas(factura) is { } errorReceta)
        {
            error = errorReceta;
            return false;
        }

        foreach (var linea in factura.Lineas)
        {
            // Un renglón suelto (sin artículo) traería su propio precio. En la factura todo sale
            // del catálogo; los conceptos libres son solo de la nota de débito.
            if (linea.ArticuloId is null)
            {
                error = $"\"{linea.Descripcion}\" no está en el catálogo: dé de alta el artículo o el servicio antes de facturarlo.";
                return false;
            }

            if (linea.Cantidad <= 0)
            {
                error = $"La cantidad de {linea.Descripcion} debe ser mayor que cero.";
                return false;
            }

            // El precio no lo decide quien factura: sale del catálogo (FijarDesdeCatalogo). Un
            // artículo sin precio no se vende hasta que se le asigne en su catálogo.
            if (linea.PorcentajeManoObra.HasValue ? linea.PrecioUnitario <= 0 : linea.PrecioUnitarioUsd <= 0)
            {
                error = $"{linea.Descripcion} no tiene precio de venta; asígnelo en " +
                        (linea.EsServicio ? "Ventas · Servicios." : "Inventario · Almacén.");
                return false;
            }

            // La columna guarda 3 decimales: con más, la factura guardada no cuadraría con su monto.
            if (decimal.Round(linea.Cantidad, 3) != linea.Cantidad)
            {
                error = $"La cantidad de {linea.Descripcion} admite hasta 3 decimales (p. ej. 1,250 kg).";
                return false;
            }

            // Solo lo que se vende a granel (kg, L, m) lleva decimales; lo demás va por unidad entera.
            if (decimal.Truncate(linea.Cantidad) != linea.Cantidad
                && _articulos.GetById(linea.ArticuloId.Value) is { EsGranel: false } entero)
            {
                error = $"{entero.Codigo} · {entero.Descripcion} se vende por unidad entera: no se puede facturar {linea.Cantidad:0.###} {linea.PresentacionNombre}.";
                return false;
            }

            if (InventarioService.DescripcionGenerica(linea.Descripcion))
            {
                error = $"\"{linea.Descripcion}\" es una descripción genérica; corrija el nombre del artículo en el almacén.";
                return false;
            }
        }

        // Existencia: se suma por artículo, porque el mismo artículo puede ir en dos renglones y
        // lo que sale del almacén es la suma. Un servicio no tiene existencia.
        foreach (var grupo in factura.Lineas.Where(l => l.ArticuloId is not null && !l.EsServicio).GroupBy(l => l.ArticuloId!.Value))
        {
            var articulo = _articulos.GetById(grupo.Key);
            if (articulo is null)
            {
                error = $"El artículo {grupo.First().Descripcion} ya no existe en el almacén.";
                return false;
            }

            var pedido = grupo.Sum(l => l.CantidadBase);
            var disponible = _inventario.Existencia(articulo.Id);
            if (pedido > disponible)
            {
                error = $"No hay existencia suficiente de {articulo.Codigo} · {articulo.Descripcion}: hay {disponible:N2} {articulo.UnidadCorta} " +
                        $"y se piden {pedido:N2} {articulo.UnidadCorta}.";
                return false;
            }
        }

        if (factura.CondicionPago == CondicionVenta.Contado && factura.Pagos.Count == 0 && !factura.EsCortesiaCompleta)
        {
            error = "Indique cómo se pagó.";
            return false;
        }

        if (factura.Pagos.Any(p => p.MontoBs <= 0))
        {
            error = "Cada pago debe tener un monto mayor que cero.";
            return false;
        }

        foreach (var pago in factura.Pagos)
        {
            if (TesoreriaService.EsPagoBancario(pago.Metodo) &&
                (!TesoreriaService.EsMonto(pago.EsDivisa ? pago.MontoDivisa : pago.MontoBs) ||
                 (pago.EsDivisa && pago.MontoDivisa <= 0)))
            {
                error = "Use un monto bancario positivo con hasta dos decimales en la moneda del pago.";
                return false;
            }
            if (RequiereReferenciaPago(pago.Metodo) && (pago.Referencia ?? string.Empty).Trim().Length is 0 or > 60)
            {
                error = $"Indique la referencia del pago por {pago.MetodoTexto} (hasta 60 caracteres).";
                return false;
            }
        }

        var pendiente = CalculoFiscal.Pendiente(factura);
        var pagosCashea = factura.Pagos.Count(p => p.Metodo == MetodoPago.Cashea);
        if (pagosCashea != 0 && (factura.CondicionPago != CondicionVenta.Contado ||
            pagosCashea != 1 || factura.Pagos.Count < 2 || pendiente > 0m))
        {
            error = "Cashea requiere una venta de contado con un anticipo, un solo pago Cashea y el total exacto del cobro.";
            return false;
        }
        if (factura.CondicionPago == CondicionVenta.Credito)
        {
            if (_cuentasPorCobrar is null)
            {
                error = "El módulo de cuentas por cobrar no está disponible.";
                return false;
            }
            if ((factura.FechaPrimeraCuota ?? factura.FechaVencimientoCredito) is not { } primera)
            {
                error = "Indique el vencimiento de la primera cuota.";
                return false;
            }
            if (!PlanCuotasCredito.Validar(factura.NumeroCuotas, pendiente, factura.FrecuenciaCuotas,
                    primera, factura.Fecha, out _, out error))
                return false;
            if (pendiente < -0.005m)
            {
                error = "Una venta a crédito no admite sobrepagos.";
                return false;
            }
        }
        else if (pendiente > 0.005m)
        {
            error = $"Faltan Bs. {pendiente:N2} por cobrar.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Toda factura lleva cliente (2026-11-13): RIF o cédula, nombre y dirección son
    /// obligatorios; teléfono y correo, opcionales. Ya no se emite a consumidor final sin datos.
    /// Las notas no pasan por aquí: copian el cliente de su factura, que puede ser anterior.
    /// </summary>
    private static bool ValidarCliente(Venta documento, out string? error)
    {
        if (string.IsNullOrWhiteSpace(documento.ClienteRif))
        {
            error = "Indique el RIF, la cédula o el pasaporte del cliente.";
            return false;
        }

        if (IdentificacionCliente.Error(documento.ClienteRif) is { } errorRif)
        {
            error = errorRif;
            return false;
        }

        if (string.IsNullOrWhiteSpace(documento.ClienteNombre))
        {
            error = "Indique el nombre o razón social del cliente.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(documento.ClienteDireccion))
        {
            error = "Indique la dirección del cliente.";
            return false;
        }

        if (!ClientesService.CorreoValido(documento.ClienteCorreo))
        {
            error = $"El correo \"{documento.ClienteCorreo.Trim()}\" no tiene la forma nombre@dominio.com.";
            return false;
        }

        error = null;
        return true;
    }

    // ---------------------------------------------------------------- Factura

    /// <summary>Emite la factura en el emisor fiscal, la guarda y descuenta el almacén.</summary>
    public Venta EmitirFactura(Venta borrador, int usuarioId)
    {
        if (borrador.EsOrdenEntrega)
            throw new InvalidOperationException("Use el registro de órdenes de entrega para este documento.");

        var referencia = borrador.Pagos.FirstOrDefault(p => p.Metodo == MetodoPago.Cashea)?.Referencia;
        if (_ordenesCashea is not null && referencia is not null)
            return EmitirOrdenCashea(referencia, usuarioId, borrador);
        return RegistrarVenta(borrador, TipoDocumentoVenta.Factura, usuarioId);
    }

    public Venta RegistrarOrdenEntrega(Venta borrador, int usuarioId) =>
        RegistrarVenta(borrador, TipoDocumentoVenta.OrdenEntrega, usuarioId);

    private Venta RegistrarVenta(Venta borrador, TipoDocumentoVenta tipo, int usuarioId,
        OrdenCashea? ordenCashea = null, Action? alIntentarEmitir = null)
    {
        if (tipo == TipoDocumentoVenta.Factura && _ordenesCashea is not null && ordenCashea is null &&
            borrador.Pagos.Any(p => p.Metodo == MetodoPago.Cashea))
            throw new InvalidOperationException("Confirme la orden en la ventana de Cashea para emitir su factura.");
        if (!_sesion.Puede(Permisos.Ventas.Crear))
            throw new InvalidOperationException("No tienes permiso para registrar ventas.");

        if (!PuedeFacturar(out var sinTurno))
            throw new InvalidOperationException(sinTurno);

        // Todo bajo el candado de documentos: la existencia se valida y se descuenta sin que otra
        // caja pueda vender lo mismo entre medio.
        return EmisionAtomica(() =>
        {
            if (!PuedeFacturar(out var turnoCerrado))
                throw new InvalidOperationException(turnoCerrado);
            RegistrarActividadJornada();
            var venta = PrepararNueva(borrador, tipo, usuarioId);
            FijarDesdeCatalogo(venta);
            Preparar(venta);
            ExigirImportesRecetasConfirmados(borrador, venta);
            if (ordenCashea is not null)
            {
                var actual = _ordenesCashea!.GetById(ordenCashea.Id);
                if (actual?.Estado != EstadoOrdenCashea.EmisionPorRevisar || actual.IntentoEmision != ordenCashea.IntentoEmision)
                    throw new InvalidOperationException("El intento de emisión cambió. Consulte el estado en Órdenes Cashea.");
                VerificarImportesCashea(venta, ordenCashea.InicialBs, ordenCashea.FinanciadoBs);
                venta.CajaId = ordenCashea.CajaId;
                venta.CajaCodigo = ordenCashea.Caja;
                venta.TurnoId = ordenCashea.TurnoId;
            }
            if (!Validar(venta, out var error))
                throw new InvalidOperationException(error);
            FijarAprobaciones(venta);

            RegistrarCliente(venta);
            ExigirClientePersistidoParaCredito(venta);
            ExigirLimiteCredito(venta);

            void RegistrarEfectos(Venta guardada)
            {
                RegistrarSalida(guardada, usuarioId);
                _cuentasPorCobrar?.CrearDesdeFactura(guardada, usuarioId);
                if (ordenCashea is not null)
                {
                    ordenCashea.FacturaId = guardada.Id;
                    ordenCashea.NumeroFiscal = guardada.NumeroFiscal;
                    ordenCashea.Estado = EstadoOrdenCashea.FacturaPorVincular;
                    ordenCashea.IntentoEmision = null;
                    _ordenesCashea!.Update(ordenCashea);
                }
            }

            Venta guardada;
            if (venta.EsOrdenEntrega)
            {
                venta.Numero = SiguienteNumeroVenta(PrefijoOrden);
                guardada = _ventas.Add(venta);
                RegistrarEfectos(guardada);
            }
            else
            {
                alIntentarEmitir?.Invoke();
                guardada = EmitirYGuardar(venta, RegistrarEfectos);
            }
            foreach (var aprobacion in borrador.Aprobaciones.Values)
                aprobacion.Consumir();
            return guardada;
        });
    }

    /// <summary>
    /// Registra una factura hecha en papel de contingencia porque el emisor no respondía. Lleva
    /// el número y el control impresos en el formato de imprenta, y queda pendiente de
    /// transmitir (<see cref="TransmitirPendientes"/>).
    /// </summary>
    public Venta RegistrarEnContingencia(Venta borrador, string numeroDocumento, string numeroControl, int usuarioId)
    {
        if (_ordenesCashea is not null && borrador.Pagos.Any(p => p.Metodo == MetodoPago.Cashea))
            throw new InvalidOperationException("Retome la factura desde Órdenes Cashea cuando el emisor esté disponible.");
        if (borrador.EsOrdenEntrega)
            throw new InvalidOperationException("Las órdenes de entrega se registran directamente.");

        if (!_sesion.Puede(Permisos.Ventas.Contingencia))
            throw new InvalidOperationException("No tienes permiso para registrar documentos de contingencia.");

        if (string.IsNullOrWhiteSpace(numeroDocumento) || string.IsNullOrWhiteSpace(numeroControl))
            throw new InvalidOperationException("Indique el número de documento y el número de control del formato de contingencia.");

        var control = numeroControl.Trim();

        // Sin emisor de por medio, pero igual bajo el candado: el control repetido, la existencia
        // y el correlativo se comprueban y se escriben sin que otra caja se cuele.
        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
        RegistrarActividadJornada();
        // El número tiene que ser de un talonario autorizado y activo, y no estar usado. Sin
        // talonarios cargados no se registra nada: un número de control inventado no vale.
        control = RangosContingencia.Resolver(control, _rangos?.GetAll() ?? [], NumerosDeControlUsados()).NumeroControl;

        var factura = PrepararNueva(borrador, TipoDocumentoVenta.Factura, usuarioId);
        if (factura.TurnoId is null && factura.Pagos.Any(p => TesoreriaService.EsPagoPunto(p.Metodo)))
            throw new InvalidOperationException("Para registrar pagos por punto de venta en contingencia necesitas un turno abierto.");
        FijarDesdeCatalogo(factura);
        Preparar(factura);
        ExigirImportesRecetasConfirmados(borrador, factura);
        if (!Validar(factura, out var error))
            throw new InvalidOperationException(error);
        FijarAprobaciones(factura);

        RegistrarCliente(factura);
        ExigirClientePersistidoParaCredito(factura);
        ExigirLimiteCredito(factura);
        factura.NumeroFiscal = numeroDocumento.Trim();
        factura.NumeroControl = control;
        factura.SerialEmisor = "CONTINGENCIA";
        factura.EnContingencia = true;
        factura.Estado = EstadoVenta.PendienteTransmitir;
        // El número interno también hace falta aquí: el índice único (OrganizacionId, Numero)
        // rechazaría la segunda contingencia si quedara vacío.
        factura.Numero = SiguienteNumeroVenta();

        var guardada = _ventas.Add(factura);
        RegistrarSalida(guardada, usuarioId);
        _cuentasPorCobrar?.CrearDesdeFactura(guardada, usuarioId);
        foreach (var aprobacion in borrador.Aprobaciones.Values)
            aprobacion.Consumir();
        return guardada;
        });
    }

    /// <summary>
    /// El número de control que toca usar en el próximo formato de contingencia (y si el talonario
    /// se está acabando), para proponerlo en el formulario. Null si no hay talonarios con lugar.
    /// </summary>
    public RangosContingencia.Sugerencia? SugerenciaContingencia() =>
        _rangos is null ? null : RangosContingencia.Siguiente(_rangos.GetAll(), NumerosDeControlUsados());

    private List<string> NumerosDeControlUsados() =>
        _rangos?.NumerosDeControlUsados().ToList()
        ?? [.. _ventas.GetAll().Select(v => v.NumeroControl).Where(n => !string.IsNullOrWhiteSpace(n))];

    public IReadOnlyList<Venta> PendientesDeTransmitir() =>
        [.. _ventas.GetAll().Where(v => v.Estado == EstadoVenta.PendienteTransmitir).OrderBy(v => v.Fecha)];

    /// <summary>
    /// Envía al emisor los documentos de contingencia. Se detiene en el primero que falle (el
    /// emisor sigue caído) y devuelve cuántos se transmitieron.
    /// </summary>
    public int TransmitirPendientes()
    {
        if (!_sesion.Puede(Permisos.Ventas.Contingencia))
            throw new InvalidOperationException("No tienes permiso para transmitir documentos de contingencia.");

        var caja = _caja();
        var pendientes = PendientesDeTransmitir().Where(v => _jornadas is null || v.CajaCodigo == caja?.Codigo);
        var transmitidos = 0;
        foreach (var pendiente in pendientes)
        {
            var transmitido = UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
            {
                var documento = _ventas.GetById(pendiente.Id);
                if (documento?.Estado != EstadoVenta.PendienteTransmitir)
                    return false;
                RegistrarActividadJornada();
                _emisor.TransmitirContingencia(documento, Emisora);
                _ventas.MarcarTransmitido(documento.Id, DateTime.Now);
                return true;
            });
            if (transmitido)
                transmitidos++;
        }
        return transmitidos;
    }

    // ---------------------------------------------------------------- Notas

    public bool PuedeEmitirNota(Venta? factura) =>
        factura is { Tipo: TipoDocumentoVenta.Factura, EsHistorico: false }
        && factura.Estado != EstadoVenta.Anulada;

    public IReadOnlyDictionary<int, (decimal Cantidad, decimal Base, decimal Iva, decimal Descuento)>
        DevolucionesPorRenglon(Venta factura) => factura.Lineas.All(l => l.RenglonFactura is null)
            ? new Dictionary<int, (decimal, decimal, decimal, decimal)>()
            : _ventas.GetAll()
                .Where(v => v.Tipo == TipoDocumentoVenta.NotaCredito && v.DocumentoAfectadoId == factura.Id && v.Vigente)
                .SelectMany(v => v.Lineas).Where(l => l.RenglonFactura.HasValue)
                .GroupBy(l => l.RenglonFactura!.Value)
                .ToDictionary(g => g.Key, g => (g.Sum(l => l.Cantidad), g.Sum(l => l.Monto),
                    g.Sum(l => l.Iva), g.Sum(l => l.DescuentoBs)));

    /// <summary>
    /// Lo que todavía se puede devolver de cada renglón de la factura: lo facturado menos lo
    /// que ya devolvieron las notas de crédito previas. Clave: artículo + presentación.
    /// </summary>
    public Dictionary<(int? ArticuloId, string Presentacion), decimal> DisponibleParaDevolver(Venta factura)
    {
        var devuelto = _ventas.GetAll()
            .Where(v => v.Tipo == TipoDocumentoVenta.NotaCredito && v.DocumentoAfectadoId == factura.Id && v.Vigente)
            .SelectMany(v => v.Lineas)
            .GroupBy(l => (l.ArticuloId, l.PresentacionNombre))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Cantidad));

        return factura.Lineas
            .GroupBy(l => (l.ArticuloId, l.PresentacionNombre))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Cantidad) - devuelto.GetValueOrDefault(g.Key));
    }

    /// <summary>
    /// Nota de crédito sobre una factura: devuelve (total o parcialmente) renglones de la
    /// factura, a sus mismos precios y alícuotas, y reingresa la mercancía al almacén.
    /// </summary>
    public Venta EmitirNotaCredito(Venta factura,
                                   IReadOnlyList<(VentaLinea LineaFactura, decimal Cantidad)> devoluciones,
                                   string motivo,
                                   int usuarioId)
    {
        if (!_sesion.Puede(Permisos.Ventas.NotaCredito))
            throw new InvalidOperationException("No tienes permiso para emitir notas de crédito.");

        var lineas = devoluciones.Where(d => d.Cantidad > 0).GroupBy(d => d.LineaFactura)
            .Select(g => (LineaFactura: g.Key, Cantidad: g.Sum(d => d.Cantidad))).ToList();
        if (lineas.Count == 0)
            throw new InvalidOperationException("Indique qué cantidad se devuelve de al menos un renglón.");

        // Bajo el candado: dos notas de crédito simultáneas sobre la misma factura no pueden
        // devolver entre las dos más de lo facturado.
        return EmisionAtomica(() =>
        {
        if (_ventas.GetById(factura.Id) is { } persistida && persistida.Lineas.Any(l => l.GrupoRecetaId.HasValue))
        {
            factura = persistida;
            if (lineas.Any(d => d.LineaFactura.RenglonFactura is null))
                throw new InvalidOperationException("Indique el renglón original para cada producto o servicio que se acredita.");
        }
        ValidarNota(factura, motivo);

        var disponible = DisponibleParaDevolver(factura);
        foreach (var grupo in lineas.GroupBy(d => (d.LineaFactura.ArticuloId, d.LineaFactura.PresentacionNombre)))
        {
            var pedido = grupo.Sum(d => d.Cantidad);
            var queda = disponible.GetValueOrDefault(grupo.Key);
            if (pedido > queda)
                throw new InvalidOperationException(
                    $"De {grupo.First().LineaFactura.Descripcion} solo quedan {queda:#,0.###} {grupo.Key.PresentacionNombre} por devolver.");
        }

        var historial = DevolucionesPorRenglon(factura).ToDictionary(p => p.Key, p => p.Value);
        var nota = NotaSobre(factura, TipoDocumentoVenta.NotaCredito, motivo, usuarioId);
        nota.Lineas = [.. lineas.Select(d =>
        {
            if (d.LineaFactura.RenglonFactura is not { } numero)
                return CalculoFiscal.DevolverLinea(d.LineaFactura, d.Cantidad, default);

            var original = factura.Lineas.SingleOrDefault(l => l.RenglonFactura == numero)
                ?? throw new InvalidOperationException("El renglón no pertenece a la factura afectada.");
            if (original.GrupoRecetaId.HasValue && original.PorcentajeManoObra.HasValue && d.Cantidad != 1m)
                throw new InvalidOperationException("Seleccione si acredita el renglón de mano de obra completo.");
            if (original.GrupoRecetaId.HasValue && !original.EsServicio && decimal.Round(d.Cantidad, 3) != d.Cantidad)
                throw new InvalidOperationException("La devolución de material admite hasta tres decimales.");
            var anterior = historial.GetValueOrDefault(numero);
            if (d.Cantidad > original.Cantidad - anterior.Cantidad)
                throw new InvalidOperationException($"La cantidad solicitada supera lo disponible de {original.Descripcion}.");

            var devuelta = CalculoFiscal.DevolverLinea(original, d.Cantidad, anterior);
            historial[numero] =
                (anterior.Cantidad + d.Cantidad, anterior.Base + devuelta.Monto,
                 anterior.Iva + devuelta.Iva, anterior.Descuento + devuelta.DescuentoBs);
            return devuelta;
        })];

        CalculoFiscal.Totalizar(nota, Emisora, percibeIgtf: false);

        return EmitirYGuardar(nota, guardada =>
        {
            RegistrarDevolucion(guardada, usuarioId);
            _cuentasPorCobrar?.AjustarPorNota(guardada, usuarioId);
        });
        });
    }

    /// <summary>
    /// Nota de débito sobre una factura: cargos adicionales (fletes, diferencias de precio…)
    /// como conceptos libres. No mueve el almacén.
    /// </summary>
    public Venta EmitirNotaDebito(Venta factura,
                                  IReadOnlyList<(string Descripcion, decimal MontoBs, TipoAlicuota Alicuota)> cargos,
                                  string motivo,
                                  int usuarioId)
    {
        if (!_sesion.Puede(Permisos.Ventas.NotaDebito))
            throw new InvalidOperationException("No tienes permiso para emitir notas de débito.");

        ValidarNota(factura, motivo);

        var validos = cargos.Where(c => !string.IsNullOrWhiteSpace(c.Descripcion) || c.MontoBs != 0).ToList();
        if (validos.Count == 0)
            throw new InvalidOperationException("Agregue al menos un cargo.");

        if (validos.Any(c => string.IsNullOrWhiteSpace(c.Descripcion) || c.MontoBs <= 0))
            throw new InvalidOperationException("Cada cargo necesita una descripción y un monto mayor que cero.");

        var generica = validos.Select(c => c.Descripcion).FirstOrDefault(InventarioService.DescripcionGenerica);
        if (generica is not null)
            throw new InvalidOperationException($"\"{generica.Trim()}\" es una descripción genérica: diga en qué consiste el cargo.");

        var org = Emisora;
        var nota = NotaSobre(factura, TipoDocumentoVenta.NotaDebito, motivo, usuarioId);
        nota.Lineas = [.. validos.Select(c =>
        {
            var l = new VentaLinea
            {
                Descripcion = c.Descripcion.Trim(),
                Cantidad = 1,
                Factor = 1,
                PresentacionNombre = string.Empty,
                PrecioUnitario = CalculoFiscal.Redondear(c.MontoBs),
                PrecioUnitarioUsd = factura.TasaCambioUsada > 0 ? Math.Round(c.MontoBs / factura.TasaCambioUsada, 2) : 0m,
                Alicuota = c.Alicuota
            };
            CalculoFiscal.CalcularLinea(l, org, factura.TasaCambioUsada, precioEnUsd: false);
            return l;
        })];

        CalculoFiscal.Totalizar(nota, org, percibeIgtf: false);
        return EmisionAtomica(() => EmitirYGuardar(nota,
            guardada => _cuentasPorCobrar?.AjustarPorNota(guardada, usuarioId)));
    }

    private void ValidarNota(Venta factura, string motivo)
    {
        if (!PuedeEmitirNota(factura))
            throw new InvalidOperationException("Solo se emiten notas sobre una factura fiscal vigente.");

        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Indique el motivo de la nota.");

        if (!PuedeEmitir(out var error))
            throw new InvalidOperationException(error);
    }

    private Venta NotaSobre(Venta factura, TipoDocumentoVenta tipo, string motivo, int usuarioId)
    {
        var nota = PrepararNueva(new Venta(), tipo, usuarioId);
        nota.DocumentoAfectadoId = factura.Id;
        nota.DocumentoAfectadoNumero = factura.NumeroFiscal;
        nota.DocumentoAfectadoFecha = factura.Fecha;
        nota.Concepto = motivo.Trim();
        nota.ClienteId = factura.ClienteId;
        nota.ClienteRif = factura.ClienteRif;
        nota.ClienteNombre = factura.ClienteNombre;
        nota.ClienteDireccion = factura.ClienteDireccion;
        nota.ClienteTelefono = factura.ClienteTelefono;
        nota.ClienteCorreo = factura.ClienteCorreo;
        nota.TasaCambioUsada = factura.TasaCambioUsada;
        return nota;
    }

    // ---------------------------------------------------------------- Emisión y almacén

    /// <summary>
    /// El precio, la alícuota y la descripción de cada renglón salen del catálogo, no de lo que
    /// mande la pantalla: quien factura no puede cambiar el precio de un artículo ni de un
    /// servicio. Se lee el artículo de la base en el momento de emitir, así que un precio
    /// cambiado en el catálogo mientras el editor estaba abierto también se respeta.
    /// </summary>
    private void FijarDesdeCatalogo(Venta factura)
    {
        foreach (var linea in factura.Lineas.Where(l => l.ArticuloId is not null))
        {
            var articulo = _articulos.GetById(linea.ArticuloId!.Value)
                ?? throw new InvalidOperationException($"{linea.Descripcion} ya no existe en el catálogo.");

            if (!articulo.Activo)
                throw new InvalidOperationException($"{articulo.Etiqueta} está inactivo y no se puede facturar.");
            if (linea.GrupoRecetaId is null && articulo.EsServicioDeReceta)
                throw new InvalidOperationException($"Agregue {articulo.Etiqueta} como parte de una receta. Puede buscar recetas por nombre en Ventas.");

            // Se vende solo en la unidad base: factor 1 y el precio del artículo.
            linea.Codigo = articulo.Codigo;
            linea.Descripcion = articulo.Descripcion;
            linea.EsServicio = articulo.EsServicio;
            linea.PresentacionNombre = articulo.UnidadCorta;
            linea.Factor = 1m;
            linea.PrecioUnitarioUsd = articulo.PrecioVenta;
            linea.Alicuota = articulo.Alicuota;
            linea.PorcentajeManoObra = linea.GrupoRecetaId.HasValue && articulo.EsServicio
                ? articulo.PorcentajeManoObra : null;
        }

        if (ErrorRecetas(factura) is { } error)
            throw new InvalidOperationException(error);
    }

    private Venta PrepararNueva(Venta borrador, TipoDocumentoVenta tipo, int usuarioId)
    {
        var documento = borrador.Clonar();
        documento.Id = 0;
        foreach (var pago in documento.Pagos)
        {
            pago.Id = 0;
            pago.Referencia = RequiereReferenciaPago(pago.Metodo) ? (pago.Referencia ?? string.Empty).Trim() : string.Empty;
            pago.CuentaBancariaId = null;
        }
        documento.Tipo = tipo;
        documento.MotivoCortesia = documento.Lineas.Any(l => l.EsCortesia)
            ? documento.MotivoCortesia.Trim() : string.Empty;
        documento.Fecha = DateTime.Now;
        var caja = _caja();
        documento.CajaId = caja?.Id;
        documento.CajaCodigo = caja?.Codigo.Trim() ?? string.Empty;
        documento.TurnoId = documento.EsVentaComercial ? _turno()?.Id : null;
        documento.Estado = EstadoVenta.Registrada;
        documento.EsHistorico = false;
        if (documento.EsOrdenEntrega)
        {
            documento.NumeroFiscal = string.Empty;
            documento.NumeroControl = string.Empty;
            documento.SerialEmisor = string.Empty;
            documento.DocumentoRuta = string.Empty;
            documento.NumeroZ = null;
            documento.EnContingencia = false;
            documento.FechaTransmision = null;
            documento.DocumentoAfectadoId = null;
            documento.DocumentoAfectadoNumero = string.Empty;
            documento.DocumentoAfectadoFecha = null;
        }
        documento.CreadoPorId = usuarioId;
        documento.FechaCreacion = DateTime.Now;
        documento.ClienteRif = IdentificacionCliente.Normalizar(documento.ClienteRif) ?? documento.ClienteRif.Trim();
        documento.ClienteNombre = documento.ClienteNombre.Trim();
        documento.ClienteDireccion = documento.ClienteDireccion.Trim();
        documento.ClienteTelefono = documento.ClienteTelefono.Trim();
        documento.ClienteCorreo = documento.ClienteCorreo.Trim();
        // Consumidor final: sin identificación no hay ficha que enlazar.
        if (documento.EsConsumidorFinal)
            documento.ClienteId = null;
        return documento;
    }

    /// <summary>
    /// Da de alta al cliente (o pone al día su ficha) y enlaza la factura con él. Va después de
    /// validar y ANTES de emitir porque la factura es inalterable: el ClienteId tiene que estar
    /// puesto al guardarla. Si luego el emisor falla, el cliente queda en el padrón, que es
    /// inocuo. En contado un fallo del padrón no impide facturar; a crédito sí, porque la deuda
    /// debe quedar enlazada a un cliente persistido.
    /// </summary>
    private void RegistrarCliente(Venta factura)
    {
        if (_clientes is null || factura.EsConsumidorFinal)
            return;

        try
        {
            factura.ClienteId = _clientes.RegistrarDesdeFactura(factura) ?? factura.ClienteId;
        }
        catch (Exception ex)
        {
            if (factura.CondicionPago == CondicionVenta.Credito)
                throw new InvalidOperationException(
                    "No se pudo guardar el cliente en el padrón. La venta a crédito no se emitió.", ex);
            // En contado la factura lleva su snapshot del cliente igual.
        }
    }

    private static void ExigirClientePersistidoParaCredito(Venta factura)
    {
        if (factura.CondicionPago == CondicionVenta.Credito && factura.ClienteId is null or 0)
            throw new InvalidOperationException(
                "La venta a crédito necesita un cliente registrado en el padrón; no se emitió la factura.");
    }

    private void ExigirLimiteCredito(Venta factura)
    {
        if (factura.CondicionPago != CondicionVenta.Credito || factura.ClienteId is not { } clienteId || _clientes is null)
            return;
        var cliente = _clientes.PorId(clienteId);
        if (cliente is null || !ClientesService.MismaIdentificacion(cliente.Rif, factura.ClienteRif))
            throw new InvalidOperationException("La identificación no corresponde al cliente de la venta a crédito.");
        if (cliente.LimiteCreditoBs is not { } limite)
            return;

        var nuevoSaldo = CalculoFiscal.Redondear(CalculoFiscal.Pendiente(factura));
        if (nuevoSaldo > 0 && DeudaVigenteCliente(clienteId) + nuevoSaldo > limite)
            throw new InvalidOperationException($"La venta supera el límite de crédito de Bs {limite:N2} del cliente.");
    }

    /// <summary>
    /// Documento ya emitido en el emisor fiscal cuya transacción todavía no se confirmó. Si algo
    /// falla de aquí al final de <see cref="EmisionAtomica"/>, el documento existe para el fisco
    /// pero no en la base, y va al diario fiscal.
    /// </summary>
    private Venta? _emitidoSinConfirmar;

    /// <summary>
    /// Una emisión entera en una transacción, con el candado de documentos: validar, emitir,
    /// guardar y mover el almacén, todo o nada. Si la base falla DESPUÉS de emitir (incluida la
    /// confirmación final), el documento queda en el diario fiscal, como siempre.
    /// </summary>
    private Venta EmisionAtomica(Func<Venta> emision)
    {
        _emitidoSinConfirmar = null;
        try
        {
            return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, emision);
        }
        catch (Exception ex) when (_emitidoSinConfirmar is { } documento && ex is not EmitidoSinGuardarException)
        {
            throw EmitidoSinGuardar(documento, ex);
        }
        finally
        {
            _emitidoSinConfirmar = null;
        }
    }

    /// <summary>
    /// Emite, guarda y, en el mismo intento, mueve el almacén (<paramref name="despues"/>): si la
    /// salida o la entrada fallan, la venta tampoco queda, y el documento emitido va al diario.
    /// </summary>
    private Venta EmitirYGuardar(Venta documento, Action<Venta>? despues)
    {
        RegistrarActividadJornada();
        ResultadoFiscal resultado;
        try
        {
            resultado = _emisor.Emitir(documento, Emisora);
        }
        catch (EmisorFiscalException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        catch (EmisionInciertaException ex)
        {
            // No se sabe si quedó emitido: no se guarda ni se ofrece contingencia (podría
            // duplicarse); queda en el diario para verificarlo en el emisor.
            DiarioFiscal.Anotar("Incierto", documento, ex);
            throw new EmitidoSinGuardarException(
                $"{ex.Message}\n\nNO lo vuelva a emitir hasta verificarlo: si quedó emitido, regístrelo a mano. " +
                $"Quedó anotado en el diario fiscal ({DiarioFiscal.RutaTexto}).", ex);
        }

        documento.NumeroFiscal = resultado.NumeroDocumento;
        documento.NumeroControl = resultado.NumeroControl;
        documento.SerialEmisor = resultado.SerialEmisor;
        documento.Fecha = resultado.FechaHora;
        documento.DocumentoRuta = resultado.RutaDocumento ?? string.Empty;
        _emitidoSinConfirmar = documento;

        // El número interno (VTA-) es "el último + 1" y no es fiscal. Bajo el candado de
        // documentos no debería chocar nunca; el reintento queda por si una instalación vieja (sin
        // candado) escribe a la vez. Cualquier otro fallo va al diario.
        const int intentos = 3;
        for (var intento = 1; ; intento++)
        {
            documento.Numero = SiguienteNumeroVenta();
            Venta guardada;
            try
            {
                guardada = _ventas.Add(documento);
            }
            catch (Exception) when (intento < intentos && NumeroYaTomado(documento.Numero))
            {
                documento.Id = 0;
                foreach (var pago in documento.Pagos)
                    pago.Id = 0;
                continue;
            }
            catch (Exception ex)
            {
                throw EmitidoSinGuardar(documento, ex);
            }

            try
            {
                despues?.Invoke(guardada);
            }
            catch (Exception ex)
            {
                throw EmitidoSinGuardar(documento, ex);
            }

            return guardada;
        }
    }

    private void RegistrarActividadJornada()
    {
        if (_jornadas is not { } jornadas)
            return;
        var caja = _caja() ?? throw new InvalidOperationException("Tu usuario no tiene una caja activa asignada.");
        if (jornadas.Impedimento(caja) is { } impedimento)
            throw new InvalidOperationException(impedimento);
        jornadas.RegistrarDia(caja.Id, jornadas.Ahora);
    }

    private static EmitidoSinGuardarException EmitidoSinGuardar(Venta documento, Exception ex)
    {
        DiarioFiscal.Anotar("Documento", documento, ex);
        return new EmitidoSinGuardarException(
            $"El documento {documento.NumeroFiscal} (control {documento.NumeroControl}) YA SE EMITIÓ, " +
            $"pero no se pudo guardar en la base: {ex.Message}\n\nQuedó anotado en el diario fiscal " +
            $"({DiarioFiscal.RutaTexto}) para registrarlo a mano.", ex);
    }

    private bool NumeroYaTomado(string numero)
    {
        try
        {
            return _ventas.GetAll().Any(v => v.Numero == numero);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>La factura descuenta el almacén con UNA salida de N renglones, en unidad base.</summary>
    private void RegistrarSalida(Venta factura, int usuarioId)
    {
        // Los servicios no salen del almacén.
        var lineas = factura.Lineas.Where(l => l.ArticuloId is not null && !l.EsServicio).ToList();
        if (lineas.Count == 0)
            return;

        var articulos = _articulos.GetAll().ToDictionary(a => a.Id);

        _salidas.Add(new SalidaInventario
        {
            Numero = SiguienteNumero(_salidas.GetAll().Select(s => s.Numero), PrefijoSalida),
            Fecha = factura.Fecha.Date,
            Destino = AreaDestino.Venta,
            Motivo = MotivoSalida.Venta,
            RetiradoPor = factura.EsConsumidorFinal ? "Consumidor final" : factura.ClienteNombre,
            AutorizadoPorId = usuarioId,
            AutorizadoPorNombre = _sesion.UsuarioActual?.NombreCompleto ?? string.Empty,
            CreadoPorId = usuarioId,
            FechaCreacion = DateTime.Now,
            Estado = EstadoSalida.Registrada,
            VentaId = factura.Id,
            Observaciones = $"{factura.TipoTexto} {factura.NumeroComercial}",
            Lineas = [.. lineas.Select(l => new SalidaInventarioLinea
            {
                ArticuloId = l.ArticuloId!.Value,
                ArticuloCodigo = l.Codigo,
                ArticuloNombre = l.Descripcion,
                UnidadTexto = articulos.TryGetValue(l.ArticuloId.Value, out var a) ? a.UnidadCorta : string.Empty,
                Cantidad = Math.Round(l.CantidadBase, 4)
            })]
        });
    }

    /// <summary>La nota de crédito reingresa la mercancía con una entrada de devolución.</summary>
    private void RegistrarDevolucion(Venta nota, int usuarioId)
    {
        // Devolver un servicio es solo una reversa fiscal: no hay nada que reingresar.
        var lineas = nota.Lineas.Where(l => l.ArticuloId is not null && !l.EsServicio).ToList();
        if (lineas.Count == 0)
            return;

        var articulos = _articulos.GetAll().ToDictionary(a => a.Id);

        _entradas.Add(new EntradaInventario
        {
            Numero = SiguienteNumero(_entradas.GetAll().Select(e => e.Numero), PrefijoEntrada),
            Tipo = TipoEntrada.DevolucionVenta,
            Fecha = nota.Fecha.Date,
            ProveedorNombre = nota.EsConsumidorFinal ? "Consumidor final" : nota.ClienteNombre,
            NumeroDocumento = nota.NumeroFiscal,
            Observaciones = $"Nota de crédito {nota.NumeroFiscal} sobre factura {nota.DocumentoAfectadoNumero}: {nota.Concepto}",
            Estado = EstadoEntrada.Registrada,
            VentaId = nota.Id,
            CreadoPorId = usuarioId,
            CreadoPorNombre = _sesion.UsuarioActual?.NombreCompleto ?? string.Empty,
            FechaCreacion = DateTime.Now,
            Lineas = [.. lineas.Select(l => new EntradaInventarioLinea
            {
                ArticuloId = l.ArticuloId!.Value,
                ArticuloCodigo = l.Codigo,
                ArticuloNombre = l.Descripcion,
                UnidadTexto = articulos.TryGetValue(l.ArticuloId.Value, out var a) ? a.UnidadCorta : string.Empty,
                PresentacionNombre = l.PresentacionNombre,
                Factor = l.Factor,
                CantidadPresentacion = l.Cantidad,
                Cantidad = Math.Round(l.CantidadBase, 4)
            })]
        });
    }

    private string SiguienteNumeroVenta(string prefijo = Prefijo)
    {
        var ultimo = _ventas.GetAll().Select(v => v.Numero)
            .Where(n => n.StartsWith(Prefijo, StringComparison.Ordinal)
                     || n.StartsWith(PrefijoOrden, StringComparison.Ordinal))
            .Select(n => ValorCorrelativo(n, Prefijo.Length))
            .DefaultIfEmpty(0)
            .Max();
        return $"{prefijo}{ultimo + 1:D6}";
    }

    private static string SiguienteNumero(IEnumerable<string> numeros, string prefijo)
    {
        var ultimo = numeros
            .Where(n => n.StartsWith(prefijo, StringComparison.Ordinal))
            .Select(n => ValorCorrelativo(n, prefijo.Length))
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefijo}{ultimo + 1:D6}";
    }

    private static int ValorCorrelativo(string numero, int longitudPrefijo) =>
        int.TryParse(numero.AsSpan(longitudPrefijo), out var valor) ? valor : 0;
}

/// <summary>Un documento emitido en el emisor fiscal que no llegó a la base (ya está en el diario fiscal).</summary>
public sealed class EmitidoSinGuardarException(string mensaje, Exception interna)
    : InvalidOperationException(mensaje, interna);
