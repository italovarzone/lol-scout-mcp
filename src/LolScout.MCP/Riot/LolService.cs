using System.Text.Json;
using LolScout.MCP.Configuration;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace LolScout.MCP.Riot;

/// <summary>Jogador resolvido: PUUID + Riot ID oficial + plataforma em que foi buscado.</summary>
public sealed record Jogador(string Puuid, string RiotId, string Plataforma);

/// <summary>Chamadas de alto nível à API da Riot, por endpoint. Sem regra de análise aqui.</summary>
public sealed class LolService(RiotApiClient riot, IOptions<RiotOptions> options)
{
    private readonly RiotOptions _opt = options.Value;

    public string Plataforma(string? regiao) => Regioes.Normalizar(regiao, _opt.Plataforma);

    public string? RiotIdPadrao => string.IsNullOrWhiteSpace(_opt.RiotIdPadrao) ? null : _opt.RiotIdPadrao;

    private static string E(string s) => Uri.EscapeDataString(s);

    // ---------- Conta ----------

    public async Task<Jogador> ResolverAsync(string? riotId, string? regiao, CancellationToken ct)
    {
        string plat = Plataforma(regiao);
        string texto = string.IsNullOrWhiteSpace(riotId)
            ? RiotIdPadrao ?? throw new McpException("Informe o Riot ID (Nome#TAG). Nenhum Riot ID padrão está configurado no servidor.")
            : riotId;

        RiotId id = RiotId.Parse(texto, Regioes.TagPadrao(plat));
        AccountDto? conta = await riot.GetRegionalAsync<AccountDto>(Regioes.RegiaoContas(plat),
            $"/riot/account/v1/accounts/by-riot-id/{E(id.Nome)}/{E(id.Tag)}", RiotApiClient.Ttl.Conta, ct);

        if (conta is null)
        {
            string dica = RiotId.TemTag(texto)
                ? "Confira a grafia e a tag."
                : $"Sem a #tag usei #{id.Tag}, mas muita gente usa tag personalizada: peça o Riot ID completo (Nome#TAG).";
            throw new McpException($"Conta '{id}' não encontrada. {dica}");
        }

        return new Jogador(conta.Puuid, $"{conta.GameName}#{conta.TagLine}", plat);
    }

    public Task<AccountDto?> ContaPorPuuidAsync(string puuid, string plat, CancellationToken ct) =>
        riot.GetRegionalAsync<AccountDto>(Regioes.RegiaoContas(plat), $"/riot/account/v1/accounts/by-puuid/{puuid}", RiotApiClient.Ttl.Conta, ct);

    public Task<SummonerDto?> InvocadorAsync(Jogador j, CancellationToken ct) =>
        riot.GetPlataformaAsync<SummonerDto>(j.Plataforma, $"/lol/summoner/v4/summoners/by-puuid/{j.Puuid}", RiotApiClient.Ttl.Invocador, ct);

    // ---------- Ranqueada ----------

    public async Task<List<LeagueEntryDto>> EloAsync(Jogador j, CancellationToken ct) =>
        await riot.GetPlataformaAsync<List<LeagueEntryDto>>(j.Plataforma, $"/lol/league/v4/entries/by-puuid/{j.Puuid}", RiotApiClient.Ttl.Elo, ct) ?? [];

    public Task<LeagueListDto?> LigaApiceAsync(string plat, string nivel, string fila, CancellationToken ct) =>
        riot.GetPlataformaAsync<LeagueListDto>(plat, $"/lol/league/v4/{nivel}leagues/by-queue/{fila}", RiotApiClient.Ttl.Liga, ct);

    public async Task<List<LeagueEntryDto>> LigaDivisaoAsync(string plat, string fila, string tier, string divisao, int pagina, CancellationToken ct) =>
        await riot.GetPlataformaAsync<List<LeagueEntryDto>>(plat, $"/lol/league/v4/entries/{fila}/{tier}/{divisao}?page={pagina}", RiotApiClient.Ttl.Liga, ct) ?? [];

    // ---------- Maestria ----------

    public async Task<List<ChampionMasteryDto>> MaestriasAsync(Jogador j, CancellationToken ct) =>
        await riot.GetPlataformaAsync<List<ChampionMasteryDto>>(j.Plataforma, $"/lol/champion-mastery/v4/champion-masteries/by-puuid/{j.Puuid}", RiotApiClient.Ttl.Maestria, ct) ?? [];

    public Task<ChampionMasteryDto?> MaestriaCampeaoAsync(Jogador j, int campeaoId, CancellationToken ct) =>
        riot.GetPlataformaAsync<ChampionMasteryDto>(j.Plataforma, $"/lol/champion-mastery/v4/champion-masteries/by-puuid/{j.Puuid}/by-champion/{campeaoId}", RiotApiClient.Ttl.Maestria, ct);

    public async Task<int> PontuacaoMaestriaAsync(Jogador j, CancellationToken ct)
    {
        // O endpoint devolve só um número (não é objeto), então vem como JsonElement.
        JsonElement? v = await riot.GetPlataformaAsync<JsonElement?>(j.Plataforma, $"/lol/champion-mastery/v4/scores/by-puuid/{j.Puuid}", RiotApiClient.Ttl.Maestria, ct);
        return v is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : 0;
    }

    // ---------- Partidas ----------

    public async Task<List<string>> IdsPartidasAsync(Jogador j, int quantidade, int? fila, int inicio, CancellationToken ct, string? tipo = null)
    {
        quantidade = Math.Clamp(quantidade, 1, 100);
        string q = $"?start={inicio}&count={quantidade}" + (fila is int f ? $"&queue={f}" : "") + (tipo is null ? "" : $"&type={tipo}");
        return await riot.GetRegionalAsync<List<string>>(Regioes.RegiaoPartidas(j.Plataforma),
            $"/lol/match/v5/matches/by-puuid/{j.Puuid}/ids{q}", RiotApiClient.Ttl.ListaPartidas, ct) ?? [];
    }

    public Task<MatchDto?> PartidaAsync(string plat, string matchId, CancellationToken ct) =>
        riot.GetRegionalAsync<MatchDto>(Regioes.RegiaoPartidas(RegiaoDoMatchId(matchId) ?? plat), $"/lol/match/v5/matches/{E(matchId)}", RiotApiClient.Ttl.Partida, ct);

    public Task<TimelineDto?> LinhaDoTempoAsync(string plat, string matchId, CancellationToken ct) =>
        riot.GetRegionalAsync<TimelineDto>(Regioes.RegiaoPartidas(RegiaoDoMatchId(matchId) ?? plat), $"/lol/match/v5/matches/{E(matchId)}/timeline", RiotApiClient.Ttl.Partida, ct);

    /// <summary>
    /// Busca as últimas partidas com detalhes. Falha em partidas individuais (ex.: limite da Riot)
    /// não derruba o resto: o que não veio é contado em <c>Faltando</c>.
    /// </summary>
    public async Task<(List<MatchDto> Partidas, List<string> Ids, int Faltando, string? Aviso)> PartidasRecentesAsync(
        Jogador j, int quantidade, int? fila, CancellationToken ct)
    {
        List<string> ids = await IdsPartidasAsync(j, quantidade, fila, 0, ct);
        var resultado = new MatchDto?[ids.Count];
        string? aviso = null;
        using var sem = new SemaphoreSlim(5);

        await Task.WhenAll(ids.Select(async (id, i) =>
        {
            await sem.WaitAsync(ct);
            try { resultado[i] = await PartidaAsync(j.Plataforma, id, ct); }
            catch (McpException ex) { aviso ??= ex.Message; }
            finally { sem.Release(); }
        }));

        List<MatchDto> ok = resultado.Where(m => m is not null).Select(m => m!).ToList();
        return (ok, ids, ids.Count - ok.Count, aviso);
    }

    /// <summary>"BR1_123" → "br1".</summary>
    internal static string? RegiaoDoMatchId(string matchId)
    {
        int i = matchId.IndexOf('_');
        if (i <= 0) return null;
        string p = matchId[..i].ToLowerInvariant();
        return Regioes.Plataformas.Contains(p, StringComparer.OrdinalIgnoreCase) ? p : null;
    }

    // ---------- Ao vivo ----------

    public Task<CurrentGameInfoDto?> PartidaAoVivoAsync(Jogador j, CancellationToken ct) =>
        riot.GetPlataformaAsync<CurrentGameInfoDto>(j.Plataforma, $"/lol/spectator/v5/active-games/by-summoner/{j.Puuid}", RiotApiClient.Ttl.AoVivo, ct);

    public Task<FeaturedGamesDto?> PartidasEmDestaqueAsync(string plat, CancellationToken ct) =>
        riot.GetPlataformaAsync<FeaturedGamesDto>(plat, "/lol/spectator/v5/featured-games", RiotApiClient.Ttl.AoVivo, ct);

    // ---------- Clash ----------

    public async Task<List<ClashPlayerDto>> ClashJogadorAsync(Jogador j, CancellationToken ct) =>
        await riot.GetPlataformaAsync<List<ClashPlayerDto>>(j.Plataforma, $"/lol/clash/v1/players/by-puuid/{j.Puuid}", RiotApiClient.Ttl.Elo, ct) ?? [];

    public Task<ClashTeamDto?> ClashTimeAsync(string plat, string timeId, CancellationToken ct) =>
        riot.GetPlataformaAsync<ClashTeamDto>(plat, $"/lol/clash/v1/teams/{E(timeId)}", RiotApiClient.Ttl.Elo, ct);

    public async Task<List<ClashTournamentDto>> ClashTorneiosAsync(string plat, CancellationToken ct) =>
        await riot.GetPlataformaAsync<List<ClashTournamentDto>>(plat, "/lol/clash/v1/tournaments", RiotApiClient.Ttl.Liga, ct) ?? [];

    // ---------- Desafios ----------

    public Task<JsonElement?> DesafiosJogadorAsync(Jogador j, CancellationToken ct) =>
        riot.GetPlataformaAsync<JsonElement?>(j.Plataforma, $"/lol/challenges/v1/player-data/{j.Puuid}", RiotApiClient.Ttl.Maestria, ct);

    public Task<JsonElement?> DesafiosConfigAsync(string plat, CancellationToken ct) =>
        riot.GetPlataformaAsync<JsonElement?>(plat, "/lol/challenges/v1/challenges/config", RiotApiClient.Ttl.Estatico, ct);

    // ---------- Geral ----------

    public Task<PlatformDataDto?> StatusAsync(string plat, CancellationToken ct) =>
        riot.GetPlataformaAsync<PlatformDataDto>(plat, "/lol/status/v4/platform-data", RiotApiClient.Ttl.Elo, ct);

    public Task<ChampionInfoDto?> RotacaoAsync(string plat, CancellationToken ct) =>
        riot.GetPlataformaAsync<ChampionInfoDto>(plat, "/lol/platform/v3/champion-rotations", RiotApiClient.Ttl.Liga, ct);

    // ---------- Helpers ----------

    /// <summary>"solo", "flex", "normal", "aram", "arena", "todas" ou o número da fila.</summary>
    public static int? ParseFila(string? fila) => fila?.Trim().ToLowerInvariant() switch
    {
        null or "" or "todas" or "todos" or "qualquer" => null,
        "solo" or "soloq" or "solo/duo" or "ranqueada" or "rankeada" or "420" => 420,
        "flex" or "440" => 440,
        "normal" or "draft" or "400" => 400,
        "blind" or "cegas" or "430" => 430,
        "aram" or "450" => 450,
        "arena" or "1700" => 1700,
        "rapida" or "rápida" or "swiftplay" or "quickplay" or "490" => 490,
        "clash" or "700" => 700,
        string s when int.TryParse(s, out int n) => n,
        string s => throw new McpException($"Fila '{s}' desconhecida. Use solo, flex, normal, aram, arena, todas ou o número da fila."),
    };

    public static string FilaRanqueada(string? fila) => fila?.Trim().ToLowerInvariant() switch
    {
        null or "" or "solo" or "soloq" or "solo/duo" or "420" or "ranked_solo_5x5" => "RANKED_SOLO_5x5",
        "flex" or "440" or "ranked_flex_sr" => "RANKED_FLEX_SR",
        string s => throw new McpException($"Fila ranqueada '{s}' desconhecida. Use solo ou flex."),
    };
}
