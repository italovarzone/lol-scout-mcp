# LoL Scout MCP

Servidor MCP em C# (.NET 10) que dá ao Claude acesso à API oficial da Riot para fazer **scout da sua
partida de League of Legends**. Você manda o print da tela de carregamento e o Claude devolve, para
cada um dos 10 jogadores: elo, sequência de vitórias/derrotas, sessão de hoje, maestria e desempenho
com o campeão que está jogando, principais campeões e sinais como *tilt?*, *smurf?*, *primeira vez?*,
*main/OTP* e *duo*.

## Como funciona o fluxo do print

1. Você manda o print e pede o scout.
2. O Claude chama `scout_partida_ao_vivo`. Sem nick nenhum, ele usa o seu Riot ID (configurado no
   servidor), acha a partida ao vivo pela API de espectador e pega os 10 jogadores **com o Riot ID
   completo** (nada de adivinhar #tag lendo a imagem).
3. Para cada jogador o servidor busca elo, maestrias e as últimas partidas, e calcula os sinais.
4. Se a partida ainda não aparecer (tela de carregamento muito no começo), o Claude lê os nomes do
   print e chama `scout_jogadores`.

## Ferramentas (29)

| Grupo | Ferramenta | O que faz |
| --- | --- | --- |
| **Scout** | `scout_partida_ao_vivo` | Scout dos 10 jogadores da partida ao vivo, com duos e elo médio por time |
| | `scout_jogadores` | Scout de uma lista de Riot IDs (plano B quando a partida não aparece) |
| | `scout_jogador` | Scout de um jogador, opcionalmente com o campeão |
| | `comparar_jogadores` | Dois jogadores lado a lado (matchup de rota) |
| **Ao vivo** | `partida_ao_vivo` | Partida ao vivo sem scout: jogadores, campeões, feitiços, runas e bans |
| | `partidas_em_destaque` | Partidas em destaque da região |
| **Conta** | `buscar_conta` | Riot ID → PUUID, nível, ícone |
| | `perfil_jogador` | Nível, elos, top maestrias, pontuação de maestria e se está em partida |
| **Ranqueada** | `elo_jogador` | Elo solo/flex, PDL, V/D, MD |
| | `liga_topo` | Ranking de Desafiante / Grão-Mestre / Mestre |
| | `liga_divisao` | Jogadores de uma divisão (ex.: Ouro II) |
| **Maestria** | `maestrias_top` | Pool principal do jogador |
| | `maestria_campeao` | Maestria em um campeão e posição na pool |
| | `pontuacao_maestria` | Pontuação total e faixas de nível |
| **Partidas** | `historico_partidas` | Últimas partidas (filtro por fila e campeão) |
| | `detalhes_partida` | Os 10 jogadores de uma partida com KDA, CS, ouro, dano, visão, itens |
| | `linha_do_tempo_partida` | Ouro/CS/XP aos 10 e 15 min com diferença para o adversário de rota, e eventos |
| **Análise** | `sequencia_e_forma` | Sequência, sessão de hoje, KDA, rota principal, sinais |
| | `desempenho_com_campeao` | Vitórias, KDA, CS/min, dano/min com um campeão nas últimas N partidas |
| | `analise_coaching` | Métricas por rota e pontos de atenção para dicas |
| | `detectar_duo` | Com quem o jogador mais joga junto |
| **Clash** | `clash_jogador`, `clash_time`, `clash_torneios` | Inscrição, time e calendário do Clash |
| **Outros** | `desafios_jogador` | Pontos e destaques de desafios |
| | `status_servidor` | Manutenções e incidentes da região |
| | `rotacao_gratuita` | Campeões gratuitos da semana |
| | `info_campeao` | Habilidades, recargas e dicas oficiais para jogar com e contra |
| | `status_conector` | Diagnóstico (chave, limites, Data Dragon) |

Todas aceitam `regiao` (br1 por padrão) e, onde faz sentido, `riotId` vazio = o seu Riot ID.

### Como os sinais são calculados

Os sinais são indícios, não certezas:

- **tilt?**: só com 2+ sinais juntos: derrotas seguidas, sessão de hoje com mais derrotas que
  vitórias, mortes bem acima da média dele, troca de campeão/rota a cada partida. Só derrotas
  seguidas, sem o resto, vira **fase ruim**.
- **smurf?**: menos de 30 ranqueadas na temporada, conta abaixo do nível 80, KDA ≥ 4 e 60%+ de vitória recente.
- **primeira vez?**: menos de 5 mil pontos de maestria no campeão.
- **main/OTP**: campeão é o nº 1 em maestria e tem 300 mil+ pontos ou metade das partidas recentes.
- **duo**: dois jogadores do mesmo time juntos, do mesmo lado, em 3+ partidas recentes seguidas.
- **sessão de hoje**: partidas encadeadas com até 90 min de intervalo, se a última acabou há menos de 3 h.

## Chave da Riot e limites

Crie a chave em [developer.riotgames.com](https://developer.riotgames.com).

- **Chave de desenvolvedor**: expira a cada 24 h. Serve para testar.
- **Personal API Key** (registre um produto pessoal no portal): não expira. É a indicada para uso contínuo.

As duas permitem **20 requisições por segundo e 100 a cada 2 minutos**. Um scout completo com 5
partidas por jogador usa cerca de 90 requisições na primeira vez. Tudo fica em cache (partidas
terminadas por 24 h), então repetir o scout ou aprofundar em alguém custa pouco. Se o limite
estourar, a ferramenta devolve o que conseguiu e avisa para tentar de novo em 1-2 minutos.

O servidor lê o cabeçalho `X-App-Rate-Limit` da Riot e se ajusta sozinho se você conseguir uma
chave de produção com limite maior.

## Rodando local

```bash
cd src/LolScout.MCP
Riot__ApiKey=RGAPI-... Riot__RiotIdPadrao="SeuNick#BR1" Server__AccessToken=teste dotnet run
```

O endpoint MCP fica em `http://localhost:5000/mcp` (ou na porta que o `dotnet run` mostrar).

Testes:

```bash
dotnet test
```

## Deploy no servidor Linux (Docker)

O GitHub Actions roda os testes, publica a imagem em `ghcr.io/italovarzone/lol-scout-mcp` e faz
o deploy por SSH, igual ao EstetyCloud.MCP.

### 1. No servidor (uma vez)

Jeito mais fácil: uma linha só. O script pergunta a chave da Riot, o seu Riot ID e o domínio,
gera o token, sobe o container, configura nginx + HTTPS e mostra a URL do conector. Para trocar a
chave da Riot quando vencer, rode a mesma linha de novo.

```bash
curl -sL https://raw.githubusercontent.com/italovarzone/lol-scout-mcp/main/deploy/instalar.sh | sudo bash
```

Passo a passo manual, se preferir:

```bash
sudo mkdir -p /opt/lol-scout-mcp && cd /opt/lol-scout-mcp
# copie deploy/docker-compose.yml e deploy/.env.example deste repositório para cá
cp .env.example .env && nano .env   # preencha a chave da Riot, seu Riot ID e o token
openssl rand -hex 32                # use a saída como Server__AccessToken
echo SEU_PAT | docker login ghcr.io -u SEU_USUARIO --password-stdin
docker compose pull && docker compose up -d
curl http://127.0.0.1:5300/health
```

O container escuta só em `127.0.0.1:5300`. Coloque um proxy reverso com HTTPS na frente: há um
exemplo de nginx em `deploy/nginx-lol-scout.conf` (com `proxy_buffering off`, necessário para o
streaming do MCP). Para o certificado: `sudo certbot --nginx -d mcp-lol.seudominio.com`.

Sem GitHub Actions, dá para construir direto no servidor: `docker build -t ghcr.io/italovarzone/lol-scout-mcp:latest .`
na raiz do repositório e depois `docker compose up -d`.

### 2. Segredos do GitHub Actions (Settings → Secrets and variables → Actions)

| Segredo | Valor |
| --- | --- |
| `SSH_HOST` | IP ou domínio do servidor |
| `SSH_USER` | usuário SSH |
| `SSH_PRIVATE_KEY` | chave privada SSH |
| `SSH_PORT` | porta SSH (opcional, padrão 22) |
| `GHCR_USER` / `GHCR_PAT` | usuário e token com `read:packages` para o servidor puxar a imagem |

Sem esses segredos, o workflow só roda os testes e publica a imagem, e pula o deploy.

## Conectando no Claude

claude.ai → **Configurações → Conectores → Adicionar conector personalizado**:

```
https://mcp-lol.seudominio.com/mcp?token=SEU_TOKEN
```

O token também é aceito no cabeçalho `Authorization: Bearer SEU_TOKEN` (Claude Desktop, Claude Code):

```bash
claude mcp add --transport http lol-scout https://mcp-lol.seudominio.com/mcp --header "Authorization: Bearer SEU_TOKEN"
```

Depois é só mandar o print: *"faz o scout dessa partida"*.

## Configuração

| Variável | Padrão | Descrição |
| --- | --- | --- |
| `Riot__ApiKey` | — | Chave da API da Riot (obrigatória) |
| `Riot__RiotIdPadrao` | — | Seu Riot ID, usado quando nenhum nick é informado |
| `Riot__Plataforma` | `br1` | Região padrão |
| `Riot__RateLimits` | `20:1,100:120` | Limites iniciais da chave |
| `Riot__EsperaMaximaSegundos` | `25` | Quanto uma chamada espera por vaga no limite antes de desistir |
| `Riot__Idioma` | `pt_BR` | Idioma dos nomes (Data Dragon) |
| `Scout__PartidasPorJogador` | `5` | Partidas analisadas por jogador no scout |
| `Scout__Paralelismo` | `4` | Jogadores processados ao mesmo tempo |
| `Server__AccessToken` | — | Token do `/mcp`. Vazio deixa o endpoint aberto (só para teste local) |

## Limitações

- A API de espectador só mostra a partida depois que ela é criada no servidor; nos primeiros
  segundos da tela de carregamento pode ainda não aparecer.
- Jogadores com identidade oculta (modo streamer em algumas filas) podem vir sem Riot ID.
- Os sinais são heurísticos e usam poucas partidas para caber no limite da chave.

LoL Scout MCP não é endossado pela Riot Games e não reflete as opiniões da Riot Games ou de qualquer
pessoa oficialmente envolvida na produção ou gestão das propriedades da Riot Games. Riot Games e todas
as propriedades associadas são marcas comerciais ou registradas da Riot Games, Inc.

## Skill do Claude

`skill/lol-scout-partida/SKILL.md` é a skill `/lol-scout-partida` que usa este conector primeiro (OP.GG como plano B). No claude.ai, substitua a skill antiga enviando `skill/lol-scout-partida.zip`.
