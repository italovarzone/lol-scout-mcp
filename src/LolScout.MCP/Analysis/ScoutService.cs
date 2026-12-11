using LolScout.MCP.Configuration;
using LolScout.MCP.Riot;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace LolScout.MCP.Analysis;

public sealed record MaestriaResumo(string Campeao, int Nivel, int Pontos, string? UltimaVez);

public sealed record NoCampeao(string Campeao, MaestriaResumo? Maestria, DesempenhoCampeao? NasUltimasPartidas);

public sealed record RelatorioJogador(
    string RiotId,
    string? Time,
    string? Campeao,
    string? Feiticos,
    string? Runas,
    long? NivelConta,
    string? EloSolo,
    string? SoloVitoriasDerrotas,
    string? EloFlex,
    string? FlexVitoriasDerrotas,
    FormaResumo? Forma,
    NoCampeao? NoCampeao,
    IReadOnlyList<MaestriaResumo>? TopMaestrias,
    IReadOnlyList<Sinal>? Sinais,
    string? Aviso,
    string? Erro)
{
    internal int? PontuacaoSolo { get; init; }
    internal string? Puuid { get; init; }
    internal int TimeId { get; init; }
    internal IReadOnlyList<MatchDto> Partidas { get; init; } = [];
}

public sealed record FormaResumo(
    string Filtro, int Partidas, string Sequencia, string SequenciaAtual, string? VitoriasDerrotas,
    Sessao? SessaoAtual, double KdaMedio, double MortesMedia, double CsPorMinMedio, string? RotaPrincipal,
    IReadOnlyList<UsoCampeao> CampeoesRecentes);

public sealed record TimeResumo(string Lado, string? EloMedioSolo, IReadOnlyList<string> Bans, IReadOnlyList<RelatorioJogador> Jogadores);

public sealed record RelatorioPartida(
    string Fonte, string? Fila, string? Modo, string? TempoDeJogo, long? GameId,
    IReadOnlyList<TimeResumo> Times, IReadOnlyList<Analisador.ParDuo> DuosProvaveis,
    IReadOnlyList<string> Observacoes);

public sealed record EntradaScout(
    [property: System.ComponentModel.Description("Riot ID no formato Nome#TAG")] string RiotId,
    [property: System.ComponentModel.Description("Campeão que está jogando (opcional)")] string? Campeao = null);

/// <summary>Monta o scout de cada jogador (elo, forma, maestria e desempenho no campeão, sinais).</summary>
public sealed class ScoutService(LolService lol, DataDragon dd, IOptions<ScoutOptions> options, TimeProvider time)
{
    private readonly ScoutOptions _opt = options.Value;

    public int PartidasPadrao => _opt.PartidasPorJogador;

    public async Task<RelatorioPartida> ScoutAoVivoAsync(string? riotId, string? regiao, int? partidas, CancellationToken ct)
    {
        Jogador eu = await lol.ResolverAsync(riotId, regiao, ct);
        CurrentGameInfoDto jogo = await lol.PartidaAoVivoAsync(eu, ct)
            ?? throw new McpException(
                $"{eu.RiotId} não está em partida agora (ou a partida ainda está na tela de carregamento e a Riot não liberou). " +
                "Tente de novo em alguns segundos, ou chame scout_jogadores com os nomes lidos do print.");

        DataDragon.Estaticos est = await dd.ObterAsync(ct);
        int? fila = jogo.GameQueueConfigId is 420 or 440 ? (int)jogo.GameQueueConfigId : null;
        int n = Math.Clamp(partidas ?? _opt.PartidasPorJogador, 0, 20);

        var observacoes = new List<string>();
        var relatorios = await ParaCadaAsync(jogo.Participants, async p =>
        {
            if (p.Bot || string.IsNullOrEmpty(p.Puuid))
                return new RelatorioJogador(p.RiotId ?? "Bot", Lado(p.TeamId), Nome(est, (int)p.ChampionId), null, null,
                    null, null, null, null, null, null, null, null, null, "bot ou jogador com identidade oculta", null) { TimeId = (int)p.TeamId };

            var j = new Jogador(p.Puuid, p.RiotId ?? p.Puuid[..8], eu.Plataforma);
            RelatorioJogador r = await ScoutJogadorAsync(j, (int)p.ChampionId, fila, n, (int)p.TeamId, ct);
            return r with
            {
                Feiticos = $"{Feitico(est, p.Spell1Id)} + {Feitico(est, p.Spell2Id)}",
                Runas = Runas(est, p.Perks),
            };
        }, ct);

        var times = relatorios.GroupBy(r => r.TimeId).OrderBy(g => g.Key).Select(g => new TimeResumo(
            Lado(g.Key),
            EloMedio(g),
            (jogo.BannedChampions ?? []).Where(b => b.TeamId == g.Key && b.ChampionId > 0).Select(b => Nome(est, b.ChampionId)).ToList(),
            g.ToList())).ToList();

        var duos = Analisador.DetectarDuos(relatorios.Where(r => r.Puuid is not null)
            .Select(r => (r.RiotId, r.Puuid!, r.TimeId, r.Partidas)).ToList());

        if (n < 5) observacoes.Add($"Só {n} partidas por jogador: sequência e duo têm pouca base.");
        if (relatorios.Any(r => r.Aviso is not null))
            observacoes.Add("Alguns jogadores vieram incompletos por causa do limite da API da Riot; peça o scout de novo em 1-2 minutos (o que já veio fica em cache).");

        TimeSpan duracao = jogo.GameStartTime > 0
            ? time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(jogo.GameStartTime)
            : TimeSpan.FromSeconds(Math.Max(jogo.GameLength, 0));

        return new RelatorioPartida("spectator-v5 (partida ao vivo)", DataDragon.NomeFila((int)(jogo.GameQueueConfigId ?? 0)), jogo.GameMode,
            jogo.GameStartTime > 0 ? $"{(int)duracao.TotalMinutes} min" : "carregando", jogo.GameId, times, duos, observacoes);
    }

    public async Task<RelatorioPartida> ScoutListaAsync(IReadOnlyList<EntradaScout> entradas, string? regiao, string? filaTexto, int? partidas, CancellationToken ct)
    {
        if (entradas.Count == 0) throw new McpException("Informe ao menos um jogador.");
        if (entradas.Count > 10) throw new McpException("No máximo 10 jogadores por chamada.");

        int? fila = LolService.ParseFila(filaTexto ?? "solo");
        int n = Math.Clamp(partidas ?? _opt.PartidasPorJogador, 0, 20);
        var observacoes = new List<string>();

        var relatorios = await ParaCadaAsync(entradas, async e =>
        {
            Jogador j;
            try { j = await lol.ResolverAsync(e.RiotId, regiao, ct); }
            catch (McpException ex)
            {
                return new RelatorioJogador(e.RiotId, null, e.Campeao, null, null, null, null, null, null, null, null, null, null, null, null, ex.Message);
            }

            int? cid = null;
            if (!string.IsNullOrWhiteSpace(e.Campeao))
            {
                cid = (await dd.AcharCampeaoAsync(e.Campeao, ct))?.Id;
                if (cid is null) observacoes.Add($"Campeão '{e.Campeao}' de {e.RiotId} não reconhecido.");
            }
            return await ScoutJogadorAsync(j, cid, fila, n, 0, ct);
        }, ct);

        var duos = Analisador.DetectarDuos(relatorios.Where(r => r.Puuid is not null)
            .Select(r => (r.RiotId, r.Puuid!, 0, r.Partidas)).ToList());
        if (duos.Count > 0)
            observacoes.Add("Sem a partida ao vivo não sei quem está em qual time: os duos abaixo jogaram juntos no mesmo time recentemente.");

        return new RelatorioPartida("lista de Riot IDs", fila is int f ? DataDragon.NomeFila(f) : "todas as filas", null, null, null,
            [new TimeResumo("Jogadores", EloMedio(relatorios), [], relatorios)], duos, observacoes);
    }

    public async Task<RelatorioJogador> ScoutJogadorAsync(Jogador j, int? campeaoId, int? fila, int partidas, int timeId, CancellationToken ct)
    {
        DataDragon.Estaticos est = await dd.ObterAsync(ct);
        string? aviso = null;

        try
        {
            Task<SummonerDto?> tInv = lol.InvocadorAsync(j, ct);
            Task<List<LeagueEntryDto>> tElo = lol.EloAsync(j, ct);
            Task<List<ChampionMasteryDto>> tMae = lol.MaestriasAsync(j, ct);
            var tPart = partidas > 0
                ? lol.PartidasRecentesAsync(j, partidas, fila, ct)
                : Task.FromResult((new List<MatchDto>(), new List<string>(), 0, (string?)null));

            await Task.WhenAll(tInv, tElo, tMae, tPart);

            SummonerDto? inv = tInv.Result;
            LeagueEntryDto? solo = tElo.Result.FirstOrDefault(e => e.QueueType == "RANKED_SOLO_5x5");
            LeagueEntryDto? flex = tElo.Result.FirstOrDefault(e => e.QueueType == "RANKED_FLEX_SR");
            List<ChampionMasteryDto> maestrias = tMae.Result.OrderByDescending(m => m.ChampionPoints).ToList();
            var (matches, _, faltando, avisoPartidas) = tPart.Result;
            if (faltando > 0) aviso = $"{faltando} partida(s) não carregaram: {avisoPartidas}";

            DateTimeOffset agora = time.GetUtcNow();
            List<ResumoPartida> resumos = matches.Select(m => Analisador.Resumir(m, j.Puuid)).OfType<ResumoPartida>().ToList();
            Forma forma = Analisador.CalcularForma(resumos, agora);

            ChampionMasteryDto? noCampeao = campeaoId is int c ? maestrias.FirstOrDefault(m => m.ChampionId == c) : null;
            NoCampeao? blocoCampeao = campeaoId is int cid
                ? new NoCampeao(Nome(est, cid), noCampeao is null ? null : Maestria(est, noCampeao, agora),
                    Analisador.DesempenhoNoCampeao(matches, j.Puuid, cid, agora))
                : null;

            List<Sinal> sinais = Analisador.Sinais(forma, solo, inv?.SummonerLevel ?? 0, noCampeao, campeaoId, maestrias, resumos);

            return new RelatorioJogador(
                j.RiotId, timeId == 0 ? null : Lado(timeId), campeaoId is int x ? Nome(est, x) : null, null, null,
                inv?.SummonerLevel,
                Analisador.TextoElo(solo) ?? "Sem elo (solo/duo)", VD(solo),
                Analisador.TextoElo(flex), VD(flex),
                new FormaResumo(fila is int f ? DataDragon.NomeFila(f) : "todas as filas", forma.Partidas, forma.Sequencia, forma.SequenciaAtual,
                    forma.Partidas == 0 ? null : $"{forma.Vitorias}V {forma.Derrotas}D ({forma.TaxaVitoria}%)",
                    forma.SessaoAtual, forma.KdaMedio, forma.MortesMedia, forma.CsPorMinMedio, forma.RotaPrincipal,
                    forma.Campeoes.Take(4).ToList()),
                blocoCampeao,
                maestrias.Take(3).Select(m => Maestria(est, m, agora)).ToList(),
                sinais, aviso, null)
            {
                PontuacaoSolo = Analisador.PontuacaoElo(solo),
                Puuid = j.Puuid,
                TimeId = timeId,
                Partidas = matches,
            };
        }
        catch (McpException ex)
        {
            return new RelatorioJogador(j.RiotId, timeId == 0 ? null : Lado(timeId), campeaoId is int x ? Nome(est, x) : null,
                null, null, null, null, null, null, null, null, null, null, null, null, ex.Message) { TimeId = timeId };
        }
    }

    private async Task<List<RelatorioJogador>> ParaCadaAsync<T>(IEnumerable<T> itens, Func<T, Task<RelatorioJogador>> f, CancellationToken ct)
    {
        using var sem = new SemaphoreSlim(Math.Max(1, _opt.Paralelismo));
        return (await Task.WhenAll(itens.Select(async i =>
        {
            await sem.WaitAsync(ct);
            try { return await f(i); }
            finally { sem.Release(); }
        }))).ToList();
    }

    internal static MaestriaResumo Maestria(DataDragon.Estaticos est, ChampionMasteryDto m, DateTimeOffset agora) =>
        new(Nome(est, m.ChampionId), m.ChampionLevel, m.ChampionPoints,
            m.LastPlayTime > 0 ? Analisador.Tempo(agora - DateTimeOffset.FromUnixTimeMilliseconds(m.LastPlayTime)) : null);

    private static string? EloMedio(IEnumerable<RelatorioJogador> jogadores)
    {
        var p = jogadores.Select(j => j.PontuacaoSolo).OfType<int>().ToList();
        return p.Count == 0 ? null : $"{Analisador.TextoPontuacao(p.Average())} ({p.Count} com elo)";
    }

    private static string? VD(LeagueEntryDto? e) => e is null ? null
        : $"{e.Wins}V {e.Losses}D ({Analisador.Pct(e.Wins, e.Wins + e.Losses)}%)";

    internal static string Nome(DataDragon.Estaticos est, int id) =>
        est.Campeoes.TryGetValue(id, out var c) ? c.Nome : $"Campeão {id}";

    internal static string Feitico(DataDragon.Estaticos est, long id) =>
        est.Feiticos.TryGetValue((int)id, out string? n) ? n : $"#{id}";

    internal static string? Runas(DataDragon.Estaticos est, CurrentPerksDto? perks)
    {
        if (perks?.PerkIds is not { Count: > 0 } ids) return null;
        string R(long id) => est.Runas.TryGetValue((int)id, out string? n) ? n : $"#{id}";
        return $"{R(ids[0])} ({R(perks.PerkStyle)} + {R(perks.PerkSubStyle)})";
    }

    internal static string Lado(long teamId) => teamId switch { 100 => "Azul", 200 => "Vermelho", _ => $"Time {teamId}" };
}
