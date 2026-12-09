using ASO_ADMINIS.Desktop.Models;

namespace ASO_ADMINIS.Desktop.Services;

/// <summary>Calendario operativo de cada caja. Las escrituras se hacen con el candado de documentos.</summary>
public sealed class JornadasCaja(
    ICrudDataSource<JornadaCaja, int> jornadas,
    ITurnoDataSource turnos,
    Func<DateTime>? ahora = null)
{
    internal DateTime Ahora => (ahora ?? (() => DateTime.Now))();

    internal JornadaCaja? DelDia(int cajaId, DateTime dia) =>
        jornadas.GetAll().SingleOrDefault(j => j.CajaId == cajaId && j.Dia == dia.Date);

    public JornadaCaja? EnCurso(int cajaId)
    {
        var hoy = Ahora.Date;
        var diaTurno = turnos.AbiertoDe(cajaId)?.Apertura.Date;
        var registrada = jornadas.GetAll().Where(j => j.CajaId == cajaId && j.Estado != EstadoJornadaCaja.Cerrada)
            .OrderBy(j => j.Dia).FirstOrDefault();
        if (diaTurno is { } dia && (registrada is null || dia < registrada.Dia))
            return new JornadaCaja { CajaId = cajaId, Dia = dia };
        return registrada ?? DelDia(cajaId, hoy);
    }

    public string? Impedimento(Caja caja)
    {
        var jornada = EnCurso(caja.Id);
        if (jornada is null)
            return null;
        if (jornada.Estado == EstadoJornadaCaja.Cerrada)
            return $"La jornada de {caja.Codigo} ya fue cerrada para hoy.";
        if (jornada.Dia < Ahora.Date || jornada.Estado != EstadoJornadaCaja.Abierta)
            return $"La caja {caja.Codigo} tiene un cierre pendiente del {jornada.Dia:dd/MM/yyyy}. Resuélvelo en Ventas · Cierre del día.";
        return null;
    }

    internal JornadaCaja RegistrarDia(int cajaId, DateTime dia) =>
        DelDia(cajaId, dia) ?? jornadas.Add(new JornadaCaja { CajaId = cajaId, Dia = dia.Date });

    internal void Guardar(JornadaCaja jornada) => jornadas.Update(jornada);
}
