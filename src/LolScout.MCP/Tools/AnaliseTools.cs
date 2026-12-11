using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class AnaliseTools
{
    [McpServerTool(Name = "scout_jogador", ReadOnly = true, Idempotent = true)]
    [Description("Scout de um jogador só: elo, sequência, sessão de hoje, top maestrias, sinais e, se informar o campeão, maestria e desempenho recente com ele.")]
    public static async Task<string> ScoutJogador(
        LolService lol, ScoutService scout, DataDragon dd,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Opcional: campeão que ele está jogando")] string? campeao = null,
        [Description("solo (padrão), flex, todas...")] string? fila = "solo",
        [Description("Partidas recentes analisadas (0-20)")] int partidas = 10,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        int? cid = null;
        if (!string.IsNullOrWhiteSpace(campeao))
            cid = (await dd.AcharCampeaoAsync(campeao, ct))?.Id ?? throw new McpException($"Campeão '{campeao}' não encontrado.");
        return Saida.Json(await scout.ScoutJogadorAsync(j, cid, LolService.ParseFila(fila), Math.Clamp(partidas, 0, 20), 0, ct));
    }

    [McpServerTool(Name = "sequencia_e_forma", ReadOnly = true, Idempotent = true)]
    [Description("Sequência de vitórias/derrotas e forma recente: V/D na ordem (mais recente primeiro), sequência atual, sessão de hoje, KDA e mortes médias, rota principal, campeões usados e sinais de tilt/embalado.")]
    public static async Task<string> SequenciaEForma(
        LolService lol, TimeProvider time,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Partidas analisadas (1-20)")] int quantidade = 10,
        [Description("solo (padrão), flex, todas...")] string? fila = "solo",
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var tElo = lol.EloAsync(j, ct);
        var tPart = lol.PartidasRecentesAsync(j, Math.Clamp(quantidade, 1, 20), LolService.ParseFila(fila), ct);
        var tInv = lol.InvocadorAsync(j, ct);
        await Task.WhenAll(tElo, tPart, tInv);

        var resumos = tPart.Result.Partidas.Select(m => Analisador.Resumir(m, j.Puuid)).OfType<ResumoPartida>().ToList();
        Forma forma = Analisador.CalcularForma(resumos, time.GetUtcNow());
        LeagueEntryDto? solo = tElo.Result.FirstOrDefault(e => e.QueueType == "RANKED_SOLO_5x5");
        var sinais = Analisador.Sinais(forma, solo, tInv.Result?.SummonerLevel ?? 0, null, null, [], resumos);
        return Saida.Json(new { j.RiotId, eloSolo = Analisador.TextoElo(solo), forma, sinais,
            aviso = tPart.Result.Faltando > 0 ? $"{tPart.Result.Faltando} partida(s) não carregaram: {tPart.Result.Aviso}" : null });
    }

    [McpServerTool(Name = "desempenho_com_campeao", ReadOnly = true, Idempotent = true)]
    [Description("Desempenho do jogador com um campeão: maestria e, entre as últimas N partidas, quantas jogou com ele, taxa de vitória, KDA, CS/min, dano/min e participação em abates, mais a lista dessas partidas.")]
    public static async Task<string> DesempenhoComCampeao(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description("Nome do campeão")] string campeao,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Partidas recentes a vasculhar (5-40). Cada uma custa 1 requisição na primeira vez.")] int partidasAnalisadas = 20,
        [Description("todas (padrão), solo, flex...")] string? fila = "todas",
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        DataDragon.Campeao c = await dd.AcharCampeaoAsync(campeao, ct) ?? throw new McpException($"Campeão '{campeao}' não encontrado.");
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var tMae = lol.MaestriaCampeaoAsync(j, c.Id, ct);
        var tPart = lol.PartidasRecentesAsync(j, Math.Clamp(partidasAnalisadas, 5, 40), LolService.ParseFila(fila), ct);
        await Task.WhenAll(tMae, tPart);

        DateTimeOffset agora = time.GetUtcNow();
        var est = await dd.ObterAsync(ct);
        var partidas = tPart.Result.Partidas;
        var comCampeao = partidas.Select(m => Analisador.Resumir(m, j.Puuid)).OfType<ResumoPartida>()
            .Where(r => r.CampeaoId == c.Id).OrderByDescending(r => r.Fim).ToList();

        return Saida.Json(new
        {
            j.RiotId,
            campeao = c.Nome,
            maestria = tMae.Result is null ? null : ScoutService.Maestria(est, tMae.Result, agora),
            partidasVasculhadas = partidas.Count,
            desempenho = Analisador.DesempenhoNoCampeao(partidas, j.Puuid, c.Id, agora),
            partidas = comCampeao.Select(r => new
            {
                r.MatchId, resultado = r.Remake ? "remake" : r.Vitoria ? "V" : "D", kda = $"{r.Abates}/{r.Mortes}/{r.Assistencias}",
                r.CsPorMin, r.Rota, quando = Analisador.Tempo(agora - r.Fim),
            }),
            observacao = comCampeao.Count == 0 ? "Não jogou esse campeão nas partidas vasculhadas; veja a maestria para o histórico geral." : null,
        });
    }

    [McpServerTool(Name = "analise_coaching", ReadOnly = true, Idempotent = true)]
    [Description("Métricas para coaching: médias de KDA, mortes, CS/min, ouro/min, dano/min, visão/min, participação em abates, controle de visão e first blood, por rota e no geral, com pontos de atenção calculados. Use os números para dar dicas ao jogador.")]
    public static async Task<string> AnaliseCoaching(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Partidas analisadas (3-20)")] int quantidade = 10,
        [Description("solo (padrão), flex, todas...")] string? fila = "solo",
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var (partidas, _, _, _) = await lol.PartidasRecentesAsync(j, Math.Clamp(quantidade, 3, 20), LolService.ParseFila(fila), ct);
        var dados = partidas
            .Select(m => (m, p: m.Info.Participants.FirstOrDefault(x => x.Puuid == j.Puuid)))
            .Where(t => t.p is not null && !t.p.GameEndedInEarlySurrender && t.m.Info.DuracaoSegundos >= 300)
            .Select(t => (t.m, p: t.p!, min: t.m.Info.DuracaoSegundos / 60.0)).ToList();
        if (dados.Count == 0) throw new McpException("Nenhuma partida válida para analisar nessa fila.");

        object Metricas(IEnumerable<(MatchDto m, ParticipantDto p, double min)> g)
        {
            var l = g.ToList();
            double min = l.Sum(x => x.min);
            var kp = l.Select(x => x.p.Desafio("killParticipation")).OfType<double>().ToList();
            var cs10 = l.Select(x => x.p.Desafio("laneMinionsFirst10Minutes")).OfType<double>().ToList();
            var difOuro = l.Select(x => x.p.Desafio("maxCsAdvantageOnLaneOpponent")).OfType<double>().ToList();
            return new
            {
                partidas = l.Count,
                taxaVitoria = Analisador.Pct(l.Count(x => x.p.Win), l.Count),
                kda = Analisador.Kda(l.Sum(x => x.p.Kills), l.Sum(x => x.p.Deaths), l.Sum(x => x.p.Assists)),
                mortesMedia = Math.Round(l.Average(x => x.p.Deaths), 1),
                csPorMin = Math.Round(l.Sum(x => x.p.Cs) / min, 1),
                csAos10 = cs10.Count == 0 ? (double?)null : Math.Round(cs10.Average(), 0),
                ouroPorMin = Math.Round(l.Sum(x => x.p.GoldEarned) / min, 0),
                danoPorMin = Math.Round(l.Sum(x => x.p.TotalDamageDealtToChampions) / min, 0),
                visaoPorMin = Math.Round(l.Sum(x => x.p.VisionScore) / min, 2),
                sentinelasDeControlePorJogo = Math.Round(l.Average(x => x.p.DetectorWardsPlaced), 1),
                participacaoAbates = kp.Count == 0 ? (double?)null : Math.Round(kp.Average() * 100, 0),
                maiorVantagemDeCsMedia = difOuro.Count == 0 ? (double?)null : Math.Round(difOuro.Average(), 0),
                firstBloods = l.Count(x => x.p.FirstBloodKill),
            };
        }

        var porRota = dados.GroupBy(d => DataDragon.NomeRota(d.p.TeamPosition)).OrderByDescending(g => g.Count())
            .ToDictionary(g => g.Key, g => Metricas(g));

        // Pontos de atenção com regras simples; a IA decide como transformar em dica.
        var atencao = new List<string>();
        double mortes = dados.Average(d => d.p.Deaths);
        string rotaPrincipal = porRota.Keys.First();
        double csMin = dados.Sum(d => d.p.Cs) / dados.Sum(d => d.min);
        double visMin = dados.Sum(d => d.p.VisionScore) / dados.Sum(d => d.min);
        double controle = dados.Average(d => d.p.DetectorWardsPlaced);
        if (mortes >= 7) atencao.Add($"Morre muito: {mortes:0.0} por partida (bom alvo: abaixo de 5).");
        if (rotaPrincipal is not ("Suporte" or "Selva") && csMin < 6.5) atencao.Add($"Farm baixo para {rotaPrincipal}: {csMin:0.0} CS/min (referência: 7+).");
        if (visMin < (rotaPrincipal == "Suporte" ? 1.5 : 0.7)) atencao.Add($"Visão baixa: {visMin:0.00} de placar de visão por minuto.");
        if (controle < 1) atencao.Add($"Compra poucas sentinelas de controle: {controle:0.0} por partida.");
        var derrotasLongas = dados.Where(d => !d.p.Win && d.min >= 30).ToList();
        if (derrotasLongas.Count >= 3) atencao.Add($"{derrotasLongas.Count} derrotas em partidas de 30+ min: fechamento de jogo/decisões no late.");
        var porCampeao = dados.GroupBy(d => d.p.ChampionName).Where(g => g.Count() >= 3)
            .Select(g => (g.Key, wr: Analisador.Pct(g.Count(x => x.p.Win), g.Count()), n: g.Count())).ToList();
        foreach (var c in porCampeao.Where(c => c.wr <= 35)) atencao.Add($"{c.Key}: {c.wr}% de vitória em {c.n} partidas.");

        return Saida.Json(new
        {
            j.RiotId,
            geral = Metricas(dados),
            porRota,
            porCampeao = dados.GroupBy(d => d.p.ChampionName).OrderByDescending(g => g.Count()).Take(5)
                .Select(g => new { campeao = g.Key, partidas = g.Count(), taxaVitoria = Analisador.Pct(g.Count(x => x.p.Win), g.Count()),
                    kda = Analisador.Kda(g.Sum(x => x.p.Kills), g.Sum(x => x.p.Deaths), g.Sum(x => x.p.Assists)) }),
            pontosDeAtencao = atencao,
        });
    }

    [McpServerTool(Name = "detectar_duo", ReadOnly = true, Idempotent = true)]
    [Description("Com quem o jogador mais joga junto: companheiros de time que aparecem em 2+ das últimas partidas, com V/D juntos e se foram seguidas (sinal de duo).")]
    public static async Task<string> DetectarDuo(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Partidas analisadas (3-20)")] int quantidade = 10,
        [Description("solo (padrão), flex, todas...")] string? fila = "solo",
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var (partidas, _, _, _) = await lol.PartidasRecentesAsync(j, Math.Clamp(quantidade, 3, 20), LolService.ParseFila(fila), ct);
        var ordenadas = partidas.OrderByDescending(m => m.Info.Fim).ToList();

        var companheiros = ordenadas
            .SelectMany((m, idx) =>
            {
                ParticipantDto? eu = m.Info.Participants.FirstOrDefault(p => p.Puuid == j.Puuid);
                return eu is null ? [] : m.Info.Participants
                    .Where(p => p.TeamId == eu.TeamId && p.Puuid != j.Puuid)
                    .Select(p => (p.Puuid, p.RiotId, idx, p.Win));
            })
            .GroupBy(x => x.Puuid)
            .Where(g => g.Count() >= 2)
            .Select(g =>
            {
                var idxs = g.Select(x => x.idx).Order().ToList();
                int seguidas = idxs[0] == 0 ? idxs.TakeWhile((v, i) => v == i).Count() : 0;
                return new
                {
                    riotId = g.First().RiotId,
                    partidasJuntos = g.Count(),
                    vitoriasJuntos = g.Count(x => x.Win),
                    seguidasAteAgora = seguidas,
                    duoProvavel = g.Count() >= 3,
                };
            })
            .OrderByDescending(x => x.partidasJuntos).ToList();

        return Saida.Json(new { j.RiotId, partidasAnalisadas = ordenadas.Count, companheiros,
            observacao = companheiros.Count == 0 ? "Jogou sozinho em todas as partidas analisadas." : null });
    }

    [McpServerTool(Name = "comparar_jogadores", ReadOnly = true, Idempotent = true)]
    [Description("Compara dois jogadores lado a lado (elo, forma, top maestrias, sinais). Opcionalmente com o campeão de cada um, para um matchup de rota.")]
    public static async Task<string> CompararJogadores(
        LolService lol, ScoutService scout, DataDragon dd,
        [Description("Riot ID do primeiro jogador (Nome#TAG)")] string riotIdA,
        [Description("Riot ID do segundo jogador (Nome#TAG)")] string riotIdB,
        [Description("Opcional: campeão do primeiro")] string? campeaoA = null,
        [Description("Opcional: campeão do segundo")] string? campeaoB = null,
        [Description("Partidas recentes por jogador (0-20)")] int partidas = 8,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        async Task<RelatorioJogador> Um(string rid, string? camp)
        {
            Jogador j = await lol.ResolverAsync(rid, regiao, ct);
            int? cid = string.IsNullOrWhiteSpace(camp) ? null : (await dd.AcharCampeaoAsync(camp, ct))?.Id;
            return await scout.ScoutJogadorAsync(j, cid, 420, Math.Clamp(partidas, 0, 20), 0, ct);
        }
        var r = await Task.WhenAll(Um(riotIdA, campeaoA), Um(riotIdB, campeaoB));
        return Saida.Json(new { jogadorA = r[0], jogadorB = r[1] });
    }
}
