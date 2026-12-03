using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MesaPartesEsSalud;

public enum Estado { Recibido, Derivado, Atendido, Archivado }
public enum TipoTramite { Subsidio, Reclamo, HistoriaClinica }

public class Asegurado
{
    private readonly string nombreCompleto;
    private readonly string dniEnmascarado;
    private readonly string dniHash;

    public Asegurado(string dniPlano, string nombre)
    {
        if (!ValidarDni(dniPlano)) throw new ArgumentException("El DNI debe tener 8 dígitos.");
        if (string.IsNullOrWhiteSpace(nombre)) throw new ArgumentException("El nombre no puede estar vacío.");
        nombreCompleto = nombre.Trim();
        dniEnmascarado = "****" + dniPlano.Substring(4, 4);
        dniHash = GenerarHuella(dniPlano);
    }

    private Asegurado(string nombre, string enmascarado, string hash) { nombreCompleto = nombre; dniEnmascarado = enmascarado; dniHash = hash; }
    public string NombreCompleto => nombreCompleto;
    public string DniEnmascarado => dniEnmascarado;
    internal string DniHash => dniHash;
    internal static Asegurado Restaurar(string n, string e, string h) => new Asegurado(n, e, h);
    public static bool ValidarDni(string? dni) => dni is not null && dni.Length == 8 && dni.All(char.IsAsciiDigit);
    public bool CoincideConDni(string? dni) => dni is not null && ValidarDni(dni) && GenerarHuella(dni) == dniHash;
    private static string GenerarHuella(string dni) => Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes("clave"), Encoding.UTF8.GetBytes(dni)));
}

public class MovimientoHistorial
{
    public Estado Estado { get; } public DateTime Fecha { get; } public string Responsable { get; } public string Observacion { get; }
    public MovimientoHistorial(Estado e, DateTime f, string r, string o) { Estado = e; Fecha = f; Responsable = r; Observacion = o; }
}

public abstract class Expediente
{
    private readonly List<MovimientoHistorial> historial = new();
    public string Codigo { get; } public Asegurado Asegurado { get; } public DateTime FechaRegistro { get; private set; } public Estado EstadoActual { get; private set; }
    public IReadOnlyList<MovimientoHistorial> Historial => historial.AsReadOnly();
    public abstract int PlazoDias { get; } public abstract TipoTramite Tipo { get; } public abstract string Detalle { get; }
    public bool EstaPendiente => EstadoActual == Estado.Recibido || EstadoActual == Estado.Derivado;

    protected Expediente(string codigo, Asegurado asegurado, DateTime fecha)
    {
        Codigo = codigo; Asegurado = asegurado; FechaRegistro = fecha; EstadoActual = Estado.Recibido;
        historial.Add(new MovimientoHistorial(Estado.Recibido, fecha, "Mesa de Partes", "Registrado."));
    }

    public DateTime FechaLimite() => FechaRegistro.AddDays(PlazoDias);

    public void CambiarEstado(Estado nuevo, string resp, DateTime fecha, string obs = "")
    {
        if (EstadoActual == Estado.Archivado) throw new InvalidOperationException("Ya está archivado.");
        if ((int)nuevo != (int)EstadoActual + 1) throw new InvalidOperationException("Salto de estado no permitido.");
        EstadoActual = nuevo; historial.Add(new MovimientoHistorial(nuevo, fecha, resp, obs));
    }

    public bool EstaVencido(DateTime hoy) => EstaPendiente && hoy > FechaLimite();
    public int? DiasDeAtencion() { var a = historial.FirstOrDefault(m => m.Estado == Estado.Atendido); return a is null ? null : (int)(a.Fecha - FechaRegistro).TotalDays; }
    internal void Restaurar(DateTime f, Estado e, IEnumerable<MovimientoHistorial> m) { FechaRegistro = f; EstadoActual = e; historial.Clear(); historial.AddRange(m); }
}

public class ExpedienteSubsidio : Expediente
{
    public int DiasIncapacidad { get; } public override int PlazoDias => 15; public override TipoTramite Tipo => TipoTramite.Subsidio; public override string Detalle => DiasIncapacidad.ToString();
    public ExpedienteSubsidio(string c, Asegurado a, DateTime f, int d) : base(c, a, f) { DiasIncapacidad = d; }
}
public class ExpedienteReclamo : Expediente
{
    public string Motivo { get; } public override int PlazoDias => 10; public override TipoTramite Tipo => TipoTramite.Reclamo; public override string Detalle => Motivo;
    public ExpedienteReclamo(string c, Asegurado a, DateTime f, string m) : base(c, a, f) { Motivo = m; }
}
public class ExpedienteHistoriaClinica : Expediente
{
    public string NroHistoria { get; } public override int PlazoDias => 5; public override TipoTramite Tipo => TipoTramite.HistoriaClinica; public override string Detalle => NroHistoria;
    public ExpedienteHistoriaClinica(string c, Asegurado a, DateTime f, string n) : base(c, a, f) { NroHistoria = n; }
}

public class PlazoVencidoEventArgs : EventArgs { public Expediente Expediente { get; } public int DiasDeRetraso { get; } public PlazoVencidoEventArgs(Expediente e, int d) { Expediente = e; DiasDeRetraso = d; } }

public interface IGestionTramite
{
    Expediente RegistrarExpediente(TipoTramite tipo, string dni, string nombre, string detalle, DateTime fecha);
    Expediente? BuscarPorCodigo(string codigo);
    List<Expediente> VerificarVencimientos(DateTime hoy);
}

public static class ExpedienteFactory
{
    public static Expediente Crear(TipoTramite tipo, string codigo, Asegurado asegurado, DateTime fecha, string detalle)
    {
        return tipo switch
        {
            TipoTramite.Subsidio => new ExpedienteSubsidio(codigo, asegurado, fecha, int.Parse(detalle)),
            TipoTramite.Reclamo => new ExpedienteReclamo(codigo, asegurado, fecha, detalle),
            TipoTramite.HistoriaClinica => new ExpedienteHistoriaClinica(codigo, asegurado, fecha, detalle),
            _ => throw new ArgumentException("Tipo de trámite no válido.")
        };
    }
}


public sealed class GestorMesaPartes : IGestionTramite
{
    private static readonly Lazy<GestorMesaPartes> instancia = new(() => new GestorMesaPartes());
    public static GestorMesaPartes Instancia => instancia.Value;
    private readonly List<Expediente> expedientes = new(); private int correlativo = 1;
    public event EventHandler<PlazoVencidoEventArgs>? AlertaPlazoVencido;
    private GestorMesaPartes() { }

    public Expediente RegistrarExpediente(TipoTramite tipo, string dni, string nombre, string detalle, DateTime fecha)
    {
        string codigo = $"ESS-{correlativo:D3}";
        Expediente nuevo = ExpedienteFactory.Crear(tipo, codigo, new Asegurado(dni, nombre), fecha, detalle);
        expedientes.Add(nuevo);
        correlativo++;
        return nuevo;
    }

   
    public Expediente? BuscarPorCodigo(string codigo) => expedientes.FirstOrDefault(e => e.Codigo.Equals(codigo, StringComparison.OrdinalIgnoreCase));
    public void Derivar(string c, string r, DateTime f) => BuscarPorCodigo(c)?.CambiarEstado(Estado.Derivado, r, f, "Derivado.");
    public void Atender(string c, string r, DateTime f) => BuscarPorCodigo(c)?.CambiarEstado(Estado.Atendido, r, f, "Atendido.");
    public void Archivar(string c, string r, DateTime f) => BuscarPorCodigo(c)?.CambiarEstado(Estado.Archivado, r, f, "Archivado.");
    
    public List<Expediente> VerificarVencimientos(DateTime hoy)
    {
        var v = expedientes.Where(e => e.EstaVencido(hoy)).ToList();
        foreach (var e in v) AlertaPlazoVencido?.Invoke(this, new PlazoVencidoEventArgs(e, (int)(hoy - e.FechaLimite()).TotalDays));
        return v;
    }
    public IReadOnlyList<Expediente> ObtenerTodos() => expedientes.AsReadOnly();
    public void Reiniciar() { expedientes.Clear(); correlativo = 1; AlertaPlazoVencido = null; }
}

public static class ReporteExpedientes
{
    public static List<Expediente> Pendientes(IEnumerable<Expediente> lista) => lista.Where(e => e.EstaPendiente).ToList();
    
    public static List<Expediente> Vencidos(IEnumerable<Expediente> lista, DateTime hoy) => lista.Where(e => e.EstaVencido(hoy)).ToList();
    
    public static Dictionary<Estado, int> ConteoPorEstado(IEnumerable<Expediente> lista) => lista.GroupBy(e => e.EstadoActual).ToDictionary(g => g.Key, g => g.Count());
    
    public static Dictionary<TipoTramite, int> ConteoPorTipo(IEnumerable<Expediente> lista) => lista.GroupBy(e => e.Tipo).ToDictionary(g => g.Key, g => g.Count());
    
    public static double PromedioDiasAtencion(IEnumerable<Expediente> lista)
    {
        var dias = lista.Select(e => e.DiasDeAtencion()).Where(d => d.HasValue).Select(d => d.GetValueOrDefault()).ToList();
        if (dias.Count == 0) return 0;
        int total = dias.Aggregate(0, (suma, d) => suma + d);
        return (double)total / dias.Count;
    }
}