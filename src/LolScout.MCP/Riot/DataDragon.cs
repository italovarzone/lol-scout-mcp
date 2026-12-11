using System.Globalization;
using System.Text;
using System.Text.Json;
using LolScout.MCP.Configuration;
using LolScout.MCP.Infra;
using Microsoft.Extensions.Options;

namespace LolScout.MCP.Riot;

/// <summary>
/// Dados estáticos do Data Dragon (nomes de campeões, feitiços, runas e detalhes de campeão).
/// Se o Data Dragon estiver fora, as ferramentas seguem funcionando com os IDs numéricos.
/// </summary>
public sealed class DataDragon(HttpClient http, CacheAssincrono cache, IOptions<RiotOptions> options, ILogger<DataDragon> logger)
{
    private const string Base = "https://ddragon.leagueoflegends.com";
    private readonly string _idioma = options.Value.Idioma;

    public sealed record Campeao(int Id, string Chave, string Nome, string Titulo, string[] Tags);

    public sealed record Estaticos(
        string Versao,
        IReadOnlyDictionary<int, Campeao> Campeoes,
        IReadOnlyDictionary<int, string> Feiticos,
        IReadOnlyDictionary<int, string> Runas);

    private static readonly Estaticos Vazio = new("?", new Dictionary<int, Campeao>(), new Dictionary<int, string>(), new Dictionary<int, string>());

    // Depois de uma falha, espera um pouco antes de tentar de novo (não trava toda chamada esperando o Data Dragon).
    private static DateTimeOffset _falhouAte = DateTimeOffset.MinValue;

    public async Task<Estaticos> ObterAsync(CancellationToken ct)
    {
        if (DateTimeOffset.UtcNow < _falhouAte) return Vazio;
        try
        {
            return await cache.ObterAsync("ddragon:estaticos:" + _idioma, TimeSpan.FromHours(6), () => CarregarAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException)
        {
            _falhouAte = DateTimeOffset.UtcNow.AddMinutes(2);
            logger.LogWarning(ex, "Data Dragon indisponível; usando IDs numéricos por 2 minutos.");
            return Vazio;
        }
    }

    public async Task<string> NomeCampeaoAsync(int id, CancellationToken ct) =>
        (await ObterAsync(ct)).Campeoes.TryGetValue(id, out Campeao? c) ? c.Nome : $"Campeão {id}";

    /// <summary>Acha um campeão pelo nome (sem acento, sem espaço, sem caixa: "kaisa", "Kai'Sa", "Nunu").</summary>
    public async Task<Campeao?> AcharCampeaoAsync(string nome, CancellationToken ct)
    {
        Estaticos e = await ObterAsync(ct);
        string alvo = Normalizar(nome);
        if (int.TryParse(nome, out int id) && e.Campeoes.TryGetValue(id, out Campeao? porId)) return porId;
        return e.Campeoes.Values.FirstOrDefault(c => Normalizar(c.Nome) == alvo || Normalizar(c.Chave) == alvo)
            ?? e.Campeoes.Values.FirstOrDefault(c => Normalizar(c.Nome).StartsWith(alvo, StringComparison.Ordinal));
    }

    /// <summary>Detalhes de um campeão: habilidades, dicas de quem joga e de quem enfrenta.</summary>
    public async Task<JsonElement?> DetalhesCampeaoAsync(string chave, CancellationToken ct)
    {
        Estaticos e = await ObterAsync(ct);
        if (e.Versao == "?") return null;
        return await cache.ObterAsync<JsonElement?>($"ddragon:campeao:{_idioma}:{chave}", TimeSpan.FromHours(6), async () =>
        {
            using JsonDocument doc = JsonDocument.Parse(
                await http.GetStringAsync($"{Base}/cdn/{e.Versao}/data/{_idioma}/champion/{chave}.json", ct));
            return doc.RootElement.GetProperty("data").GetProperty(chave).Clone();
        });
    }

    private async Task<Estaticos> CarregarAsync(CancellationToken ct)
    {
        string[] versoes = JsonSerializer.Deserialize<string[]>(await http.GetStringAsync($"{Base}/api/versions.json", ct))!;
        string v = versoes[0];

        var campeoes = new Dictionary<int, Campeao>();
        using (JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync($"{Base}/cdn/{v}/data/{_idioma}/champion.json", ct)))
        {
            foreach (JsonProperty p in doc.RootElement.GetProperty("data").EnumerateObject())
            {
                JsonElement c = p.Value;
                int id = int.Parse(c.GetProperty("key").GetString()!, CultureInfo.InvariantCulture);
                campeoes[id] = new Campeao(id, c.GetProperty("id").GetString()!, c.GetProperty("name").GetString()!,
                    c.GetProperty("title").GetString() ?? "",
                    c.GetProperty("tags").EnumerateArray().Select(t => t.GetString()!).ToArray());
            }
        }

        var feiticos = new Dictionary<int, string>();
        using (JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync($"{Base}/cdn/{v}/data/{_idioma}/summoner.json", ct)))
        {
            foreach (JsonProperty p in doc.RootElement.GetProperty("data").EnumerateObject())
            {
                if (int.TryParse(p.Value.GetProperty("key").GetString(), out int id))
                    feiticos[id] = p.Value.GetProperty("name").GetString()!;
            }
        }

        var runas = new Dictionary<int, string>();
        using (JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync($"{Base}/cdn/{v}/data/{_idioma}/runesReforged.json", ct)))
        {
            foreach (JsonElement arvore in doc.RootElement.EnumerateArray())
            {
                runas[arvore.GetProperty("id").GetInt32()] = arvore.GetProperty("name").GetString()!;
                foreach (JsonElement slot in arvore.GetProperty("slots").EnumerateArray())
                foreach (JsonElement r in slot.GetProperty("runes").EnumerateArray())
                    runas[r.GetProperty("id").GetInt32()] = r.GetProperty("name").GetString()!;
            }
        }

        return new Estaticos(v, campeoes, feiticos, runas);
    }

    public static string Normalizar(string s)
    {
        var sb = new StringBuilder();
        foreach (char ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static string NomeFila(int queueId) => queueId switch
    {
        420 => "Ranqueada Solo/Duo",
        440 => "Ranqueada Flex",
        400 => "Normal (Escolha alternada)",
        430 => "Normal (Às cegas)",
        480 => "Partida Rápida (Swiftplay)",
        490 => "Partida Rápida",
        450 => "ARAM",
        700 => "Clash",
        720 => "Clash ARAM",
        830 or 840 or 850 => "Co-op vs IA",
        870 or 880 or 890 => "Co-op vs IA",
        900 or 1010 or 1900 => "URF / ARURF",
        1700 or 1710 => "Arena",
        2400 => "ARAM: Caos",
        0 => "Personalizada",
        _ => $"Fila {queueId}",
    };

    public static string NomeRota(string? pos) => pos?.ToUpperInvariant() switch
    {
        "TOP" => "Topo",
        "JUNGLE" => "Selva",
        "MIDDLE" or "MID" => "Meio",
        "BOTTOM" or "BOT" => "Atirador (bot)",
        "UTILITY" or "SUPPORT" => "Suporte",
        _ => "?",
    };
}
