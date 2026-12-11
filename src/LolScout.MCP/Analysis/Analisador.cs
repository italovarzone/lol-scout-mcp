using LolScout.MCP.Riot;

namespace LolScout.MCP.Analysis;

// Regras de análise puras (sem I/O), testáveis com partidas montadas na mão.

public sealed record ResumoPartida(
    string MatchId, DateTimeOffset Fim, int Fila, string Campeao, int CampeaoId, string Rota, bool Vitoria,
    int Abates, int Mortes, int Assistencias, double Kda, double CsPorMin, double DuracaoMin, bool Remake);

public sealed record Forma(
    int Partidas, int Vitorias, int Derrotas, double TaxaVitoria,
    string Sequencia, string SequenciaAtual, int SequenciaAtualQtd, bool? SequenciaAtualVitoria,
    Sessao? SessaoAtual, double KdaMedio, double MortesMedia, double CsPorMinMedio,
    string? RotaPrincipal, IReadOnlyList<UsoCampeao> Campeoes);

public sealed record Sessao(int Partidas, int Vitorias, int Derrotas, double MortesMedia, int CampeoesDiferentes, int RotasDiferentes, double HorasDesdeUltima);

public sealed record UsoCampeao(string Campeao, int Partidas, int Vitorias, double TaxaVitoria, double Kda);

public sealed record DesempenhoCampeao(
    string Campeao, int Partidas, int Vitorias, double TaxaVitoria, double Kda, double AbatesMedia, double MortesMedia,
    double AssistenciasMedia, double CsPorMin, double? DanoPorMin, double? ParticipacaoAbates, string? UltimaVez);

public sealed record Sinal(string Rotulo, string Motivo);

public static class Analisador
{
    /// <summary>Partidas abaixo disso que terminaram em rendição antecipada são "remake" e não contam.</summary>
    private const double MinutosRemake = 5;

    public static ResumoPartida? Resumir(MatchDto m, string puuid)
    {
        ParticipantDto? p = m.Info.Participants.FirstOrDefault(x => x.Puuid == puuid);
        if (p is null) return null;
        double min = Math.Max(m.Info.DuracaoSegundos / 60.0, 1);
        bool remake = p.GameEndedInEarlySurrender || min < MinutosRemake;
        return new ResumoPartida(m.Metadata.MatchId, m.Info.Fim, m.Info.QueueId, p.ChampionName ?? $"#{p.ChampionId}", p.ChampionId,
            DataDragon.NomeRota(p.TeamPosition is { Length: > 0 } ? p.TeamPosition : p.IndividualPosition), p.Win,
            p.Kills, p.Deaths, p.Assists, Kda(p.Kills, p.Deaths, p.Assists), Math.Round(p.Cs / min, 1), Math.Round(min, 1), remake);
    }

    public static double Kda(double k, double d, double a) => Math.Round((k + a) / Math.Max(d, 1), 2);

    /// <summary>Forma recente. <paramref name="partidas"/> em qualquer ordem; a mais recente vem primeiro no resultado.</summary>
    public static Forma CalcularForma(IEnumerable<ResumoPartida> partidas, DateTimeOffset agora)
    {
        List<ResumoPartida> validas = partidas.Where(p => !p.Remake).OrderByDescending(p => p.Fim).ToList();
        int v = validas.Count(p => p.Vitoria);
        int d = validas.Count - v;

        int qtd = 0; bool? tipo = null;
        foreach (ResumoPartida p in validas)
        {
            if (tipo is null) tipo = p.Vitoria;
            if (p.Vitoria != tipo) break;
            qtd++;
        }

        string atual = tipo switch
        {
            null => "sem partidas",
            true => qtd == 1 ? "venceu a última" : $"{qtd} vitórias seguidas",
            false => qtd == 1 ? "perdeu a última" : $"{qtd} derrotas seguidas",
        };

        var campeoes = validas.GroupBy(p => p.Campeao)
            .Select(g => new UsoCampeao(g.Key, g.Count(), g.Count(x => x.Vitoria), Pct(g.Count(x => x.Vitoria), g.Count()),
                Kda(g.Sum(x => x.Abates), g.Sum(x => x.Mortes), g.Sum(x => x.Assistencias))))
            .OrderByDescending(c => c.Partidas).ThenByDescending(c => c.Vitorias).ToList();

        string? rota = validas.Where(p => p.Rota != "?").GroupBy(p => p.Rota)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

        return new Forma(validas.Count, v, d, Pct(v, validas.Count),
            string.Join(" ", validas.Select(p => p.Vitoria ? "V" : "D")), atual, qtd, tipo,
            CalcularSessao(validas, agora),
            Kda(validas.Sum(p => p.Abates), validas.Sum(p => p.Mortes), validas.Sum(p => p.Assistencias)),
            validas.Count == 0 ? 0 : Math.Round(validas.Average(p => p.Mortes), 1),
            validas.Count == 0 ? 0 : Math.Round(validas.Average(p => p.CsPorMin), 1),
            rota, campeoes);
    }

    /// <summary>
    /// Sessão atual: partidas encadeadas a partir da mais recente, com no máximo 90 min de intervalo
    /// entre uma e outra, e só se a última acabou há menos de 3 h. Evita depender de fuso horário.
    /// </summary>
    public static Sessao? CalcularSessao(IReadOnlyList<ResumoPartida> recentesPrimeiro, DateTimeOffset agora)
    {
        if (recentesPrimeiro.Count == 0) return null;
        double horas = (agora - recentesPrimeiro[0].Fim).TotalHours;
        if (horas > 3) return null;

        var sessao = new List<ResumoPartida> { recentesPrimeiro[0] };
        for (int i = 1; i < recentesPrimeiro.Count; i++)
        {
            ResumoPartida anterior = recentesPrimeiro[i];
            ResumoPartida seguinte = recentesPrimeiro[i - 1];
            DateTimeOffset inicioSeguinte = seguinte.Fim - TimeSpan.FromMinutes(seguinte.DuracaoMin);
            if (inicioSeguinte - anterior.Fim > TimeSpan.FromMinutes(90)) break;
            sessao.Add(anterior);
        }

        return new Sessao(sessao.Count, sessao.Count(p => p.Vitoria), sessao.Count(p => !p.Vitoria),
            Math.Round(sessao.Average(p => p.Mortes), 1),
            sessao.Select(p => p.Campeao).Distinct().Count(),
            sessao.Where(p => p.Rota != "?").Select(p => p.Rota).Distinct().Count(),
            Math.Round(horas, 1));
    }

    public static DesempenhoCampeao? DesempenhoNoCampeao(IEnumerable<MatchDto> partidas, string puuid, int campeaoId, DateTimeOffset agora)
    {
        var dados = partidas
            .Select(m => (m, p: m.Info.Participants.FirstOrDefault(x => x.Puuid == puuid)))
            .Where(t => t.p is not null && t.p.ChampionId == campeaoId && !t.p.GameEndedInEarlySurrender && t.m.Info.DuracaoSegundos >= MinutosRemake * 60)
            .Select(t => (t.m, p: t.p!))
            .ToList();
        if (dados.Count == 0) return null;

        double minutos = dados.Sum(t => t.m.Info.DuracaoSegundos / 60.0);
        int v = dados.Count(t => t.p.Win);
        var kp = dados.Select(t => t.p.Desafio("killParticipation")).Where(x => x is not null).ToList();
        DateTimeOffset ultima = dados.Max(t => t.m.Info.Fim);

        return new DesempenhoCampeao(dados[0].p.ChampionName ?? $"#{campeaoId}", dados.Count, v, Pct(v, dados.Count),
            Kda(dados.Sum(t => t.p.Kills), dados.Sum(t => t.p.Deaths), dados.Sum(t => t.p.Assists)),
            Math.Round(dados.Average(t => t.p.Kills), 1), Math.Round(dados.Average(t => t.p.Deaths), 1), Math.Round(dados.Average(t => t.p.Assists), 1),
            Math.Round(dados.Sum(t => t.p.Cs) / minutos, 1),
            Math.Round(dados.Sum(t => t.p.TotalDamageDealtToChampions) / minutos, 0),
            kp.Count == 0 ? null : Math.Round(kp.Average()!.Value * 100, 0),
            Tempo(agora - ultima));
    }

    /// <summary>
    /// Sinais de leitura rápida. Regras conservadoras de propósito:
    /// tilt só com 2+ sinais juntos; smurf só com poucas ranqueadas + nível baixo + desempenho alto.
    /// </summary>
    public static List<Sinal> Sinais(Forma forma, LeagueEntryDto? solo, long nivelConta,
        ChampionMasteryDto? maestriaNoCampeao, int? campeaoAtualId, IReadOnlyList<ChampionMasteryDto> topMaestrias,
        IReadOnlyList<ResumoPartida> recentes)
    {
        var sinais = new List<Sinal>();

        // Tilt
        if (forma.SequenciaAtualVitoria == false && forma.SequenciaAtualQtd >= 2)
        {
            var motivos = new List<string> { $"{forma.SequenciaAtualQtd} derrotas seguidas" };
            Sessao? s = forma.SessaoAtual;
            if (s is not null && s.Derrotas >= 2 && s.Derrotas > s.Vitorias)
                motivos.Add($"sessão de hoje {s.Vitorias}V/{s.Derrotas}D");
            if (s is not null && s.Partidas >= 2 && s.MortesMedia >= forma.MortesMedia + 1.5)
                motivos.Add($"morrendo {s.MortesMedia} por jogo na sessão (média dele {forma.MortesMedia})");
            if (s is not null && s.Partidas >= 3 && (s.CampeoesDiferentes >= 3 || s.RotasDiferentes >= 2))
                motivos.Add("trocando de campeão/rota a cada partida");

            if (motivos.Count >= 2) sinais.Add(new Sinal("tilt?", string.Join("; ", motivos)));
            else if (forma.SequenciaAtualQtd >= 3) sinais.Add(new Sinal("fase ruim", motivos[0] + ", sem outros sinais de tilt"));
        }

        if (forma.SequenciaAtualVitoria == true && forma.SequenciaAtualQtd >= 4)
            sinais.Add(new Sinal("embalado", $"{forma.SequenciaAtualQtd} vitórias seguidas"));

        // Smurf
        int ranqueadas = solo is null ? 0 : solo.Wins + solo.Losses;
        if (ranqueadas < 30 && nivelConta > 0 && nivelConta < 80 && forma.Partidas >= 4
            && forma.KdaMedio >= 4 && forma.TaxaVitoria >= 60)
        {
            sinais.Add(new Sinal("smurf?", $"nível {nivelConta}, {ranqueadas} ranqueadas na temporada, KDA {forma.KdaMedio} e {forma.TaxaVitoria}% de vitória recente"));
        }
        else if (solo is not null && ranqueadas >= 15 && Pct(solo.Wins, ranqueadas) >= 65)
        {
            sinais.Add(new Sinal("subindo rápido", $"{Pct(solo.Wins, ranqueadas)}% de vitória em {ranqueadas} ranqueadas"));
        }

        // Experiência com o campeão atual
        if (campeaoAtualId is int cid)
        {
            int jogosRecentes = recentes.Count(r => r.CampeaoId == cid && !r.Remake);
            if (maestriaNoCampeao is null || maestriaNoCampeao.ChampionPoints < 5_000)
                sinais.Add(new Sinal("primeira vez?", maestriaNoCampeao is null ? "nunca jogou esse campeão nesta conta" : $"só {maestriaNoCampeao.ChampionPoints:N0} pontos de maestria"));
            else if (topMaestrias.Count > 0 && topMaestrias[0].ChampionId == cid
                && (maestriaNoCampeao.ChampionPoints >= 300_000 || (recentes.Count >= 4 && jogosRecentes * 2 >= recentes.Count)))
                sinais.Add(new Sinal("main/OTP", $"campeão nº 1 em maestria ({maestriaNoCampeao.ChampionPoints:N0} pts), {jogosRecentes} das últimas {recentes.Count}"));
            else if (maestriaNoCampeao.ChampionPoints >= 100_000)
                sinais.Add(new Sinal("experiente no campeão", $"{maestriaNoCampeao.ChampionPoints:N0} pontos de maestria"));
        }

        if (solo is { Inactive: true }) sinais.Add(new Sinal("inativo", "marcado como inativo na liga"));
        if (solo?.MiniSeries is { } md) sinais.Add(new Sinal("em MD", $"série de promoção {md.Progress}"));

        return sinais;
    }

    public sealed record ParDuo(string JogadorA, string JogadorB, int PartidasJuntos, int Seguidas);

    /// <summary>
    /// Duo provável: dois jogadores do mesmo time que jogaram juntos, do mesmo lado, em 3+ partidas
    /// recentes seguidas. Usa só partidas já baixadas (detalhes), sem requisições extras.
    /// </summary>
    public static List<ParDuo> DetectarDuos(IReadOnlyList<(string RiotId, string Puuid, int Time, IReadOnlyList<MatchDto> Partidas)> jogadores, int minimoSeguidas = 3)
    {
        var duos = new List<ParDuo>();
        for (int i = 0; i < jogadores.Count; i++)
        for (int k = i + 1; k < jogadores.Count; k++)
        {
            var a = jogadores[i]; var b = jogadores[k];
            if (a.Time != b.Time) continue;

            // Ordem das partidas de A (mais recente primeiro): conta quantas seguidas B estava junto no mesmo time.
            int juntos = 0, seguidas = 0; bool quebrou = false;
            foreach (MatchDto m in a.Partidas.OrderByDescending(m => m.Info.Fim))
            {
                ParticipantDto? pa = m.Info.Participants.FirstOrDefault(p => p.Puuid == a.Puuid);
                ParticipantDto? pb = m.Info.Participants.FirstOrDefault(p => p.Puuid == b.Puuid);
                bool mesmoTime = pa is not null && pb is not null && pa.TeamId == pb.TeamId;
                if (mesmoTime) { juntos++; if (!quebrou) seguidas++; }
                else quebrou = true;
            }

            if (seguidas >= minimoSeguidas || juntos >= minimoSeguidas + 1)
                duos.Add(new ParDuo(a.RiotId, b.RiotId, juntos, seguidas));
        }
        return duos;
    }

    // ---------- Elo ----------

    private static readonly string[] Tiers = ["IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER"];
    private static readonly string[] Divisoes = ["IV", "III", "II", "I"];

    public static string? TextoElo(LeagueEntryDto? e) => e is null ? null :
        e.Tier is "MASTER" or "GRANDMASTER" or "CHALLENGER"
            ? $"{NomeTier(e.Tier)} {e.LeaguePoints} PDL"
            : $"{NomeTier(e.Tier)} {e.Rank} {e.LeaguePoints} PDL";

    /// <summary>Pontuação linear do elo (Ferro IV 0 PDL = 0), para média por time.</summary>
    public static int? PontuacaoElo(LeagueEntryDto? e)
    {
        if (e?.Tier is null) return null;
        int t = Array.IndexOf(Tiers, e.Tier.ToUpperInvariant());
        if (t < 0) return null;
        if (t >= 7) return 2800 + e.LeaguePoints;
        int d = Math.Max(0, Array.IndexOf(Divisoes, e.Rank));
        return t * 400 + d * 100 + Math.Min(e.LeaguePoints, 99);
    }

    public static string TextoPontuacao(double p)
    {
        if (p >= 2800) return $"Mestre+ (~{p - 2800:0} PDL)";
        int t = (int)(p / 400);
        int d = (int)(p % 400 / 100);
        return $"{NomeTier(Tiers[Math.Clamp(t, 0, 6)])} {Divisoes[Math.Clamp(d, 0, 3)]}";
    }

    public static string NomeTier(string? tier) => tier?.ToUpperInvariant() switch
    {
        "IRON" => "Ferro", "BRONZE" => "Bronze", "SILVER" => "Prata", "GOLD" => "Ouro",
        "PLATINUM" => "Platina", "EMERALD" => "Esmeralda", "DIAMOND" => "Diamante",
        "MASTER" => "Mestre", "GRANDMASTER" => "Grão-Mestre", "CHALLENGER" => "Desafiante",
        _ => tier ?? "?",
    };

    public static double Pct(int parte, int total) => total == 0 ? 0 : Math.Round(parte * 100.0 / total, 0);

    public static string Tempo(TimeSpan t) => t.TotalMinutes < 60 ? $"há {Math.Max(1, (int)t.TotalMinutes)} min"
        : t.TotalHours < 48 ? $"há {(int)t.TotalHours} h"
        : $"há {(int)t.TotalDays} dias";
}
