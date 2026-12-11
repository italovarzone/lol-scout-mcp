namespace LolScout.MCP.Riot;

/// <summary>Estourou o tempo de espera por vaga no limite de requisições da Riot.</summary>
public sealed class LimiteRiotException(TimeSpan espera)
    : Exception($"Limite de requisições da Riot atingido; a próxima vaga abre em {Math.Ceiling(espera.TotalSeconds)}s.")
{
    public TimeSpan Espera { get; } = espera;
}

/// <summary>
/// Janela deslizante com vários limites ao mesmo tempo (ex.: 20/1s e 100/120s), um por host de
/// roteamento — é assim que a Riot conta o limite da aplicação.
/// </summary>
public sealed class RiotRateLimiter
{
    private readonly object _sync = new();
    private readonly TimeProvider _time;
    private List<Janela> _janelas;
    private string _limitesAtuais;

    public RiotRateLimiter(string limites, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _limitesAtuais = limites;
        _janelas = Parse(limites);
    }

    public string LimitesAtuais { get { lock (_sync) return _limitesAtuais; } }

    /// <summary>Troca os limites (ex.: pelo cabeçalho X-App-Rate-Limit) mantendo o histórico recente.</summary>
    public void Atualizar(string? limites)
    {
        if (string.IsNullOrWhiteSpace(limites)) return;
        lock (_sync)
        {
            if (limites == _limitesAtuais) return;
            List<Janela> novas;
            try { novas = Parse(limites); } catch (FormatException) { return; }

            // A janela mais longa guarda o histórico mais completo (cada requisição aparece uma vez em cada janela).
            DateTimeOffset[] historico = _janelas.MaxBy(j => j.Duracao)!.Registros.ToArray();
            DateTimeOffset agora = _time.GetUtcNow();
            foreach (Janela j in novas)
            {
                foreach (DateTimeOffset r in historico.Where(r => agora - r < j.Duracao)) j.Registros.Enqueue(r);
            }
            _janelas = novas;
            _limitesAtuais = limites;
        }
    }

    /// <summary>Quanto falta para a próxima vaga (zero = livre agora).</summary>
    public TimeSpan EsperaAtual()
    {
        lock (_sync) return CalcularEspera(_time.GetUtcNow());
    }

    public async Task AguardarVagaAsync(TimeSpan esperaMaxima, CancellationToken ct)
    {
        TimeSpan esperado = TimeSpan.Zero;
        while (true)
        {
            TimeSpan espera;
            lock (_sync)
            {
                DateTimeOffset agora = _time.GetUtcNow();
                espera = CalcularEspera(agora);
                if (espera <= TimeSpan.Zero)
                {
                    foreach (Janela j in _janelas) j.Registros.Enqueue(agora);
                    return;
                }
            }

            if (esperado + espera > esperaMaxima) throw new LimiteRiotException(espera);
            await Task.Delay(espera, _time, ct);
            esperado += espera;
        }
    }

    private TimeSpan CalcularEspera(DateTimeOffset agora)
    {
        TimeSpan maior = TimeSpan.Zero;
        foreach (Janela j in _janelas)
        {
            while (j.Registros.Count > 0 && agora - j.Registros.Peek() >= j.Duracao) j.Registros.Dequeue();
            if (j.Registros.Count >= j.Limite)
            {
                TimeSpan falta = j.Registros.Peek() + j.Duracao - agora + TimeSpan.FromMilliseconds(50);
                if (falta > maior) maior = falta;
            }
        }
        return maior;
    }

    internal static List<Janela> Parse(string limites)
    {
        var janelas = new List<Janela>();
        foreach (string parte in limites.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] kv = parte.Split(':');
            if (kv.Length != 2 || !int.TryParse(kv[0], out int limite) || !int.TryParse(kv[1], out int segundos)
                || limite <= 0 || segundos <= 0)
                throw new FormatException($"Limite inválido: '{parte}'. Use o formato 20:1,100:120.");
            janelas.Add(new Janela(limite, TimeSpan.FromSeconds(segundos)));
        }
        if (janelas.Count == 0) throw new FormatException("Nenhum limite informado.");
        return janelas;
    }

    internal sealed class Janela(int limite, TimeSpan duracao)
    {
        public int Limite { get; } = limite;
        public TimeSpan Duracao { get; } = duracao;
        public Queue<DateTimeOffset> Registros { get; } = new();
    }
}
