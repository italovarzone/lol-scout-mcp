using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LolScout.MCP.Riot;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LolScout.MCP.Tests;

public sealed class McpServidorTests : IDisposable
{
    private readonly FakeRiot _riot = new();
    private readonly WebApplicationFactory<Program> _app;

    public McpServidorTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Riot:ApiKey", "RGAPI-teste");
            b.UseSetting("Riot:RiotIdPadrao", "Eu#BR1");
            b.UseSetting("Server:AccessToken", "tok");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient<RiotApiClient>().ConfigurePrimaryHttpMessageHandler(() => _riot);
                s.AddHttpClient<DataDragon>().ConfigurePrimaryHttpMessageHandler(() => new FakeDataDragon());
            });
        });
    }

    public void Dispose() => _app.Dispose();

    private async Task<JsonElement> Rpc(string metodo, object? parametros = null, string? token = "tok")
    {
        HttpClient http = _app.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = metodo, @params = parametros }), Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        string corpo = await resp.Content.ReadAsStringAsync();
        string json = corpo.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l[5..].Trim()).LastOrDefault() ?? corpo;
        return JsonDocument.Parse(json).RootElement.GetProperty("result");
    }

    private async Task<JsonElement> Chamar(string ferramenta, object argumentos)
    {
        JsonElement r = await Rpc("tools/call", new { name = ferramenta, arguments = argumentos });
        string texto = r.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.False(r.TryGetProperty("isError", out var e) && e.GetBoolean(), texto);
        return JsonDocument.Parse(texto).RootElement;
    }

    [Fact]
    public async Task Sem_token_recebe_401()
    {
        HttpResponseMessage r = await _app.CreateClient().PostAsync("/mcp?token=errado", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Token_na_url_funciona_e_lista_as_ferramentas()
    {
        HttpClient http = _app.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/mcp?token=tok")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        string corpo = await (await http.SendAsync(req)).Content.ReadAsStringAsync();

        foreach (string nome in new[] { "scout_partida_ao_vivo", "scout_jogadores", "elo_jogador", "maestrias_top", "historico_partidas",
                     "partida_ao_vivo", "sequencia_e_forma", "desempenho_com_campeao", "clash_jogador", "desafios_jogador", "analise_coaching" })
            Assert.Contains($"\"{nome}\"", corpo);
    }

    [Fact]
    public async Task Scout_ao_vivo_traz_os_10_com_elo_sequencia_campeao_e_sinais()
    {
        JsonElement r = await Chamar("scout_partida_ao_vivo", new { });

        var jogadores = r.GetProperty("times").EnumerateArray().SelectMany(t => t.GetProperty("jogadores").EnumerateArray()).ToList();
        Assert.Equal(10, jogadores.Count);
        Assert.Equal("Ranqueada Solo/Duo", r.GetProperty("fila").GetString());

        JsonElement eu = jogadores.Single(j => j.GetProperty("riotId").GetString() == "Jogador0#BR1");
        Assert.Equal("Garen", eu.GetProperty("campeao").GetString());
        Assert.Equal("Ouro II 50 PDL", eu.GetProperty("eloSolo").GetString());
        Assert.Equal("Flash + Incendiar", eu.GetProperty("feiticos").GetString());
        Assert.StartsWith("Conquistador (Precisão + Determinação)", eu.GetProperty("runas").GetString());
        Assert.Equal(5, eu.GetProperty("forma").GetProperty("partidas").GetInt32());
        Assert.Equal(150_000, eu.GetProperty("noCampeao").GetProperty("maestria").GetProperty("pontos").GetInt32());
        Assert.Equal(5, eu.GetProperty("noCampeao").GetProperty("nasUltimasPartidas").GetProperty("partidas").GetInt32());

        JsonElement tiltado = jogadores.Single(j => j.GetProperty("riotId").GetString() == "Jogador5#BR1");
        Assert.Equal("4 derrotas seguidas", tiltado.GetProperty("forma").GetProperty("sequenciaAtual").GetString());
        Assert.Contains(tiltado.GetProperty("sinais").EnumerateArray(), s => s.GetProperty("rotulo").GetString() == "tilt?");

        JsonElement novato = jogadores.Single(j => j.GetProperty("riotId").GetString() == "Jogador3#BR1");
        Assert.Contains(novato.GetProperty("sinais").EnumerateArray(), s => s.GetProperty("rotulo").GetString() == "primeira vez?");

        JsonElement duo = Assert.Single(r.GetProperty("duosProvaveis").EnumerateArray());
        Assert.Equal("Jogador0#BR1", duo.GetProperty("jogadorA").GetString());
        Assert.Equal("Jogador1#BR1", duo.GetProperty("jogadorB").GetString());

        Assert.Equal(["Darius"], r.GetProperty("times")[0].GetProperty("bans").EnumerateArray().Select(b => b.GetString()));
        Assert.StartsWith("Ouro II", r.GetProperty("times")[0].GetProperty("eloMedioSolo").GetString());
    }

    [Fact]
    public async Task Segundo_scout_usa_cache()
    {
        await Chamar("scout_partida_ao_vivo", new { });
        int antes = _riot.Requisicoes;
        await Chamar("scout_partida_ao_vivo", new { });
        Assert.True(_riot.Requisicoes - antes <= 1, $"fez {_riot.Requisicoes - antes} requisições no segundo scout");
    }

    [Fact]
    public async Task Riot_id_inexistente_vira_erro_amigavel()
    {
        JsonElement r = await Rpc("tools/call", new { name = "elo_jogador", arguments = new { riotId = "Ninguem" } });
        Assert.True(r.GetProperty("isError").GetBoolean());
        Assert.Contains("#BR1", r.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Riot_txt_responde_o_codigo_sem_token()
    {
        string corpo = await _app.CreateClient().GetStringAsync("/riot.txt");
        Assert.Equal("6ba0fd9f-e436-4ca7-aaf5-cb236f66ad2e", corpo);
    }

    [Fact]
    public async Task Pagina_inicial_em_ingles_com_aviso_legal()
    {
        HttpResponseMessage r = await _app.CreateClient().GetAsync("/");
        Assert.Equal("text/html", r.Content.Headers.ContentType?.MediaType);
        string html = await r.Content.ReadAsStringAsync();
        Assert.Contains("LoL Scout MCP isn't endorsed by Riot Games", html);
        Assert.Contains("spectator-v5", html);
    }

    [Fact]
    public async Task Health_responde_sem_token()
    {
        HttpResponseMessage r = await _app.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
