using System.Net;
using System.Text.Json;
using LolScout.MCP.Riot;

namespace LolScout.MCP.Tests;

/// <summary>
/// API da Riot de mentira com uma partida ao vivo de 10 jogadores (p0..p9).
/// p0 (dono, "Eu#BR1") e p1 jogam juntos (duo). p5 vem de 3 derrotas seguidas hoje morrendo muito.
/// </summary>
internal sealed class FakeRiot : HttpMessageHandler
{
    public static readonly DateTimeOffset Agora = DateTimeOffset.UtcNow;
    public int Requisicoes;
    public readonly List<string> Caminhos = [];
    private readonly Dictionary<string, List<MatchDto>> _partidas = new();

    public FakeRiot()
    {
        for (int i = 0; i < 10; i++)
        {
            string p = $"p{i}";
            _partidas[p] = Enumerable.Range(0, 5).Select(k =>
            {
                bool perdeuHoje = i == 5 && k < 3;
                return Fabrica.Partida($"BR1_{i}{k}", Agora.AddMinutes(-40 - k * 45),
                    [(p, i < 5 ? 100 : 200, 86, !perdeuHoje && k % 2 == 0), ($"x{i}{k}", i < 5 ? 200 : 100, 1, false)],
                    mortes: perdeuHoje ? 12 : 3);
            }).ToList();
        }
        // duo: p0 e p1 nas mesmas 5 partidas, mesmo time
        _partidas["p1"] = _partidas["p0"].Select(m =>
        {
            var participantes = m.Info.Participants.ToList();
            participantes.Add(new ParticipantDto { Puuid = "p1", TeamId = 100, ChampionId = 103, ChampionName = "Ahri", Win = participantes[0].Win, Kills = 3, Deaths = 3, Assists = 3 });
            return m with { Info = m.Info with { Participants = participantes } };
        }).ToList();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Interlocked.Increment(ref Requisicoes);
        string path = req.RequestUri!.AbsolutePath;
        lock (Caminhos) Caminhos.Add(path);
        Assert.Equal("RGAPI-teste", req.Headers.GetValues("X-Riot-Token").Single());
        await Task.Yield();

        object? corpo = path switch
        {
            "/riot/account/v1/accounts/by-riot-id/Eu/BR1" => new AccountDto("p0", "Eu", "BR1"),
            _ when path.StartsWith("/riot/account/v1/accounts/by-riot-id/") => null,
            _ when path.StartsWith("/lol/spectator/v5/active-games/by-summoner/p0") => new CurrentGameInfoDto(
                999, "MATCHED", Agora.AddMinutes(-2).ToUnixTimeMilliseconds(), 11, 120, "BR1", "CLASSIC",
                [new BannedChampionDto(1, 122, 100)], 420,
                Enumerable.Range(0, 10).Select(i => new CurrentGameParticipantDto(
                    i == 1 ? 103 : 86, new CurrentPerksDto([8010, 1, 2], 8000, 8400), 1, false, i < 5 ? 100 : 200,
                    $"p{i}", 4, 14, $"Jogador{i}#BR1")).ToList()),
            _ when path.StartsWith("/lol/summoner/v4/summoners/by-puuid/") => new SummonerDto(Ultimo(path), 1, 0, 350),
            _ when path.StartsWith("/lol/league/v4/entries/by-puuid/") => new[]
            {
                new LeagueEntryDto("l", "RANKED_SOLO_5x5", "GOLD", "II", Ultimo(path), 50, 30, 25, false, false, false, false, null),
            },
            _ when path.StartsWith("/lol/champion-mastery/v4/champion-masteries/by-puuid/") => new[]
            {
                new ChampionMasteryDto(Ultimo(path), 86, Ultimo(path) == "p3" ? 1 : 12, Ultimo(path) == "p3" ? 800 : 150_000, Agora.AddDays(-1).ToUnixTimeMilliseconds(), 0, 0, 0, 0, 0),
            },
            _ when path.EndsWith("/ids") => _partidas[path.Split('/')[^2]].Select(m => m.Metadata.MatchId).ToArray(),
            _ when path.StartsWith("/lol/match/v5/matches/BR1_") =>
                _partidas.Values.SelectMany(x => x).Last(m => m.Metadata.MatchId == Ultimo(path)),
            _ => throw new InvalidOperationException("Rota não simulada: " + path),
        };

        if (corpo is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(corpo, RiotApiClient.Json), System.Text.Encoding.UTF8, "application/json"),
            Headers = { { "X-App-Rate-Limit", "500:10,30000:600" } },
        };
    }

    private static string Ultimo(string path) => path.Split('/')[^1];
}

/// <summary>Data Dragon de mentira (só o necessário).</summary>
internal sealed class FakeDataDragon : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        string p = req.RequestUri!.AbsolutePath;
        string json = p switch
        {
            "/api/versions.json" => """["15.24.1"]""",
            _ when p.EndsWith("/champion.json") => """
                {"data":{
                  "Garen":{"id":"Garen","key":"86","name":"Garen","title":"o Poder de Demacia","tags":["Fighter","Tank"]},
                  "Ahri":{"id":"Ahri","key":"103","name":"Ahri","title":"a Raposa de Nove Caudas","tags":["Mage"]},
                  "Darius":{"id":"Darius","key":"122","name":"Darius","title":"a Mão de Noxus","tags":["Fighter"]}}}
                """,
            _ when p.EndsWith("/summoner.json") => """{"data":{"SummonerFlash":{"key":"4","name":"Flash"},"SummonerDot":{"key":"14","name":"Incendiar"}}}""",
            _ when p.EndsWith("/runesReforged.json") => """[{"id":8000,"name":"Precisão","slots":[{"runes":[{"id":8010,"name":"Conquistador"}]}]},{"id":8400,"name":"Determinação","slots":[]}]""",
            _ => "{}",
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }
}
