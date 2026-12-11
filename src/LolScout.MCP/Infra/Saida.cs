using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LolScout.MCP.Infra;

/// <summary>Serializa a saída das ferramentas: JSON compacto, sem nulos e com acentos legíveis (menos tokens).</summary>
public static class Saida
{
    public static readonly JsonSerializerOptions Opcoes = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Json(object? valor) => JsonSerializer.Serialize(valor, Opcoes);
}
