using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

public sealed partial class CuentasPorCobrarService
{
    public bool PuedeGestionarCargos => _cargos is not null && _sesion.Puede(Permisos.CuentasPorCobrar.GestionarCargos);
    public bool PuedeGestionarIslr => _retencionesIslr is not null && _sesion.Puede(Permisos.CuentasPorCobrar.GestionarIslr);

    public IReadOnlyList<CargoCliente> Cargos(int cuentaId) =>
        [.. (_cargos?.GetAll() ?? []).Where(c => c.CuentaPorCobrarId == cuentaId).OrderByDescending(c => c.Fecha).ThenByDescending(c => c.Id)];

    public IReadOnlyList<MovimientoCuentaPorCobrar> NotasParaVincular(int cuentaId)
    {
        var usadas = Cargos(cuentaId).Where(c => c.FechaReversion is null).Select(c => c.NotaDebitoId).ToHashSet();
        return [.. Movimientos(cuentaId).Where(m => m.Tipo == TipoMovimientoCuentaPorCobrar.NotaDebito &&
            m.DocumentoVentaId is not null && !usadas.Contains(m.DocumentoVentaId))];
    }

    public IReadOnlyList<CuentaPorCobrar> DeudasCliente(int clienteId) =>
        [.. _cuentas.GetByCliente(clienteId).Where(c => c.SaldoBs > 0).OrderBy(c => c.FechaEmision)];

    public IReadOnlyList<RetencionIslrRecibida> RetencionesIslr(int cuentaId) =>
        [.. (_retencionesIslr?.GetAll() ?? []).Where(r => r.Aplicaciones.Any(a => a.CuentaPorCobrarId == cuentaId))
            .OrderByDescending(r => r.Fecha).ThenByDescending(r => r.Id)];

    public CargoCliente RegistrarCargo(int cuentaId, TipoCargoCliente tipo, DateTime fecha, DateTime vencimiento,
        decimal importe, string concepto, string referencia, int? notaDebitoId)
    {
        var usuario = ExigirUsuarioAjuste(PuedeGestionarCargos);
        concepto = concepto.Trim();
        referencia = referencia.Trim();
        if (!Enum.IsDefined(tipo) || !ImportePositivo(importe) || concepto.Length is 0 or > 180 || referencia.Length is 0 or > 60 ||
            fecha.Date > DateTime.Today || vencimiento.Date < fecha.Date)
            throw new InvalidOperationException("Revise el tipo, el importe, las fechas, el concepto y la referencia del cargo.");

        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var cuenta = CuentaParaAjuste(cuentaId);
            if (fecha.Date < cuenta.FechaEmision.Date)
                throw new InvalidOperationException("El cargo no puede ser anterior a la factura.");

            var movimientos = Movimientos(cuentaId);
            var nota = notaDebitoId is null ? null : NotasParaVincular(cuentaId).SingleOrDefault(n => n.DocumentoVentaId == notaDebitoId);
            if (notaDebitoId is not null && (nota is null || nota.MontoBs != importe || nota.Fecha.Date > fecha.Date))
                throw new InvalidOperationException("La nota debe corresponder a esta cuenta y tener el mismo importe del cargo.");
            if (tipo == TipoCargoCliente.Mora)
            {
                var aFecha = cuenta.Clonar();
                aFecha.SaldoBs -= movimientos.Where(m => m.Fecha.Date > fecha.Date).Sum(m => m.EfectoBs) + (nota?.MontoBs ?? 0m);
                if (!PlanCuotasCredito.Cuotas(aFecha, movimientos.Where(m => m.Fecha.Date <= fecha.Date && m.Id != nota?.Id))
                        .Any(c => c.Vence.Date < fecha.Date && c.SaldoBs > 0))
                    throw new InvalidOperationException("La cuenta debe tener saldo vencido en la fecha del recargo.");
            }

            var cargo = _cargos!.Add(new CargoCliente
            {
                CuentaPorCobrarId = cuentaId, Tipo = tipo, Fecha = fecha.Date, Vencimiento = vencimiento.Date,
                MontoBs = importe, Concepto = concepto, Referencia = referencia, NotaDebitoId = notaDebitoId,
                UsuarioId = usuario, FechaRegistro = DateTime.Now
            });
            if (nota is null)
                CambiarSaldoAjuste(cuenta, importe, fecha);

            AgregarMovimiento(cuentaId, nota is null ? TipoMovimientoCuentaPorCobrar.CargoManual : TipoMovimientoCuentaPorCobrar.VinculacionCargo,
                nota is null ? importe : 0m, fecha, $"{cargo.TipoTexto} · {concepto}", usuario,
                documentoVentaId: notaDebitoId, documentoOrigen: referencia, cargoClienteId: cargo.Id, vencimientoCargo: vencimiento.Date);
            return cargo;
        });
    }

    public void RevertirCargo(int id, string motivo)
    {
        var usuario = ExigirUsuarioAjuste(PuedeGestionarCargos);
        motivo = ExigirMotivo(motivo);
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_cargos!.GetById(id) is not { FechaReversion: null } cargo)
                throw new InvalidOperationException("El cargo ya fue revertido o no existe.");
            var cuenta = CuentaParaAjuste(cargo.CuentaPorCobrarId);
            var vinculado = cargo.NotaDebitoId is not null;
            if (!vinculado)
                CambiarSaldoAjuste(cuenta, -cargo.MontoBs, DateTime.Today);
            AgregarMovimiento(cuenta.Id, vinculado ? TipoMovimientoCuentaPorCobrar.DesvinculacionCargo : TipoMovimientoCuentaPorCobrar.ReversionCargoManual,
                vinculado ? 0m : cargo.MontoBs, DateTime.Today, motivo, usuario,
                documentoVentaId: cargo.NotaDebitoId, documentoOrigen: cargo.Referencia, cargoClienteId: cargo.Id);
            cargo.FechaReversion = DateTime.Now;
            cargo.UsuarioReversionId = usuario;
            cargo.MotivoReversion = motivo;
            _cargos.Update(cargo);
        });
    }

    public RetencionIslrRecibida RegistrarRetencionIslr(int clienteId, string agente, string numero, DateTime fecha, decimal total,
        IReadOnlyList<AplicacionRetencionIslr> aplicaciones)
    {
        var usuario = ExigirUsuarioAjuste(PuedeGestionarIslr);
        var identificacion = Rif.Normalizar(agente);
        numero = numero.Trim().ToUpperInvariant();
        if (identificacion is null || !Rif.EsRifValido(identificacion) || numero.Length is 0 or > 60 || fecha.Date > DateTime.Today || !ImportePositivo(total))
            throw new InvalidOperationException("Revise el RIF del agente, número, fecha e importe del comprobante.");
        if (aplicaciones.Count == 0 || aplicaciones.Select(a => a.CuentaPorCobrarId).Distinct().Count() != aplicaciones.Count ||
            aplicaciones.Any(a => !ImportePositivo(a.MontoBs)) || aplicaciones.Sum(a => a.MontoBs) != total)
            throw new InvalidOperationException("Distribuya el total del comprobante entre facturas distintas.");

        return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_retencionesIslr!.GetAll().Any(r => r.FechaReversion is null && r.AgenteRif == identificacion && r.Numero == numero))
                throw new InvalidOperationException("Ya existe un comprobante vigente con ese número para el agente.");
            var cuadres = aplicaciones.Select(a => (Aplicacion: a, Cuenta: CuentaParaAjuste(a.CuentaPorCobrarId))).ToList();
            if (cuadres.Any(p => p.Cuenta.ClienteId != clienteId || fecha.Date < p.Cuenta.FechaEmision.Date || p.Aplicacion.MontoBs > p.Cuenta.SaldoBs))
                throw new InvalidOperationException("Revise el cliente, la fecha y el saldo pendiente de cada factura.");

            var comprobante = _retencionesIslr.Add(new RetencionIslrRecibida
            {
                ClienteId = clienteId, AgenteRif = identificacion, Numero = numero, Fecha = fecha.Date,
                MontoBs = total, UsuarioId = usuario, FechaRegistro = DateTime.Now,
                Aplicaciones = [.. aplicaciones.Select(a => new AplicacionRetencionIslr { CuentaPorCobrarId = a.CuentaPorCobrarId, MontoBs = a.MontoBs })]
            });
            foreach (var (aplicacion, cuenta) in cuadres)
            {
                CambiarSaldoAjuste(cuenta, -aplicacion.MontoBs, fecha);
                AgregarMovimiento(cuenta.Id, TipoMovimientoCuentaPorCobrar.RetencionIslr, aplicacion.MontoBs,
                    fecha, $"Retención ISLR · {identificacion}", usuario, documentoOrigen: numero, retencionIslrId: comprobante.Id);
            }
            return comprobante;
        });
    }

    public void RevertirRetencionIslr(int id, string motivo)
    {
        var usuario = ExigirUsuarioAjuste(PuedeGestionarIslr);
        motivo = ExigirMotivo(motivo);
        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            if (_retencionesIslr!.GetById(id) is not { FechaReversion: null } comprobante || comprobante.Aplicaciones.Count == 0)
                throw new InvalidOperationException("El comprobante ya fue revertido o no existe.");
            foreach (var aplicacion in comprobante.Aplicaciones)
            {
                var cuenta = CuentaParaAjuste(aplicacion.CuentaPorCobrarId);
                CambiarSaldoAjuste(cuenta, aplicacion.MontoBs, DateTime.Today);
                AgregarMovimiento(cuenta.Id, TipoMovimientoCuentaPorCobrar.ReversionRetencionIslr, aplicacion.MontoBs,
                    DateTime.Today, motivo, usuario, documentoOrigen: comprobante.Numero, retencionIslrId: comprobante.Id);
            }
            comprobante.FechaReversion = DateTime.Now;
            comprobante.UsuarioReversionId = usuario;
            comprobante.MotivoReversion = motivo;
            _retencionesIslr.Update(comprobante);
        });
    }

    private CuentaPorCobrar CuentaParaAjuste(int id) => _cuentas.GetById(id)?.Clonar()
        ?? throw new InvalidOperationException("La cuenta por cobrar ya no existe.");

    private void CambiarSaldoAjuste(CuentaPorCobrar cuenta, decimal delta, DateTime fecha)
    {
        cuenta.SaldoBs = CalculoFiscal.Redondear(cuenta.SaldoBs + delta);
        if (!TesoreriaService.EsMonto(Math.Abs(cuenta.SaldoBs)))
            throw new InvalidOperationException("El ajuste excede los importes admitidos por el estado de cuenta.");
        ActualizarEstado(cuenta, fecha);
        _cuentas.Update(cuenta);
    }

    private int ExigirUsuarioAjuste(bool autorizado) => autorizado && _sesion.UsuarioActual is { } usuario ? usuario.Id
        : throw new InvalidOperationException("No tienes permiso para registrar o revertir este ajuste.");

    private static bool ImportePositivo(decimal monto) => monto > 0 && TesoreriaService.EsMonto(monto);

    private static string ExigirMotivo(string motivo) => motivo.Trim() is { Length: > 0 and <= 300 } valido
        ? valido : throw new InvalidOperationException("Indique un motivo de hasta 300 caracteres.");
}
