using LolScout.MCP.Riot;

namespace LolScout.MCP.Tests;

internal static class Fabrica
{
    public static MatchDto Partida(string id, DateTimeOffset fim,
        IReadOnlyList<(string Puuid, int Time, int Campeao, bool Vitoria)> jogadores,
        int fila = 420, int mortes = 4, double minutos = 30)
    {
        var participantes = jogadores.Select((j, i) => new ParticipantDto
        {
            Puuid = j.Puuid, ParticipantId = i + 1, RiotIdGameName = j.Puuid, RiotIdTagline = "BR1",
            ChampionId = j.Campeao, ChampionName = $"C{j.Campeao}", TeamId = j.Time, TeamPosition = "TOP",
            Win = j.Vitoria, Kills = 5, Deaths = mortes, Assists = 6, TotalMinionsKilled = 200, GoldEarned = 11000,
            TotalDamageDealtToChampions = 20000, VisionScore = 20,
        }).ToList();

        long fimMs = fim.ToUnixTimeMilliseconds();
        long dur = (long)(minutos * 60);
        return new MatchDto(new MatchMetadataDto(id, participantes.Select(p => p.Puuid).ToList()),
            new MatchInfoDto(fimMs - dur * 1000, dur, fimMs, fimMs - dur * 1000, "CLASSIC", "MATCHED_GAME", "15.24.1", fila, 11,
                participantes, [new TeamDto(100, jogadores.FirstOrDefault(j => j.Time == 100).Vitoria, [], null),
                                new TeamDto(200, jogadores.FirstOrDefault(j => j.Time == 200).Vitoria, [], null)]));
    }
}
