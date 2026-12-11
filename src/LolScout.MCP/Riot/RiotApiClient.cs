using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using LolScout.MCP.Configuration;
using LolScout.MCP.Infra;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace LolScout.MCP.Riot;

/// <summary>
/// Cliente HTTP da API da Riot: aplica o limite de requisições por host, repete em 429/5xx,
/// guarda as respostas em cache e traduz os erros para mensagens que a IA consegue repassar.
/// </summary>
public sealed class RiotApiClient(
    HttpClient http,
    CacheAssincrono cache,
    IOptions<RiotOptions> options,
    ILogger<RiotApiClient> logger)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Um limitador por host de roteamento (br1, americas...), compartilhado entre requisições.
    private static readonly ConcurrentDictionary<string, RiotRateLimiter> Limitadores = new();

    private readonly RiotOptions _opt = options.Value;

    public string PlataformaPadrao => _opt.Plataforma;

    public static class Ttl
    {
        public static readonly TimeSpan Conta = TimeSpan.FromHours(6);
        public static readonly TimeSpan Invocador = TimeSpan.FromMinutes(30);
        public static readonly TimeSpan Elo = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan Maestria = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan ListaPartidas = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan Partida = TimeSpan.FromHours(24); // partida terminada não muda
        public static readonly TimeSpan AoVivo = TimeSpan.FromSeconds(20);
        public static readonly TimeSpan Liga = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan Estatico = TimeSpan.FromHours(6);
    }

    public Task<T?> GetPlataformaAsync<T>(string plataforma, string caminho, TimeSpan ttl, CancellationToken ct) =>
        GetAsync<T>(plataforma, caminho, ttl, ct);

    public Task<T?> GetRegionalAsync<T>(string regiao, string caminho, TimeSpan ttl, CancellationToken ct) =>
        GetAsync<T>(regiao, caminho, ttl, ct);

    /// <summary>GET em https://{host}.api.riotgames.com{caminho}. 404 devolve null.</summary>
    public Task<T?> GetAsync<T>(string host, string caminho, TimeSpan ttl, CancellationToken ct) =>
        cache.ObterAsync($"riot:{host}:{caminho}", ttl, () => BuscarAsync<T>(host, caminho, ct));

    /// <summary>Espera atual (em segundos) até a próxima vaga no host, para diagnóstico.</summary>
    public static double EsperaAtualSegundos(string host) =>
        Limitadores.TryGetValue(host, out RiotRateLimiter? l) ? l.EsperaAtual().TotalSeconds : 0;

    private async Task<T?> BuscarAsync<T>(string host, string caminho, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opt.ApiKey))
            throw new McpException("A chave da API da Riot não está configurada no servidor (variável Riot__ApiKey).");

        RiotRateLimiter limitador = Limitadores.GetOrAdd(host, _ => new RiotRateLimiter(_opt.RateLimits));
        var esperaMaxima = TimeSpan.FromSeconds(_opt.EsperaMaximaSegundos);
        string url = $"https://{host}.api.riotgames.com{caminho}";

        for (int tentativa = 1; ; tentativa++)
        {
            try
            {
                await limitador.AguardarVagaAsync(esperaMaxima, ct);
            }
            catch (LimiteRiotException ex)
            {
                throw new McpException(
                    $"{ex.Message} Chaves de desenvolvedor/pessoais permitem só 100 requisições a cada 2 minutos. " +
                    "Tente de novo em instantes ou peça menos partidas.", ex);
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("X-Riot-Token", _opt.ApiKey);

            HttpResponseMessage resp;
            try
            {
                resp = await http.SendAsync(req, ct);
            }
            catch (HttpRequestException ex) when (tentativa < 3)
            {
                logger.LogWarning(ex, "Falha de rede em {Url}, tentativa {Tentativa}", caminho, tentativa);
                await Task.Delay(TimeSpan.FromMilliseconds(400 * tentativa), ct);
                continue;
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new McpException("A API da Riot demorou demais para responder. Tente de novo.", ex);
            }

            using (resp)
            {
                if (resp.Headers.TryGetValues("X-App-Rate-Limit", out var limites))
                    limitador.Atualizar(limites.FirstOrDefault());

                switch (resp.StatusCode)
                {
                    case HttpStatusCode.OK:
                        await using (Stream s = await resp.Content.ReadAsStreamAsync(ct))
                            return await JsonSerializer.DeserializeAsync<T>(s, Json, ct);

                    case HttpStatusCode.NotFound:
                        return default;

                    case HttpStatusCode.Unauthorized:
                    case HttpStatusCode.Forbidden:
                        throw new McpException(
                            "A Riot recusou a chave da API (401/403). Chaves de desenvolvedor expiram a cada 24 horas: " +
                            "gere outra em developer.riotgames.com e atualize Riot__ApiKey no servidor. " +
                            "Se a chave é válida, este endpoint pode não estar liberado para ela.");

                    case HttpStatusCode.TooManyRequests when tentativa < 3:
                    {
                        TimeSpan espera = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                        if (espera > esperaMaxima)
                            throw new McpException($"Limite da Riot atingido; libera em {espera.TotalSeconds:0}s. Tente de novo depois.");
                        logger.LogWarning("429 em {Url}; aguardando {Espera}s", caminho, espera.TotalSeconds);
                        await Task.Delay(espera, ct);
                        continue;
                    }

                    case >= HttpStatusCode.InternalServerError when tentativa < 3:
                        await Task.Delay(TimeSpan.FromMilliseconds(500 * tentativa), ct);
                        continue;

                    default:
                        string corpo = await resp.Content.ReadAsStringAsync(ct);
                        logger.LogWarning("Riot {Status} em {Url}: {Corpo}", (int)resp.StatusCode, caminho, corpo);
                        throw new McpException($"A API da Riot respondeu {(int)resp.StatusCode} para {caminho}.");
                }
            }
        }
    }
}
