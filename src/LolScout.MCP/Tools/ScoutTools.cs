using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class ScoutTools
{
    [McpServerTool(Name = "scout_partida_ao_vivo", ReadOnly = true, Idempotent = true)]
    [Description("""
        FERRAMENTA PRINCIPAL para print da tela de carregamento. Acha a partida ao vivo pelo Riot ID
        (vazio = dono do conector) e devolve, para os 10 jogadores, com o Riot ID completo: elo solo/flex,
        V/D da temporada, sequência recente (V/D e sequência atual), sessão de hoje, maestria e desempenho
        com o campeão que está jogando, top 3 maestrias, feitiços, runa, sinais (tilt?, smurf?, primeira vez?,
        main/OTP, embalado), duos prováveis e elo médio de cada time.
        """)]
    public static async Task<string> ScoutPartidaAoVivo(
        ScoutService scout,
        [Description("Riot ID de alguém que está na partida (Nome#TAG). Vazio = Riot ID padrão do servidor.")] string? riotId = null,
        [Description("Partidas recentes analisadas por jogador (0-20). Padrão do servidor: 5. Mais partidas = mais requisições (a chave de dev permite 100 a cada 2 min).")] int? partidasPorJogador = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
        => Saida.Json(await scout.ScoutAoVivoAsync(riotId, regiao, partidasPorJogador, ct));

    [McpServerTool(Name = "scout_jogadores", ReadOnly = true, Idempotent = true)]
    [Description("""
        Scout de uma lista de jogadores (até 10) quando a partida ao vivo não está disponível: use os nomes
        lidos do print ou do lobby. Para cada um: elo, sequência, sessão, maestria/desempenho no campeão
        informado, top maestrias e sinais. Nomes sem #TAG usam a tag padrão da região e podem não ser achados.
        """)]
    public static async Task<string> ScoutJogadores(
        ScoutService scout,
        [Description("Jogadores: cada item com riotId (Nome#TAG) e, se souber, o campeão que está jogando.")] List<EntradaScout> jogadores,
        [Description("Fila usada para a sequência recente: solo (padrão), flex, todas...")] string? fila = "solo",
        [Description("Partidas recentes por jogador (0-20). Padrão do servidor: 5.")] int? partidasPorJogador = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
        => Saida.Json(await scout.ScoutListaAsync(jogadores, regiao, fila, partidasPorJogador, ct));

    [McpServerTool(Name = "partida_ao_vivo", ReadOnly = true, Idempotent = true)]
    [Description("Partida ao vivo, sem scout (rápido, 2 requisições): fila, tempo de jogo, bans e os 10 jogadores com Riot ID completo, campeão, feitiços e runas.")]
    public static async Task<string> PartidaAoVivo(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        CurrentGameInfoDto jogo = await lol.PartidaAoVivoAsync(j, ct)
            ?? throw new McpException($"{j.RiotId} não está em partida agora.");
        return Saida.Json(await DescreverAsync(jogo, dd, time, ct));
    }

    [McpServerTool(Name = "partidas_em_destaque", ReadOnly = true, Idempotent = true)]
    [Description("Partidas em destaque sendo jogadas agora na região (as que aparecem no cliente para assistir).")]
    public static async Task<string> PartidasEmDestaque(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        FeaturedGamesDto? d = await lol.PartidasEmDestaqueAsync(lol.Plataforma(regiao), ct);
        if (d is null || d.GameList.Count == 0) return Saida.Json(new { partidas = Array.Empty<object>(), observacao = "Nenhuma partida em destaque agora." });
        var lista = new List<object>();
        foreach (CurrentGameInfoDto g in d.GameList.Take(5)) lista.Add(await DescreverAsync(g, dd, time, ct));
        return Saida.Json(new { partidas = lista });
    }

    private static async Task<object> DescreverAsync(CurrentGameInfoDto jogo, DataDragon dd, TimeProvider time, CancellationToken ct)
    {
        var est = await dd.ObterAsync(ct);
        return new
        {
            jogo.GameId,
            fila = DataDragon.NomeFila((int)(jogo.GameQueueConfigId ?? 0)),
            modo = jogo.GameMode,
            tempoDeJogo = jogo.GameStartTime > 0
                ? $"{(int)(time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(jogo.GameStartTime)).TotalMinutes} min"
                : "carregando",
            times = jogo.Participants.GroupBy(p => p.TeamId).OrderBy(g => g.Key).Select(g => new
            {
                lado = ScoutService.Lado(g.Key),
                bans = (jogo.BannedChampions ?? []).Where(b => b.TeamId == g.Key && b.ChampionId > 0).Select(b => ScoutService.Nome(est, b.ChampionId)),
                jogadores = g.Select(p => new
                {
                    riotId = p.RiotId,
                    campeao = ScoutService.Nome(est, (int)p.ChampionId),
                    feiticos = $"{ScoutService.Feitico(est, p.Spell1Id)} + {ScoutService.Feitico(est, p.Spell2Id)}",
                    runas = ScoutService.Runas(est, p.Perks),
                    bot = p.Bot ? true : (bool?)null,
                }),
            }),
        };
    }
}
