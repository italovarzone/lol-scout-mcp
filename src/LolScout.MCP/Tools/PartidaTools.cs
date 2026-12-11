using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class PartidaTools
{
    [McpServerTool(Name = "historico_partidas", ReadOnly = true, Idempotent = true)]
    [Description("Últimas partidas do jogador: resultado, campeão, rota, KDA, CS/min, duração e quando terminou, mais o resumo (V/D, sequência). Cada partida custa 1 requisição na primeira vez.")]
    public static async Task<string> HistoricoPartidas(
        LolService lol, TimeProvider time,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Quantas partidas (1-20)")] int quantidade = 10,
        [Description("solo, flex, normal, aram, arena, rapida, todas, ou o número da fila")] string? fila = "todas",
        [Description("Opcional: mostrar só partidas com este campeão (filtra entre as buscadas)")] string? campeao = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var (partidas, _, faltando, aviso) = await lol.PartidasRecentesAsync(j, Math.Clamp(quantidade, 1, 20), LolService.ParseFila(fila), ct);

        var resumos = partidas.Select(m => Analisador.Resumir(m, j.Puuid)).OfType<ResumoPartida>()
            .OrderByDescending(r => r.Fim).ToList();
        if (!string.IsNullOrWhiteSpace(campeao))
        {
            string alvo = DataDragon.Normalizar(campeao);
            resumos = resumos.Where(r => DataDragon.Normalizar(r.Campeao).StartsWith(alvo, StringComparison.Ordinal)).ToList();
        }

        DateTimeOffset agora = time.GetUtcNow();
        Forma forma = Analisador.CalcularForma(resumos, agora);
        return Saida.Json(new
        {
            j.RiotId,
            resumo = new { forma.Partidas, forma.Vitorias, forma.Derrotas, forma.TaxaVitoria, forma.Sequencia, forma.SequenciaAtual, forma.KdaMedio, forma.RotaPrincipal },
            partidas = resumos.Select(r => new
            {
                r.MatchId, fila = DataDragon.NomeFila(r.Fila), r.Campeao, r.Rota,
                resultado = r.Remake ? "remake" : r.Vitoria ? "Vitória" : "Derrota",
                kda = $"{r.Abates}/{r.Mortes}/{r.Assistencias}", r.CsPorMin, duracaoMin = r.DuracaoMin,
                quando = Analisador.Tempo(agora - r.Fim),
            }),
            aviso = faltando > 0 ? $"{faltando} partida(s) não carregaram: {aviso}" : null,
        });
    }

    [McpServerTool(Name = "detalhes_partida", ReadOnly = true, Idempotent = true)]
    [Description("Detalhes de uma partida (ID como BR1_1234567890): os 10 jogadores com campeão, rota, KDA, CS, ouro, dano, visão e itens; objetivos de cada time e bans.")]
    public static async Task<string> DetalhesPartida(
        LolService lol, DataDragon dd,
        [Description("ID da partida, ex.: BR1_3012345678")] string matchId,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        MatchDto m = await lol.PartidaAsync(lol.Plataforma(regiao), matchId.Trim(), ct)
            ?? throw new McpException($"Partida '{matchId}' não encontrada.");
        var est = await dd.ObterAsync(ct);
        double min = Math.Max(m.Info.DuracaoSegundos / 60.0, 1);

        return Saida.Json(new
        {
            m.Metadata.MatchId,
            fila = DataDragon.NomeFila(m.Info.QueueId),
            duracaoMin = Math.Round(min, 1),
            data = m.Info.Inicio.ToString("yyyy-MM-dd HH:mm 'UTC'"),
            patch = m.Info.GameVersion,
            times = m.Info.Teams.Select(t => new
            {
                lado = ScoutService.Lado(t.TeamId),
                resultado = t.Win ? "Vitória" : "Derrota",
                abates = t.Objectives?.Champion?.Kills,
                torres = t.Objectives?.Tower?.Kills,
                dragoes = t.Objectives?.Dragon?.Kills,
                baroes = t.Objectives?.Baron?.Kills,
                arautos = t.Objectives?.RiftHerald?.Kills,
                vastilarvas = t.Objectives?.Horde?.Kills,
                bans = t.Bans?.Where(b => b.ChampionId > 0).Select(b => ScoutService.Nome(est, b.ChampionId)),
                jogadores = m.Info.Participants.Where(p => p.TeamId == t.TeamId).Select(p => new
                {
                    riotId = p.RiotId,
                    campeao = p.ChampionName,
                    rota = DataDragon.NomeRota(p.TeamPosition),
                    kda = $"{p.Kills}/{p.Deaths}/{p.Assists}",
                    cs = p.Cs,
                    csPorMin = Math.Round(p.Cs / min, 1),
                    ouro = p.GoldEarned,
                    danoCampeoes = p.TotalDamageDealtToChampions,
                    visao = p.VisionScore,
                    participacaoAbates = p.Desafio("killParticipation") is double kp ? Math.Round(kp * 100) : (double?)null,
                    nivel = p.ChampLevel,
                    feiticos = $"{ScoutService.Feitico(est, p.Summoner1Id)} + {ScoutService.Feitico(est, p.Summoner2Id)}",
                    runa = p.Perks?.Styles?.FirstOrDefault()?.Selections?.FirstOrDefault() is { } r && est.Runas.TryGetValue(r.Perk, out var rn) ? rn : null,
                    itens = p.Itens.Where(i => i > 0).ToArray(),
                    multiAbate = p.PentaKills > 0 ? "penta" : p.QuadraKills > 0 ? "quadra" : p.TripleKills > 0 ? "triplo" : null,
                }),
            }),
        });
    }

    [McpServerTool(Name = "linha_do_tempo_partida", ReadOnly = true, Idempotent = true)]
    [Description("Linha do tempo da partida: ouro, CS, XP e nível de cada jogador aos 10 e 15 minutos com a diferença para o adversário de rota, e os eventos principais (first blood, dragões, arauto, barão, torres).")]
    public static async Task<string> LinhaDoTempo(
        LolService lol,
        [Description("ID da partida, ex.: BR1_3012345678")] string matchId,
        [Description("Opcional: Riot ID para destacar esse jogador e seu adversário de rota")] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        string plat = lol.Plataforma(regiao);
        var tM = lol.PartidaAsync(plat, matchId.Trim(), ct);
        var tT = lol.LinhaDoTempoAsync(plat, matchId.Trim(), ct);
        await Task.WhenAll(tM, tT);
        MatchDto m = tM.Result ?? throw new McpException($"Partida '{matchId}' não encontrada.");
        TimelineDto t = tT.Result ?? throw new McpException("Linha do tempo indisponível para essa partida.");

        Dictionary<int, ParticipantDto> porId = m.Info.Participants.ToDictionary(p => p.ParticipantId);
        string? foco = null;
        if (!string.IsNullOrWhiteSpace(riotId))
        {
            Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
            foco = j.Puuid;
        }

        object? Fotografia(int minuto)
        {
            FrameDto? f = t.Info.Frames.LastOrDefault(x => x.Timestamp <= minuto * 60_000 + 30_000);
            if (f is null || t.Info.Frames.Last().Timestamp < minuto * 60_000) return null;
            return porId.Values.OrderBy(p => p.TeamId).ThenBy(p => OrdemRota(p.TeamPosition)).Select(p =>
            {
                ParticipantFrameDto pf = f.ParticipantFrames[p.ParticipantId.ToString()];
                ParticipantDto? op = porId.Values.FirstOrDefault(o => o.TeamId != p.TeamId && o.TeamPosition == p.TeamPosition && !string.IsNullOrEmpty(p.TeamPosition));
                ParticipantFrameDto? opf = op is null ? null : f.ParticipantFrames[op.ParticipantId.ToString()];
                return new
                {
                    riotId = p.RiotId, campeao = p.ChampionName, rota = DataDragon.NomeRota(p.TeamPosition),
                    destaque = p.Puuid == foco ? true : (bool?)null,
                    ouro = pf.TotalGold, cs = pf.MinionsKilled + pf.JungleMinionsKilled, xp = pf.Xp, nivel = pf.Level,
                    difOuro = opf is null ? (int?)null : pf.TotalGold - opf.TotalGold,
                    difCs = opf is null ? (int?)null : pf.MinionsKilled + pf.JungleMinionsKilled - opf.MinionsKilled - opf.JungleMinionsKilled,
                };
            }).ToList();
        }

        string Nome(int? id) => id is int i && porId.TryGetValue(i, out var p) ? $"{p.ChampionName} ({ScoutService.Lado(p.TeamId)})" : "minions/torre";
        string Min(long ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";

        var eventos = new List<string>();
        bool fb = false;
        foreach (EventDto e in t.Info.Frames.SelectMany(f => f.Events))
        {
            switch (e.Type)
            {
                case "CHAMPION_KILL" when !fb:
                    fb = true;
                    eventos.Add($"{Min(e.Timestamp)} first blood: {Nome(e.KillerId)} matou {Nome(e.VictimId)}");
                    break;
                case "ELITE_MONSTER_KILL":
                    string monstro = e.MonsterType switch
                    {
                        "DRAGON" => $"dragão {e.MonsterSubType?.Replace("_DRAGON", "").ToLowerInvariant()}",
                        "BARON_NASHOR" => "Barão", "RIFTHERALD" => "Arauto", "HORDE" => "Vastilarva", "ATAKHAN" => "Atakhan",
                        var x => x?.ToLowerInvariant() ?? "monstro",
                    };
                    eventos.Add($"{Min(e.Timestamp)} {monstro}: {ScoutService.Lado(e.KillerTeamId ?? (porId.TryGetValue(e.KillerId ?? 0, out var k) ? k.TeamId : 0))}");
                    break;
                case "BUILDING_KILL":
                    string predio = e.BuildingType == "INHIBITOR_BUILDING" ? "inibidor" : $"torre {e.TowerType?.Replace("_TURRET", "").ToLowerInvariant()}";
                    eventos.Add($"{Min(e.Timestamp)} {predio} {e.LaneType?.Replace("_LANE", "").ToLowerInvariant()} do {ScoutService.Lado(e.TeamId ?? 0)} caiu");
                    break;
            }
        }

        return Saida.Json(new
        {
            m.Metadata.MatchId,
            aos10Min = Fotografia(10),
            aos15Min = Fotografia(15),
            eventos = eventos.Take(60),
        });
    }

    private static int OrdemRota(string? r) => r switch { "TOP" => 0, "JUNGLE" => 1, "MIDDLE" => 2, "BOTTOM" => 3, "UTILITY" => 4, _ => 5 };
}
