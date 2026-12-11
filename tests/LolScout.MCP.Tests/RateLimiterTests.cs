using LolScout.MCP.Riot;
using Microsoft.Extensions.Time.Testing;

namespace LolScout.MCP.Tests;

public class RateLimiterTests
{
    [Fact]
    public async Task Respeita_a_janela_curta_e_a_longa()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var l = new RiotRateLimiter("2:1,3:10", time);

        await l.AguardarVagaAsync(TimeSpan.Zero, default);
        await l.AguardarVagaAsync(TimeSpan.Zero, default);
        Assert.True(l.EsperaAtual() > TimeSpan.Zero);            // 2 por segundo esgotado

        time.Advance(TimeSpan.FromSeconds(1.1));
        await l.AguardarVagaAsync(TimeSpan.Zero, default);       // 3ª ok
        time.Advance(TimeSpan.FromSeconds(1.1));
        Assert.True(l.EsperaAtual() > TimeSpan.FromSeconds(7));   // 3 a cada 10s esgotado

        await Assert.ThrowsAsync<LimiteRiotException>(() => l.AguardarVagaAsync(TimeSpan.FromSeconds(1), default));
    }

    [Fact]
    public async Task Atualizar_pelo_cabecalho_mantem_historico()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var l = new RiotRateLimiter("100:1", time);
        await l.AguardarVagaAsync(TimeSpan.Zero, default);
        await l.AguardarVagaAsync(TimeSpan.Zero, default);

        l.Atualizar("2:1");
        Assert.Equal("2:1", l.LimitesAtuais);
        Assert.True(l.EsperaAtual() > TimeSpan.Zero);
    }

    [Fact]
    public void Limite_invalido_falha() => Assert.Throws<FormatException>(() => new RiotRateLimiter("abc"));
}
