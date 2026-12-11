using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class ContaTools
{
    internal const string DescRiotId = "Riot ID no formato Nome#TAG. Sem #TAG usa a tag padrão da região (ex.: #BR1), o que costuma falhar com tags personalizadas. Vazio = Riot ID padrão configurado no servidor (o dono do conector).";
    internal const string DescRegiao = "Plataforma: br1 (padrão), na1, euw1, eun1, kr, la1, la2, oc1, jp1, tr1, ru, me1, sg2, tw2, vn2, ph2, th2.";

    [McpServerTool(Name = "buscar_conta", ReadOnly = true, Idempotent = true)]
    [Description("Resolve um Riot ID (Nome#TAG) para a conta: Riot ID oficial, PUUID, nível e ícone. Use para confirmar que o nick existe.")]
    public static async Task<string> BuscarConta(
        LolService lol,
        [Description(DescRiotId)] string? riotId = null,
        [Description(DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        SummonerDto? inv = await lol.InvocadorAsync(j, ct);
        return Saida.Json(new { j.RiotId, j.Puuid, j.Plataforma, nivel = inv?.SummonerLevel, iconeId = inv?.ProfileIconId,
            existeNaPlataforma = inv is not null });
    }

    [McpServerTool(Name = "perfil_jogador", ReadOnly = true, Idempotent = true)]
    [Description("Perfil completo de um jogador: nível, elo solo e flex (PDL, vitórias/derrotas), top 5 maestrias, pontuação total de maestria e se está em partida agora.")]
    public static async Task<string> PerfilJogador(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description(DescRiotId)] string? riotId = null,
        [Description(DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var tInv = lol.InvocadorAsync(j, ct);
        var tElo = lol.EloAsync(j, ct);
        var tMae = lol.MaestriasAsync(j, ct);
        var tScore = lol.PontuacaoMaestriaAsync(j, ct);
        var tVivo = lol.PartidaAoVivoAsync(j, ct);
        await Task.WhenAll(tInv, tElo, tMae, tScore, tVivo);

        var est = await dd.ObterAsync(ct);
        DateTimeOffset agora = time.GetUtcNow();
        CurrentGameInfoDto? vivo = tVivo.Result;
        CurrentGameParticipantDto? eu = vivo?.Participants.FirstOrDefault(p => p.Puuid == j.Puuid);

        return Saida.Json(new
        {
            j.RiotId,
            j.Plataforma,
            nivel = tInv.Result?.SummonerLevel,
            elos = tElo.Result.Select(RanqueadaTools.Elo),
            pontuacaoMaestria = tScore.Result,
            campeoesComMaestria = tMae.Result.Count,
            topMaestrias = tMae.Result.OrderByDescending(m => m.ChampionPoints).Take(5).Select(m => ScoutService.Maestria(est, m, agora)),
            emPartida = vivo is null ? null : new
            {
                fila = DataDragon.NomeFila((int)(vivo.GameQueueConfigId ?? 0)),
                campeao = eu is null ? null : ScoutService.Nome(est, (int)eu.ChampionId),
                vivo.GameId,
            },
        });
    }
}
