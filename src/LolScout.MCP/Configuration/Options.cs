namespace LolScout.MCP.Configuration;

/// <summary>Configuração da API da Riot (seção "Riot", ou variáveis Riot__*).</summary>
public sealed class RiotOptions
{
    public const string SectionName = "Riot";

    /// <summary>Chave da API da Riot (RGAPI-...). Obrigatória.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Plataforma padrão (br1, na1, euw1, kr...). Usada quando a ferramenta não recebe "regiao".</summary>
    public string Plataforma { get; set; } = "br1";

    /// <summary>
    /// Seu Riot ID (ex.: "SeuNick#BR1"). Usado pelo scout da partida ao vivo quando nenhum
    /// jogador é informado: assim basta mandar o print e pedir o scout.
    /// </summary>
    public string? RiotIdPadrao { get; set; }

    /// <summary>
    /// Limites da aplicação no formato da Riot: "20:1,100:120" (20 por segundo e 100 a cada 2 min,
    /// que é o padrão das chaves de desenvolvedor e pessoais). Depois da primeira resposta o servidor
    /// passa a usar o que a Riot devolver no cabeçalho X-App-Rate-Limit.
    /// </summary>
    public string RateLimits { get; set; } = "20:1,100:120";

    /// <summary>Quanto tempo uma chamada pode esperar por vaga no limite antes de desistir (segundos).</summary>
    public int EsperaMaximaSegundos { get; set; } = 25;

    /// <summary>Timeout de cada requisição HTTP à Riot (segundos).</summary>
    public int TimeoutSegundos { get; set; } = 15;

    /// <summary>
    /// Código de verificação do portal de desenvolvedores da Riot, servido em /riot.txt
    /// (a Riot confere esse arquivo ao analisar o pedido de chave).
    /// </summary>
    public string? CodigoVerificacao { get; set; }

    /// <summary>Idioma do Data Dragon (nomes de campeões, feitiços e runas).</summary>
    public string Idioma { get; set; } = "pt_BR";
}

/// <summary>Configuração do scout (seção "Scout").</summary>
public sealed class ScoutOptions
{
    public const string SectionName = "Scout";

    /// <summary>Partidas detalhadas por jogador no scout (cada uma custa 1 requisição na primeira vez).</summary>
    public int PartidasPorJogador { get; set; } = 5;

    /// <summary>Jogadores processados em paralelo.</summary>
    public int Paralelismo { get; set; } = 4;
}

/// <summary>Configuração do servidor (seção "Server").</summary>
public sealed class ServerOptions
{
    public const string SectionName = "Server";

    /// <summary>
    /// Token de acesso ao endpoint /mcp. Aceito como "Authorization: Bearer TOKEN" ou "?token=TOKEN"
    /// na URL (o conector personalizado do claude.ai aceita a URL com o token). Vazio = sem proteção.
    /// </summary>
    public string? AccessToken { get; set; }
}
