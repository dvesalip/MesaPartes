using System.Text.Json.Serialization;
using System.Threading.Channels;
using MesaPartesEsSalud;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(opt => opt.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.WebHost.UseUrls("http://localhost:5080"); // Aquí se abrirá la web

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var gestor = GestorMesaPartes.Instancia;
var canal = Channel.CreateUnbounded<PlazoVencidoEventArgs>();
var alertados = new HashSet<string>();

gestor.AlertaPlazoVencido += (_, e) => { if (alertados.Add(e.Expediente.Codigo)) canal.Writer.TryWrite(e); };

app.MapGet("/api/expedientes", () => Results.Ok(gestor.ObtenerTodos().Select(Mapper.ToResponse)));
app.MapPost("/api/expedientes", (RegistrarRequest r) => {
    try { var e = gestor.RegistrarExpediente(r.Tipo, r.Dni, r.Nombre, r.Detalle, r.Fecha ?? DateTime.Now); return Results.Ok(Mapper.ToResponse(e)); }
    catch (Exception ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPost("/api/expedientes/{c}/derivar", (string c, TransicionRequest r) => { gestor.Derivar(c, r.Responsable, r.Fecha ?? DateTime.Now); return Results.Ok(); });
app.MapPost("/api/expedientes/{c}/atender", (string c, TransicionRequest r) => { gestor.Atender(c, r.Responsable, r.Fecha ?? DateTime.Now); return Results.Ok(); });
app.MapPost("/api/expedientes/{c}/archivar", (string c, TransicionRequest r) => { gestor.Archivar(c, r.Responsable, r.Fecha ?? DateTime.Now); return Results.Ok(); });
app.MapPost("/api/vencimientos", () => {
    alertados.Clear(); // Limpiamos la memoria para que la alerta salte siempre en la demo
    var fechaFutura = DateTime.Now.AddDays(30);
    var vencidos = gestor.VerificarVencimientos(fechaFutura);
    return Results.Ok(new { vencidos = vencidos.Select(Mapper.ToResponse) });
});
app.MapPost("/api/reiniciar", () => { gestor.Reiniciar(); alertados.Clear(); return Results.Ok(); });

app.MapGet("/api/alertas", async (HttpContext ctx) => {
    ctx.Response.Headers.ContentType = "text/event-stream";
    await foreach (var a in canal.Reader.ReadAllAsync(ctx.RequestAborted)) {
        await ctx.Response.WriteAsync($"data: {{\"codigo\":\"{a.Expediente.Codigo}\",\"dias\":{a.DiasDeRetraso}}}\n\n");
        await ctx.Response.Body.FlushAsync();
    }
});
app.MapGet("/api/reportes", () => {
    var todos = gestor.ObtenerTodos();
    return Results.Ok(new {
        total = todos.Count,
        pendientes = ReporteExpedientes.Pendientes(todos).Count,
        porEstado = ReporteExpedientes.ConteoPorEstado(todos).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        porTipo = ReporteExpedientes.ConteoPorTipo(todos).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        promedioDiasAtencion = Math.Round(ReporteExpedientes.PromedioDiasAtencion(todos), 2)
    });
});
app.Run();