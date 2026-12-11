using System.Security.Cryptography;
using System.Text;
using LolScout.MCP.Configuration;
using Microsoft.Extensions.Options;

namespace LolScout.MCP.Infra;

/// <summary>
/// Protege o /mcp com um token fixo: "Authorization: Bearer TOKEN" ou "?token=TOKEN".
/// O claude.ai aceita conector personalizado sem OAuth, então o token na URL é o caminho mais simples.
/// </summary>
public sealed class TokenDeAcessoMiddleware(RequestDelegate next, IOptions<ServerOptions> options, ILogger<TokenDeAcessoMiddleware> logger)
{
    private readonly byte[]? _token = string.IsNullOrWhiteSpace(options.Value.AccessToken)
        ? null : Encoding.UTF8.GetBytes(options.Value.AccessToken.Trim());

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (_token is null || !ctx.Request.Path.StartsWithSegments("/mcp"))
        {
            await next(ctx);
            return;
        }

        string? recebido = ctx.Request.Query["token"].FirstOrDefault();
        string? auth = ctx.Request.Headers.Authorization.FirstOrDefault();
        if (recebido is null && auth is not null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            recebido = auth["Bearer ".Length..].Trim();

        if (recebido is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recebido), _token))
        {
            await next(ctx);
            return;
        }

        logger.LogWarning("Acesso negado ao /mcp de {Ip}", ctx.Connection.RemoteIpAddress);
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsync("Token de acesso inválido.");
    }
}
