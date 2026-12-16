using LolScout.MCP.Analysis;
using LolScout.MCP.Configuration;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.Configure<RiotOptions>(builder.Configuration.GetSection(RiotOptions.SectionName));
builder.Services.Configure<ScoutOptions>(builder.Configuration.GetSection(ScoutOptions.SectionName));
builder.Services.Configure<ServerOptions>(builder.Configuration.GetSection(ServerOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache(o => o.SizeLimit = 50_000);
builder.Services.AddSingleton<CacheAssincrono>();

builder.Services.AddHttpClient<RiotApiClient>((sp, http) =>
{
    http.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<RiotOptions>>().Value.TimeoutSegundos);
    http.DefaultRequestHeaders.UserAgent.ParseAdd("lol-scout-mcp/1.0");
});
builder.Services.AddHttpClient<DataDragon>(http => http.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddTransient<LolService>();
builder.Services.AddTransient<ScoutService>();

builder.Services
    .AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "lol-scout-mcp", Version = "1.0.0" };
        o.ServerInstructions = """
            Servidor de scout de League of Legends com dados oficiais da API da Riot (região padrão: BR).

            Print da tela de carregamento (ou "faz o scout da minha partida"):
            1. Chame scout_partida_ao_vivo sem riotId (usa o Riot ID do dono do conector) ou com o Riot ID
               de qualquer jogador visível no print. Ele devolve os 10 jogadores com o Riot ID completo,
               então não precisa adivinhar #tag lendo o print. Use o print só para conferir.
            2. Se a partida não for encontrada (ainda carregando ou o dono não está nela), leia os nomes e
               campeões do print e chame scout_jogadores. Nomes sem #tag usam #BR1 e podem falhar.
            3. Responda por rota/time, curto: elo, sequência atual, experiência no campeão e os sinais.
               Os sinais (tilt?, smurf?, primeira vez?, main/OTP, duo) são indícios, não certezas: diga assim.

            A chave da Riot permite ~100 requisições a cada 2 minutos. Um scout completo usa ~90 na primeira
            vez; depois fica em cache. Se vier aviso de limite, explique e sugira repetir em 1-2 minutos.
            Para aprofundar em alguém, use desempenho_com_campeao, sequencia_e_forma, detectar_duo,
            historico_partidas e analise_coaching.
            """;
    })
    .WithHttpTransport(o => o.Stateless = true)
    .WithToolsFromAssembly();

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

var opt = app.Services.GetRequiredService<IOptions<RiotOptions>>().Value;
if (string.IsNullOrWhiteSpace(opt.ApiKey))
    app.Logger.LogWarning("Riot__ApiKey não configurada: as ferramentas vão responder com erro até configurar.");
if (string.IsNullOrWhiteSpace(app.Services.GetRequiredService<IOptions<ServerOptions>>().Value.AccessToken))
    app.Logger.LogWarning("Server__AccessToken vazio: o endpoint /mcp está ABERTO. Configure um token antes de expor na internet.");

app.UseForwardedHeaders();
app.UseMiddleware<TokenDeAcessoMiddleware>();

// Alguns clientes fazem um GET /mcp (SSE) antes do "initialize"; no modo stateless isso daria erro.
app.Use(async (ctx, next) =>
{
    if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/mcp"))
    {
        ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
        ctx.Response.Headers.Allow = "POST";
        return;
    }
    await next(ctx);
});

// Verificação de propriedade do portal da Riot (público, sem token).
app.MapGet("/riot.txt", (IOptions<RiotOptions> o) =>
    string.IsNullOrWhiteSpace(o.Value.CodigoVerificacao) ? Results.NotFound() : Results.Text(o.Value.CodigoVerificacao.Trim()));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
// Página pública que explica o produto (usada na análise do pedido de chave da Riot).
string paginaInicial;
using (var stream = typeof(Program).Assembly.GetManifestResourceStream("Pagina.index.html")!)
using (var leitor = new StreamReader(stream))
    paginaInicial = leitor.ReadToEnd();
app.MapGet("/", () => Results.Content(paginaInicial, "text/html; charset=utf-8"));
app.MapMcp("/mcp");

await app.RunAsync();

public partial class Program;
