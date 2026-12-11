namespace LolScout.MCP.Riot;

/// <summary>Mapeia plataformas (br1, euw1...) para os roteamentos regionais da Riot.</summary>
public static class Regioes
{
    private static readonly Dictionary<string, (string Match, string Account, string TagPadrao)> Mapa =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["br1"] = ("americas", "americas", "BR1"),
            ["na1"] = ("americas", "americas", "NA1"),
            ["la1"] = ("americas", "americas", "LAN"),
            ["la2"] = ("americas", "americas", "LAS"),
            ["oc1"] = ("sea", "americas", "OCE"),
            ["euw1"] = ("europe", "europe", "EUW"),
            ["eun1"] = ("europe", "europe", "EUNE"),
            ["tr1"] = ("europe", "europe", "TR1"),
            ["ru"] = ("europe", "europe", "RU"),
            ["me1"] = ("europe", "europe", "ME1"),
            ["kr"] = ("asia", "asia", "KR1"),
            ["jp1"] = ("asia", "asia", "JP1"),
            ["sg2"] = ("sea", "asia", "SG2"),
            ["tw2"] = ("sea", "asia", "TW2"),
            ["vn2"] = ("sea", "asia", "VN2"),
            ["ph2"] = ("sea", "asia", "PH2"),
            ["th2"] = ("sea", "asia", "TH2"),
        };

    private static readonly Dictionary<string, string> Apelidos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["br"] = "br1", ["na"] = "na1", ["euw"] = "euw1", ["eune"] = "eun1", ["lan"] = "la1",
        ["las"] = "la2", ["oce"] = "oc1", ["tr"] = "tr1", ["jp"] = "jp1", ["me"] = "me1",
    };

    public static IReadOnlyCollection<string> Plataformas => Mapa.Keys;

    public static string Normalizar(string? plataforma, string padrao)
    {
        string p = string.IsNullOrWhiteSpace(plataforma) ? padrao : plataforma.Trim();
        if (Apelidos.TryGetValue(p, out string? real)) p = real;
        if (!Mapa.ContainsKey(p))
        {
            throw new ModelContextProtocol.McpException(
                $"Região '{p}' desconhecida. Use uma destas: {string.Join(", ", Mapa.Keys)}.");
        }
        return p.ToLowerInvariant();
    }

    public static string RegiaoPartidas(string plataforma) => Mapa[plataforma].Match;
    public static string RegiaoContas(string plataforma) => Mapa[plataforma].Account;
    public static string TagPadrao(string plataforma) => Mapa[plataforma].TagPadrao;
}

/// <summary>Riot ID (Nome#TAG).</summary>
public readonly record struct RiotId(string Nome, string Tag)
{
    public override string ToString() => $"{Nome}#{Tag}";

    /// <summary>Aceita "Nome#TAG"; sem "#", usa a tag padrão da região (costuma errar com tags personalizadas).</summary>
    public static RiotId Parse(string texto, string tagPadrao)
    {
        if (string.IsNullOrWhiteSpace(texto))
            throw new ModelContextProtocol.McpException("Informe o Riot ID no formato Nome#TAG.");

        string t = texto.Trim();
        int i = t.LastIndexOf('#');
        if (i < 0) return new RiotId(t, tagPadrao);

        string nome = t[..i].Trim();
        string tag = t[(i + 1)..].Trim();
        if (nome.Length == 0)
            throw new ModelContextProtocol.McpException($"Riot ID inválido: '{texto}'.");
        return new RiotId(nome, tag.Length == 0 ? tagPadrao : tag);
    }

    public static bool TemTag(string texto) => texto.Contains('#');
}
