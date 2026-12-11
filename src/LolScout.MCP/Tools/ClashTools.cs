using System.ComponentModel;
using LolScout.MCP.Infra;
using LolScout.MCP.Riot;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace LolScout.MCP.Tools;

[McpServerToolType]
public sealed class ClashTools
{
    [McpServerTool(Name = "clash_jogador", ReadOnly = true, Idempotent = true)]
    [Description("Inscrições do jogador no Clash: time, posição e função (capitão ou membro). Use o timeId em clash_time.")]
    public static async Task<string> ClashJogador(
        LolService lol,
        [Description(ContaTools.DescRiotId)] string? riotId = null,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        Jogador j = await lol.ResolverAsync(riotId, regiao, ct);
        var inscricoes = await lol.ClashJogadorAsync(j, ct);
        return Saida.Json(new { j.RiotId, inscricoes = inscricoes.Select(i => new { i.TeamId, posicao = i.Position, funcao = i.Role }),
            observacao = inscricoes.Count == 0 ? "Não está inscrito em nenhum Clash ativo." : null });
    }

    [McpServerTool(Name = "clash_time", ReadOnly = true, Idempotent = true)]
    [Description("Time do Clash: nome, sigla, tier, capitão e jogadores com Riot ID e posição.")]
    public static async Task<string> ClashTime(
        LolService lol,
        [Description("ID do time (vem de clash_jogador)")] string timeId,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        string plat = lol.Plataforma(regiao);
        ClashTeamDto t = await lol.ClashTimeAsync(plat, timeId, ct) ?? throw new McpException("Time do Clash não encontrado.");
        var jogadores = await Task.WhenAll((t.Players ?? []).Select(async p =>
        {
            AccountDto? a = p.Puuid is null ? null : await lol.ContaPorPuuidAsync(p.Puuid, plat, ct);
            return new { riotId = a is null ? null : $"{a.GameName}#{a.TagLine}", posicao = p.Position, funcao = p.Role };
        }));
        return Saida.Json(new { t.Id, nome = t.Name, sigla = t.Abbreviation, t.Tier, torneioId = t.TournamentId, jogadores });
    }

    [McpServerTool(Name = "clash_torneios", ReadOnly = true, Idempotent = true)]
    [Description("Torneios de Clash ativos e próximos: nome, abertura das inscrições e início de cada fase.")]
    public static async Task<string> ClashTorneios(
        LolService lol,
        [Description(ContaTools.DescRegiao)] string? regiao = null,
        CancellationToken ct = default)
    {
        var torneios = await lol.ClashTorneiosAsync(lol.Plataforma(regiao), ct);
        static string D(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd HH:mm 'UTC'");
        return Saida.Json(new
        {
            torneios = torneios.Select(t => new
            {
                t.Id, nome = t.NameKey, dia = t.NameKeySecondary,
                fases = t.Schedule?.Select(s => new { inscricoes = D(s.RegistrationTime), inicio = D(s.StartTime), cancelada = s.Cancelled ? true : (bool?)null }),
            }),
            observacao = torneios.Count == 0 ? "Nenhum Clash agendado agora." : null,
        });
    }
}
