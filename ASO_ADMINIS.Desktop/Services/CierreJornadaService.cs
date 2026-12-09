using ASO_ADMINIS.Desktop.Models;
using ASO_ADMINIS.Desktop.Services.Fiscal;

namespace ASO_ADMINIS.Desktop.Services;

public sealed class CierreJornadaService(
    JornadasCaja jornadas, TurnosService turnos, CierreService fiscal, ISesionActual sesion)
{
    public JornadaCaja? Actual => sesion.CajaActual is { } caja ? jornadas.EnCurso(caja.Id) : null;
    public bool PuedeCerrar => sesion.Puede(Permisos.Turnos.Cerrar) &&
        (!fiscal.Emisor.TieneReportesXZ || sesion.Puede(Permisos.Ventas.CierreZ));
    public bool PuedeRevisar => sesion.Puede(Permisos.Turnos.CerrarAjeno) && sesion.Puede(Permisos.Ventas.CierreZ);
    public bool PuedeCerrarSinArqueo(Turno turno) =>
        sesion.Puede(Permisos.Turnos.CerrarAjeno) && turno.Apertura.Date < jornadas.Ahora.Date;

    public CierreZ? Cerrar(DateTime dia, Turno? turno, decimal contadoBs, decimal contadoDivisa,
        string observaciones, bool sinArqueo = false)
    {
        var caja = CajaActual();
        var jornada = UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var actual = jornadas.EnCurso(caja.Id);
            if (actual is null || actual.Dia != dia.Date || actual.Estado != EstadoJornadaCaja.Abierta)
                throw new InvalidOperationException("La jornada cambió. Actualiza la pantalla antes de cerrar.");

            ExigirCierre(fiscal.Emisor.TieneReportesXZ);
            var abierto = turnos.TurnoAbierto();
            if (abierto?.Id != turno?.Id || (abierto is not null && abierto.Apertura.Date != actual.Dia))
                throw new InvalidOperationException("El turno cambió. Actualiza la pantalla antes de cerrar.");

            if (abierto is not null)
            {
                if (sinArqueo)
                    turnos.CerrarSinArqueo(abierto, observaciones);
                else
                    turnos.Cerrar(abierto, contadoBs, contadoDivisa, observaciones);
            }

            var registrada = jornadas.RegistrarDia(caja.Id, dia);
            registrada.RequiereZ = fiscal.Emisor.TieneReportesXZ;
            if (registrada.RequiereZ)
            {
                registrada.Estado = EstadoJornadaCaja.ZPendiente;
                jornadas.Guardar(registrada);
            }
            else
                Finalizar(registrada, null);
            return registrada;
        });

        return jornada.RequiereZ ? CompletarZ(jornada.Id) : null;
    }

    public CierreZ? CompletarZ(int jornadaId)
    {
        var caja = CajaActual();
        ExigirCierre(requiereZ: true);
        if (!fiscal.Emisor.TieneReportesXZ)
            throw new InvalidOperationException("Conecta la máquina fiscal de esta caja para completar el Z.");

        var intento = Guid.NewGuid();
        var serial = string.Empty;
        var verificar = UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var jornada = ExigirJornada(caja, jornadaId, EstadoJornadaCaja.ZPendiente);
            var estado = fiscal.Emisor.ProbarConexion();
            if (!estado.Disponible || string.IsNullOrWhiteSpace(estado.Serial))
                throw new InvalidOperationException($"El arqueo quedó guardado y el Z sigue pendiente. {estado.Detalle}");
            serial = estado.Serial;
            if (jornada.SerialEmisor.Length > 0 && jornada.SerialEmisor != serial)
                throw new InvalidOperationException("El Z pendiente pertenece a otra máquina fiscal.");

            ResumenFiscal x;
            try { x = fiscal.ReporteX(caja.Codigo); }
            catch (EmisorFiscalException ex)
            {
                throw new InvalidOperationException($"El arqueo quedó guardado y el Z sigue pendiente. {ex.Message}", ex);
            }
            var registrados = fiscal.DocumentosParaZ(caja.Codigo, serial, jornada.Dia);
            if (x.Documentos == 0 && registrados.Count == 0)
            {
                Finalizar(jornada, null);
                return false;
            }

            jornada.SerialEmisor = serial;
            jornada.Estado = EstadoJornadaCaja.ZPorVerificar;
            jornada.IntentoZ = intento;
            jornada.IntentadoEl = jornadas.Ahora;
            jornadas.Guardar(jornada);
            return x.Documentos > 0;
        });
        if (!verificar)
        {
            if (Actual?.Estado == EstadoJornadaCaja.ZPorVerificar)
                throw new InvalidOperationException("La máquina no tiene operaciones acumuladas, pero hay documentos sin Z. Verifica si ya se emitió el reporte.");
            return null;
        }

        ResumenFiscal? emitido = null;
        IReadOnlyList<Venta> documentos = [];
        var enviado = false;
        try
        {
            return UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
            {
                var jornada = ExigirJornada(caja, jornadaId, EstadoJornadaCaja.ZPorVerificar);
                if (jornada.IntentoZ != intento)
                    throw new InvalidOperationException("El intento de cierre cambió. Consulta el estado de la jornada.");
                ExigirCierre(requiereZ: true);
                documentos = fiscal.DocumentosParaZ(caja.Codigo, serial, jornada.Dia);
                enviado = true;
                emitido = fiscal.Emisor.ReporteZ(caja.Codigo);
                var cierre = fiscal.RegistrarZ(caja.Codigo, serial, emitido, documentos);
                Finalizar(jornada, cierre.Id);
                return cierre;
            });
        }
        catch (Exception ex) when (!enviado || ex is EmisorFiscalException)
        {
            UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
            {
                var jornada = jornadas.EnCurso(caja.Id);
                if (jornada?.Id == jornadaId && jornada.IntentoZ == intento)
                {
                    jornada.Estado = EstadoJornadaCaja.ZPendiente;
                    jornada.IntentoZ = null;
                    jornadas.Guardar(jornada);
                }
            });
            throw new InvalidOperationException($"El arqueo quedó guardado y el Z sigue pendiente. {ex.Message}", ex);
        }
        catch (Exception ex)
        {
            DiarioFiscal.Anotar("CierreZ", new
            {
                JornadaId = jornadaId, Caja = caja.Codigo, Serial = serial, Reporte = emitido,
                Documentos = documentos.Select(v => v.Id).ToArray()
            }, ex);
            throw new InvalidOperationException("El Z quedó por verificar. Consulta la máquina y el diario fiscal antes de continuar.", ex);
        }
    }

    public void Revisar(int jornadaId, string motivo, ResumenFiscal? reporte = null)
    {
        var caja = CajaActual();
        if (!PuedeRevisar || string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 500)
            throw new InvalidOperationException("La revisión requiere permiso de supervisión y un motivo de hasta 500 caracteres.");

        UnidadDeTrabajo.Ejecutar(UnidadDeTrabajo.Documentos, () =>
        {
            var jornada = ExigirJornada(caja, jornadaId, EstadoJornadaCaja.ZPorVerificar);
            jornada.RevisadaPorId = UsuarioId();
            jornada.RevisadaEl = jornadas.Ahora;
            jornada.MotivoRevision = motivo.Trim();
            if (reporte is null)
            {
                jornada.IntentoZ = null;
                jornada.Estado = EstadoJornadaCaja.ZPendiente;
                jornadas.Guardar(jornada);
                return;
            }

            if (reporte.NumeroZ <= 0 || reporte.Documentos < 0 || reporte.FechaHora.Date < jornada.Dia ||
                reporte.FechaHora > jornadas.Ahora || string.IsNullOrWhiteSpace(jornada.SerialEmisor))
                throw new InvalidOperationException("El número, la fecha o los documentos del Z no son válidos para esa jornada.");
            if (fiscal.Historial().Any(c => c.CajaCodigo == caja.Codigo && c.NumeroZ == reporte.NumeroZ))
                throw new InvalidOperationException("Ese número de Z ya se registró en la caja.");

            var documentos = fiscal.DocumentosParaZ(caja.Codigo, jornada.SerialEmisor, jornada.Dia);
            var cierre = fiscal.RegistrarZ(caja.Codigo, jornada.SerialEmisor, reporte, documentos);
            Finalizar(jornada, cierre.Id);
        });
    }

    private JornadaCaja ExigirJornada(Caja caja, int id, EstadoJornadaCaja estado)
    {
        var jornada = jornadas.EnCurso(caja.Id);
        if (jornada?.Id != id || jornada.Estado != estado || turnos.TurnoAbierto() is not null)
            throw new InvalidOperationException("La jornada de esta caja ya no está en el estado esperado.");
        return jornada;
    }

    private void Finalizar(JornadaCaja jornada, int? cierreZId)
    {
        jornada.Estado = EstadoJornadaCaja.Cerrada;
        jornada.IntentoZ = null;
        jornada.CerradaEl = jornadas.Ahora;
        jornada.CerradaPorId = UsuarioId();
        jornada.CierreZId = cierreZId;
        jornadas.Guardar(jornada);
    }

    private void ExigirCierre(bool requiereZ)
    {
        if (!sesion.Puede(Permisos.Turnos.Cerrar) || (requiereZ && !sesion.Puede(Permisos.Ventas.CierreZ)))
            throw new InvalidOperationException("No tienes permiso para completar el cierre de esta caja.");
    }

    private Caja CajaActual() => sesion.CajaActual ?? throw new InvalidOperationException("Tu usuario no tiene caja asignada.");
    private int UsuarioId() => sesion.UsuarioActual?.Id ?? throw new InvalidOperationException("No hay sesión iniciada.");
}
