using System.ComponentModel;
using System.Text.Json;
using LolScout.MCP.Configuration;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class GeralTools
{
    [McpServerTool(Name = "desafios_jogador", ReadOnly = true, Idempotent = true)]
    [Description("Desafios (challenges) do jogador: pontos totais e nível, pontos por categoria e os desafios em que ele está entre os melhores (menor percentil).")]
    public static async Task<string> DesafiosJogador(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Quantos desafios de destaque mostrar (1-30)")] int quantidade = 10,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var tDados = lol.DesafiosJogadorAsync(j, ct);
        var tConfig = lol.DesafiosConfigAsync(j.Plataforma, ct);
        await Task.WhenAll(tDados, tConfig);
        JsonElement dados = tDados.Result ?? throw new McpException("Sem dados de desafios para esse jogador.");

        var nomes = new Dictionary<long, string>();
        if (tConfig.Result is { ValueKind: JsonValueKind.Array } cfg)
        {
            foreach (JsonElement c in cfg.EnumerateArray())
            {
                if (!c.TryGetProperty("id", out var id) || !c.TryGetProperty("localizedNames", out var ln)) continue;
                JsonElement loc = ln.TryGetProperty("pt_BR", out var pt) ? pt : ln.TryGetProperty("en_US", out var en) ? en : default;
                if (loc.ValueKind == JsonValueKind.Object && loc.TryGetProperty("name", out var n))
                    nomes[id.GetInt64()] = n.GetString() + (loc.TryGetProperty("description", out var d) ? $" — {d.GetString()}" : "");
            }
        }

        object? Pontos(JsonElement e) => e.ValueKind != JsonValueKind.Object ? null : new
        {
            nivel = e.TryGetProperty("level", out var l) ? l.GetString() : null,
            atual = e.TryGetProperty("current", out var c) ? c.GetDouble() : 0,
            maximo = e.TryGetProperty("max", out var m) ? m.GetDouble() : 0,
            percentil = e.TryGetProperty("percentile", out var p) ? Math.Round(p.GetDouble() * 100, 2) : (double?)null,
        };

        var destaques = dados.TryGetProperty("challenges", out var ch) && ch.ValueKind == JsonValueKind.Array
            ? ch.EnumerateArray()
                .Where(c => c.TryGetProperty("percentile", out _) && c.TryGetProperty("level", out var lv) && lv.GetString() is not ("NONE" or "IRON"))
                .OrderBy(c => c.GetProperty("percentile").GetDouble())
                .Take(Math.Clamp(quantidade, 1, 30))
                .Select(c => new
                {
                    desafio = nomes.GetValueOrDefault(c.GetProperty("challengeId").GetInt64(), $"#{c.GetProperty("challengeId").GetInt64()}"),
                    nivel = c.GetProperty("level").GetString(),
                    valor = c.TryGetProperty("value", out var v) ? v.GetDouble() : 0,
                    topPercentual = Math.Round(c.GetProperty("percentile").GetDouble() * 100, 2),
                }).ToList<object>()
            : [];

        return Saida.Json(new
        {
            j.RiotId,
            total = dados.TryGetProperty("totalPoints", out var tp) ? Pontos(tp) : null,
            categorias = dados.TryGetProperty("categoryPoints", out var cp) && cp.ValueKind == JsonValueKind.Object
                ? cp.EnumerateObject().ToDictionary(p => p.Name, p => Pontos(p.Value)) : null,
            destaques,
        });
    }

    [McpServerTool(Name = "status_servidor", ReadOnly = true, Idempotent = true)]
    [Description("Status do servidor do LoL na região: manutenções e incidentes em andamento.")]
    public static async Task<string> StatusServidor(
        LolService lol,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        PlatformDataDto s = await lol.StatusAsync(lol.Plataforma(regiao), ct) ?? throw new McpException("Status indisponível.");
        static string? T(List<ContentDto>? l) => l?.FirstOrDefault(c => c.Locale == "pt_BR")?.Content ?? l?.FirstOrDefault()?.Content;
        object Item(StatusDto x) => new
        {
            titulo = T(x.Titles), severidade = x.IncidentSeverity, situacao = x.MaintenanceStatus,
            atualizacao = T(x.Updates?.OrderByDescending(u => u.UpdatedAt).FirstOrDefault()?.Translations),
            plataformas = x.Platforms, criadoEm = x.CreatedAt,
        };
        return Saida.Json(new
        {
            servidor = s.Name,
            manutencoes = s.Maintenances?.Select(Item),
            incidentes = s.Incidents?.Select(Item),
            tudoOk = (s.Maintenances?.Count ?? 0) + (s.Incidents?.Count ?? 0) == 0,
        });
    }

    [McpServerTool(Name = "rotacao_gratuita", ReadOnly = true, Idempotent = true)]
    [Description("Rotação de campeões gratuitos da semana (e a rotação para contas novas).")]
    public static async Task<string> RotacaoGratuita(
        LolService lol, DataDragon dd,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        ChampionInfoDto r = await lol.RotacaoAsync(lol.Plataforma(regiao), ct) ?? throw new McpException("Rotação indisponível.");
        var est = await dd.ObterAsync(ct);
        return Saida.Json(new
        {
            gratuitos = r.FreeChampionIds.Select(id => Analysis.ScoutService.Nome(est, id)).Order(),
            paraContasNovas = r.FreeChampionIdsForNewPlayers.Select(id => Analysis.ScoutService.Nome(est, id)).Order(),
            contasNovasAteNivel = r.MaxNewPlayerLevel,
        });
    }

    [McpServerTool(Name = "info_campeao", ReadOnly = true, Idempotent = true)]
    [Description("Ficha do campeão (Data Dragon, patch atual): título, classes, atributos base, passiva e habilidades com recargas, e as dicas oficiais para jogar COM e CONTRA ele.")]
    public static async Task<string> InfoCampeao(
        DataDragon dd,
        [Description("Nome do campeão")] string campeao,
        CancellationToken ct = default)
    {
        DataDragon.Campeao c = await dd.AcharCampeaoAsync(campeao, ct) ?? throw new McpException($"Campeão '{campeao}' não encontrado.");
        JsonElement d = await dd.DetalhesCampeaoAsync(c.Chave, ct) ?? throw new McpException("Data Dragon indisponível agora.");
        string[] teclas = ["Q", "W", "E", "R"];
        var est = await dd.ObterAsync(ct);

        return Saida.Json(new
        {
            nome = c.Nome,
            titulo = c.Titulo,
            classes = c.Tags,
            patch = est.Versao,
            recurso = d.TryGetProperty("partype", out var pt) ? pt.GetString() : null,
            atributos = d.GetProperty("stats").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble()),
            passiva = new { nome = d.GetProperty("passive").GetProperty("name").GetString(), descricao = LimparHtml(d.GetProperty("passive").GetProperty("description").GetString()) },
            habilidades = d.GetProperty("spells").EnumerateArray().Select((s, i) => new
            {
                tecla = teclas[Math.Min(i, 3)],
                nome = s.GetProperty("name").GetString(),
                recarga = s.GetProperty("cooldownBurn").GetString(),
                custo = s.GetProperty("costBurn").GetString(),
                alcance = s.GetProperty("rangeBurn").GetString(),
                descricao = LimparHtml(s.GetProperty("description").GetString()),
            }),
            dicasJogandoCom = d.TryGetProperty("allytips", out var a) ? a.EnumerateArray().Select(x => x.GetString()) : null,
            dicasJogandoContra = d.TryGetProperty("enemytips", out var e) ? e.EnumerateArray().Select(x => x.GetString()) : null,
        });
    }

    [McpServerTool(Name = "status_conector", ReadOnly = true, Idempotent = true)]
    [Description("Diagnóstico deste servidor MCP: região padrão, Riot ID padrão, limites de requisição em uso, se a chave da Riot está configurada e se o Data Dragon respondeu. Use quando algo falhar.")]
    public static async Task<string> StatusConector(
        IOptions<RiotOptions> riot, IOptions<ScoutOptions> scout, DataDragon dd, CancellationToken ct = default)
    {
        var est = await dd.ObterAsync(ct);
        RiotOptions o = riot.Value;
        return Saida.Json(new
        {
            chaveRiotConfigurada = !string.IsNullOrWhiteSpace(o.ApiKey),
            chaveTipo = o.ApiKey.StartsWith("RGAPI-", StringComparison.Ordinal) ? "RGAPI" : "desconhecido",
            plataformaPadrao = o.Plataforma,
            riotIdPadrao = o.RiotIdPadrao,
            limites = o.RateLimits,
            esperaAtualSegundos = new
            {
                plataforma = Math.Round(RiotApiClient.EsperaAtualSegundos(o.Plataforma), 1),
                partidas = Math.Round(RiotApiClient.EsperaAtualSegundos(Regioes.RegiaoPartidas(Regioes.Normalizar(o.Plataforma, "br1"))), 1),
            },
            partidasPorJogadorNoScout = scout.Value.PartidasPorJogador,
            dataDragon = est.Versao == "?" ? "indisponível" : $"ok (patch {est.Versao}, {est.Campeoes.Count} campeões)",
            versaoServidor = typeof(GeralTools).Assembly.GetName().Version?.ToString(),
        });
    }

    private static string? LimparHtml(string? s) =>
        s is null ? null : System.Text.RegularExpressions.Regex.Replace(s.Replace("<br>", " "), "<.*?>", "").Trim();
}
