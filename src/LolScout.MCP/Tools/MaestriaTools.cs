using System.ComponentModel;
using LolScout.MCP.Analysis;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class MaestriaTools
{
    [McpServerTool(Name = "maestrias_top", ReadOnly = true, Idempotent = true)]
    [Description("Campeões com mais maestria do jogador (pool principal): nível, pontos e quando jogou pela última vez.")]
    public static async Task<string> MaestriasTop(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description("Quantos campeões (1-50)")] int quantidade = 10,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var est = await dd.ObterAsync(ct);
        List<ChampionMasteryDto> todas = await lol.MaestriasAsync(j, ct);
        DateTimeOffset agora = time.GetUtcNow();
        return Saida.Json(new
        {
            j.RiotId,
            totalCampeoes = todas.Count,
            jogadosNosUltimos30Dias = todas.Count(m => agora - DateTimeOffset.FromUnixTimeMilliseconds(m.LastPlayTime) < TimeSpan.FromDays(30)),
            top = todas.OrderByDescending(m => m.ChampionPoints).Take(Math.Clamp(quantidade, 1, 50))
                .Select(m => ScoutService.Maestria(est, m, agora)),
        });
    }

    [McpServerTool(Name = "maestria_campeao", ReadOnly = true, Idempotent = true)]
    [Description("Maestria do jogador em um campeão específico: nível, pontos, última vez que jogou e posição na pool dele.")]
    public static async Task<string> MaestriaCampeao(
        LolService lol, DataDragon dd, TimeProvider time,
        [Description("Nome do campeão (ex.: Garen, Kai'Sa, Lee Sin)")] string campeao,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        DataDragon.Campeao c = await dd.AcharCampeaoAsync(campeao, ct) ?? throw new McpException($"Campeão '{campeao}' não encontrado.");
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        List<ChampionMasteryDto> todas = (await lol.MaestriasAsync(j, ct)).OrderByDescending(m => m.ChampionPoints).ToList();
        int pos = todas.FindIndex(m => m.ChampionId == c.Id);
        if (pos < 0) return Saida.Json(new { j.RiotId, campeao = c.Nome, maestria = (object?)null, observacao = "Nunca jogou esse campeão nesta conta." });

        ChampionMasteryDto m = todas[pos];
        return Saida.Json(new
        {
            j.RiotId,
            campeao = c.Nome,
            nivel = m.ChampionLevel,
            pontos = m.ChampionPoints,
            ultimaVez = Analisador.Tempo(time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(m.LastPlayTime)),
            posicaoNaPool = pos + 1,
            marcosDaTemporada = m.ChampionSeasonMilestone,
            pontosParaProximoNivel = m.ChampionPointsUntilNextLevel,
        });
    }

    [McpServerTool(Name = "pontuacao_maestria", ReadOnly = true, Idempotent = true)]
    [Description("Pontuação total de maestria do jogador (soma dos níveis), pontos somados e quantos campeões estão em cada faixa de nível.")]
    public static async Task<string> PontuacaoMaestria(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var tScore = lol.PontuacaoMaestriaAsync(j, ct);
        var tTodas = lol.MaestriasAsync(j, ct);
        await Task.WhenAll(tScore, tTodas);
        var todas = tTodas.Result;
        return Saida.Json(new
        {
            j.RiotId,
            pontuacaoTotal = tScore.Result,
            pontosSomados = todas.Sum(m => (long)m.ChampionPoints),
            campeoes = todas.Count,
            nivel10OuMais = todas.Count(m => m.ChampionLevel >= 10),
            nivel5a9 = todas.Count(m => m.ChampionLevel is >= 5 and < 10),
            acimaDe100MilPontos = todas.Count(m => m.ChampionPoints >= 100_000),
        });
    }
}
