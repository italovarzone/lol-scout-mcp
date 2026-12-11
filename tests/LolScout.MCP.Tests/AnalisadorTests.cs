using LolScout.MCP.Analysis;
using LolScout.MCP.Riot;

namespace LolScout.MCP.Tests;

public class AnalisadorTests
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 11, 22, 0, 0, TimeSpan.Zero);

    private static ResumoPartida P(int horasAtras, bool vitoria, int mortes = 4, string campeao = "Garen", string rota = "Topo", double minutos = 30, bool remake = false) =>
        new($"BR1_{horasAtras}{vitoria}{mortes}", Agora.AddHours(-horasAtras), 420, campeao, 86, rota, vitoria, 5, mortes, 5,
            Analisador.Kda(5, mortes, 5), 7, minutos, remake);

    [Fact]
    public void Sequencia_atual_conta_a_partir_da_mais_recente_e_ignora_remake()
    {
        var forma = Analisador.CalcularForma([P(1, false), P(0, false, remake: true, minutos: 3), P(2, false), P(3, true), P(4, false)], Agora);

        Assert.Equal(4, forma.Partidas);
        Assert.Equal("D D V D", forma.Sequencia);
        Assert.Equal("2 derrotas seguidas", forma.SequenciaAtual);
        Assert.False(forma.SequenciaAtualVitoria);
    }

    [Fact]
    public void Sessao_para_quando_ha_intervalo_grande()
    {
        // 1h, 2h (encadeadas) e 10h atrás (outra sessão)
        var forma = Analisador.CalcularForma([P(1, true), P(2, false), P(10, true)], Agora);
        Assert.NotNull(forma.SessaoAtual);
        Assert.Equal(2, forma.SessaoAtual!.Partidas);
    }

    [Fact]
    public void Sem_sessao_se_a_ultima_partida_foi_ha_muito_tempo()
    {
        var forma = Analisador.CalcularForma([P(5, true), P(6, false)], Agora);
        Assert.Null(forma.SessaoAtual);
    }

    [Fact]
    public void Tres_derrotas_sem_outros_sinais_e_fase_ruim_nao_tilt()
    {
        // Derrotas espaçadas (sem sessão atual) e mortes normais.
        var partidas = new[] { P(5, false), P(20, false), P(40, false), P(60, true), P(80, true) };
        var forma = Analisador.CalcularForma(partidas, Agora);
        var sinais = Analisador.Sinais(forma, null, 300, null, null, [], partidas);

        Assert.Contains(sinais, s => s.Rotulo == "fase ruim");
        Assert.DoesNotContain(sinais, s => s.Rotulo == "tilt?");
    }

    [Fact]
    public void Derrotas_na_sessao_com_mortes_altas_marcam_tilt()
    {
        var partidas = new[]
        {
            P(0, false, mortes: 11), P(1, false, mortes: 10), P(2, false, mortes: 9),
            P(30, true, mortes: 3), P(40, true, mortes: 2), P(50, true, mortes: 3), P(60, true, mortes: 2),
        };
        var forma = Analisador.CalcularForma(partidas, Agora);
        var sinais = Analisador.Sinais(forma, null, 300, null, null, [], partidas);

        Sinal tilt = Assert.Single(sinais, s => s.Rotulo == "tilt?");
        Assert.Contains("3 derrotas seguidas", tilt.Motivo);
    }

    [Fact]
    public void Smurf_exige_poucas_ranqueadas_nivel_baixo_e_desempenho_alto()
    {
        var partidas = Enumerable.Range(0, 6).Select(i => P(i * 5 + 5, true, mortes: 1)).ToArray();
        var forma = Analisador.CalcularForma(partidas, Agora);
        var solo = new LeagueEntryDto(null, "RANKED_SOLO_5x5", "GOLD", "II", null, 40, 9, 2, false, false, false, false, null);

        Assert.Contains(Analisador.Sinais(forma, solo, 45, null, null, [], partidas), s => s.Rotulo == "smurf?");
        // Conta de nível alto: não é smurf.
        Assert.DoesNotContain(Analisador.Sinais(forma, solo, 400, null, null, [], partidas), s => s.Rotulo == "smurf?");
    }

    [Fact]
    public void Primeira_vez_e_main_pelo_campeao_atual()
    {
        var forma = Analisador.CalcularForma([P(1, true)], Agora);
        var pouca = new ChampionMasteryDto("x", 86, 2, 1200, 0, 0, 0, 0, 0, 0);
        Assert.Contains(Analisador.Sinais(forma, null, 200, pouca, 86, [], []), s => s.Rotulo == "primeira vez?");
        Assert.Contains(Analisador.Sinais(forma, null, 200, null, 86, [], []), s => s.Rotulo == "primeira vez?");

        var muita = new ChampionMasteryDto("x", 86, 40, 650_000, 0, 0, 0, 0, 0, 0);
        Assert.Contains(Analisador.Sinais(forma, null, 200, muita, 86, [muita], []), s => s.Rotulo == "main/OTP");
    }

    [Fact]
    public void Duo_precisa_de_partidas_seguidas_no_mesmo_time()
    {
        var a = Enumerable.Range(0, 5).Select(i => Fabrica.Partida($"BR1_{i}", Agora.AddHours(-i),
            [("a", 100, 86, true), ("b", 100, 103, true), ("c", 200, 122, false)])).ToList();
        // c esteve em todas, mas no time inimigo: não é duo.
        var duos = Analisador.DetectarDuos([("A#1", "a", 100, a), ("B#1", "b", 100, a), ("C#1", "c", 100, a)]);

        var duo = Assert.Single(duos);
        Assert.Equal(("A#1", "B#1"), (duo.JogadorA, duo.JogadorB));
        Assert.Equal(5, duo.Seguidas);
    }

    [Theory]
    [InlineData("GOLD", "II", 50, "Ouro II 50 PDL")]
    [InlineData("MASTER", "I", 120, "Mestre 120 PDL")]
    public void Texto_do_elo(string tier, string div, int pdl, string esperado) =>
        Assert.Equal(esperado, Analisador.TextoElo(new LeagueEntryDto(null, "RANKED_SOLO_5x5", tier, div, null, pdl, 1, 1, false, false, false, false, null)));

    [Fact]
    public void Media_de_elo_volta_para_texto()
    {
        int ouro2 = Analisador.PontuacaoElo(new LeagueEntryDto(null, "", "GOLD", "II", null, 0, 0, 0, false, false, false, false, null))!.Value;
        Assert.Equal("Ouro II", Analisador.TextoPontuacao(ouro2 + 30));
    }

    [Theory]
    [InlineData("Fulano#BR1", "Fulano", "BR1")]
    [InlineData("Nome com espaço # abc", "Nome com espaço", "abc")]
    [InlineData("SemTag", "SemTag", "BR1")]
    [InlineData("a#b#c", "a#b", "c")]
    public void Parse_do_riot_id(string texto, string nome, string tag)
    {
        RiotId id = RiotId.Parse(texto, "BR1");
        Assert.Equal((nome, tag), (id.Nome, id.Tag));
    }

    [Theory]
    [InlineData("solo", 420)]
    [InlineData("Flex", 440)]
    [InlineData("todas", null)]
    [InlineData("1700", 1700)]
    public void Parse_da_fila(string fila, int? esperado) => Assert.Equal(esperado, LolService.ParseFila(fila));
}
