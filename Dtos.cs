namespace MesaPartesEsSalud;

public record RegistrarRequest(TipoTramite Tipo, string Dni, string Nombre, string Detalle, DateTime? Fecha = null);
public record TransicionRequest(string Responsable, DateTime? Fecha = null);

public record MovimientoResponse(Estado Estado, DateTime Fecha, string Responsable, string Observacion);
public record ExpedienteResponse(string Codigo, TipoTramite Tipo, string Detalle, DateTime FechaRegistro, Estado EstadoActual, string AseguradoNombre, string DniEnmascarado, int PlazoDias, DateTime FechaLimite, List<MovimientoResponse> Historial);

public static class Mapper
{
    public static ExpedienteResponse ToResponse(Expediente e) => new(
        e.Codigo, e.Tipo, e.Detalle, e.FechaRegistro, e.EstadoActual, e.Asegurado.NombreCompleto, e.Asegurado.DniEnmascarado, e.PlazoDias, e.FechaLimite(),
        e.Historial.Select(m => new MovimientoResponse(m.Estado, m.Fecha, m.Responsable, m.Observacion)).ToList());
}