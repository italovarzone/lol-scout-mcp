using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class RanqueadaTools
{
    internal static object Elo(LeagueEntryDto e) => new
    {
        fila = e.QueueType == "RANKED_SOLO_5x5" ? "Solo/Duo" : e.QueueType == "RANKED_FLEX_SR" ? "Flex" : e.QueueType,
        elo = Analisador.TextoElo(e),
        vitorias = e.Wins,
        derrotas = e.Losses,
        taxaVitoria = Analisador.Pct(e.Wins, e.Wins + e.Losses),
        emSequenciaDeVitorias = e.HotStreak ? true : (bool?)null,
        veterano = e.Veteran ? true : (bool?)null,
        recemPromovido = e.FreshBlood ? true : (bool?)null,
        inativo = e.Inactive ? true : (bool?)null,
        md = e.MiniSeries?.Progress,
    };

    [McpServerTool(Name = "elo_jogador", ReadOnly = true, Idempotent = true)]
    [Description("Elo atual do jogador nas filas ranqueadas (solo/duo e flex): tier, divisão, PDL, vitórias, derrotas e taxa de vitória da temporada.")]
    public static async Task<string> EloJogador(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        List<LeagueEntryDto> elos = await lol.EloAsync(j, ct);
        return Saida.Json(new { j.RiotId, elos = elos.Count == 0 ? null : elos.Select(Elo), observacao = elos.Count == 0 ? "Sem partidas ranqueadas nesta temporada." : null });
    }

    [McpServerTool(Name = "liga_topo", ReadOnly = true, Idempotent = true)]
    [Description("Ranking do topo da região: Desafiante, Grão-Mestre ou Mestre, ordenado por PDL. Resolve o Riot ID dos primeiros colocados (custa 1 requisição por nome).")]
    public static async Task<string> LigaTopo(
        LolService lol,
        [Description("challenger, grandmaster ou master")] string nivel = "challenger",
        [Description("solo ou flex")] string fila = "solo",
        [Description("Quantos colocados mostrar (1-50)")] int quantidade = 10,
        [Description("Quantos dos primeiros terão o Riot ID resolvido (0-20)")] int comNomes = 10,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        string plat = lol.Plataforma(regiao);
        string n = nivel.Trim().ToLowerInvariant() switch
        {
            "challenger" or "desafiante" => "challenger",
            "grandmaster" or "grao-mestre" or "grão-mestre" or "gm" => "grandmaster",
            "master" or "mestre" => "master",
            _ => throw new McpException("Nível deve ser challenger, grandmaster ou master."),
        };
        LeagueListDto liga = await lol.LigaApiceAsync(plat, n, LolService.FilaRanqueada(fila), ct)
            ?? throw new McpException("Liga não encontrada.");

        var top = liga.Entries.OrderByDescending(e => e.LeaguePoints).Take(Math.Clamp(quantidade, 1, 50)).ToList();
        int nomes = Math.Clamp(comNomes, 0, 20);
        var linhas = await Task.WhenAll(top.Select(async (e, i) =>
        {
            string? nome = null;
            if (i < nomes && e.Puuid is not null)
            {
                AccountDto? a = await lol.ContaPorPuuidAsync(e.Puuid, plat, ct);
                nome = a is null ? null : $"{a.GameName}#{a.TagLine}";
            }
            return new { posicao = i + 1, riotId = nome, pdl = e.LeaguePoints, vitorias = e.Wins, derrotas = e.Losses,
                taxaVitoria = Analisador.Pct(e.Wins, e.Wins + e.Losses), emSequencia = e.HotStreak ? true : (bool?)null };
        }));

        return Saida.Json(new { liga = Analisador.NomeTier(liga.Tier), fila, plataforma = plat, totalJogadores = liga.Entries.Count,
            corteMinimoPdl = liga.Entries.Count == 0 ? 0 : liga.Entries.Min(e => e.LeaguePoints), ranking = linhas });
    }

    [McpServerTool(Name = "liga_divisao", ReadOnly = true, Idempotent = true)]
    [Description("Lista jogadores de uma divisão (ex.: Ouro II) em uma página da liga, com PDL e vitórias/derrotas. Útil para ver distribuição de PDL de um elo.")]
    public static async Task<string> LigaDivisao(
        LolService lol,
        [Description("IRON, BRONZE, SILVER, GOLD, PLATINUM, EMERALD ou DIAMOND (também aceita em português)")] string tier,
        [Description("I, II, III ou IV")] string divisao,
        [Description("solo ou flex")] string fila = "solo",
        [Description("Página (começa em 1; cada uma tem até 205 jogadores)")] int pagina = 1,
        [Description("Quantos jogadores mostrar (1-30)")] int quantidade = 10,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        string t = tier.Trim().ToUpperInvariant() switch
        {
            "FERRO" => "IRON", "PRATA" => "SILVER", "OURO" => "GOLD", "PLATINA" => "PLATINUM",
            "ESMERALDA" => "EMERALD", "DIAMANTE" => "DIAMOND", var x => x,
        };
        string d = divisao.Trim().ToUpperInvariant() switch { "1" => "I", "2" => "II", "3" => "III", "4" => "IV", var x => x };
        if (d is not ("I" or "II" or "III" or "IV")) throw new McpException("Divisão deve ser I, II, III ou IV.");

        string plat = lol.Plataforma(regiao);
        List<LeagueEntryDto> lista = await lol.LigaDivisaoAsync(plat, LolService.FilaRanqueada(fila), t, d, Math.Max(1, pagina), ct);
        return Saida.Json(new
        {
            elo = $"{Analisador.NomeTier(t)} {d}",
            pagina,
            jogadoresNaPagina = lista.Count,
            pdlMedio = lista.Count == 0 ? 0 : Math.Round(lista.Average(e => e.LeaguePoints), 0),
            emSequencia = lista.Count(e => e.HotStreak),
            jogadores = lista.OrderByDescending(e => e.LeaguePoints).Take(Math.Clamp(quantidade, 1, 30))
                .Select(e => new { e.Puuid, pdl = e.LeaguePoints, vitorias = e.Wins, derrotas = e.Losses, md = e.MiniSeries?.Progress }),
        });
    }
}
