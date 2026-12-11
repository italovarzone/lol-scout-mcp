using Microsoft.Extensions.Caching.Memory;

namespace LolScout.MCP.Infra;

/// <summary>
/// Cache de tarefas: duas ferramentas pedindo a mesma partida ao mesmo tempo (comum em duo)
/// disparam uma única requisição. Falhas não ficam em cache.
/// </summary>
public sealed class CacheAssincrono(IMemoryCache cache)
{
    private readonly object _sync = new();

    public async Task<T> ObterAsync<T>(string chave, TimeSpan ttl, Func<Task<T>> fabrica)
    {
        if (ttl <= TimeSpan.Zero) return await fabrica();

        Lazy<Task<object?>> lazy;
        lock (_sync)
        {
            lazy = cache.GetOrCreate(chave, e =>
            {
                e.AbsoluteExpirationRelativeToNow = ttl;
                e.Size = 1;
                return new Lazy<Task<object?>>(async () => await fabrica());
            })!;
        }

        try
        {
            return (T)(await lazy.Value)!;
        }
        catch
        {
            lock (_sync)
            {
                if (cache.TryGetValue(chave, out Lazy<Task<object?>>? atual) && ReferenceEquals(atual, lazy))
                    cache.Remove(chave);
            }
            throw;
        }
    }
}
