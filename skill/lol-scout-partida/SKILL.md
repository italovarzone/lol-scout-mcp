---
name: "lol-scout-partida"
description: "Use quando o usuário mandar print da tela de carregamento do LoL, pedir 'faz o scout' da partida dele, ou mandar a lista de jogadores da partida: busca os 10 jogadores pelo conector LoL Scout (API da Riot, partida ao vivo) e resume elo, sequência, experiência no campeão, sinais e plano da lane. OP.GG só como plano B."
---

# Scout da partida (LoL Scout + Riot API)

O usuário manda um print da tela de carregamento (ou só pede "faz o scout") e quer saber, em poucos segundos, como estão os 10 jogadores. Ele joga principalmente de Garen no top, no servidor BR, e o Riot ID dele já está configurado no conector. Responda em português do Brasil, casual e direto: a resposta tem que caber na leitura de uma tela de carregamento (1 a 2 minutos).

## Ferramentas

**Fonte principal: conector LoL Scout** (servidor próprio do usuário, API oficial da Riot). As ferramentas têm nomes que terminam em:

- `scout_partida_ao_vivo`: acha a partida ao vivo e devolve os 10 jogadores com Riot ID completo, elo, sequência, sessão de hoje, maestria e desempenho no campeão atual, top maestrias, feitiços, runa, sinais, duos prováveis, bans e elo médio por time. **É a primeira chamada, sempre.**
- `scout_jogadores`: o mesmo scout para uma lista de `{riotId, campeao}` (plano B quando a partida não é achada).
- Para aprofundar em alguém (só se sobrar tempo ou o usuário pedir): `desempenho_com_campeao`, `sequencia_e_forma`, `detectar_duo`, `historico_partidas`, `analise_coaching`, `info_campeao` (traz as dicas oficiais de como jogar contra).
- `status_conector`: só se alguma chamada falhar, para ver se a chave da Riot venceu ou se o limite estourou.

Se as ferramentas estiverem adiadas, carregue de uma vez as que for usar com a busca de ferramentas antes da primeira chamada.

## Passo a passo

1. **Chamar `scout_partida_ao_vivo` sem `riotId`** (usa o Riot ID do usuário). Não espere ler o print para isso: chame logo.
   - Se o usuário disse que é a partida de outra pessoa, passe o Riot ID completo de qualquer jogador visível no print.
2. **Se a partida não for encontrada** (ainda na tela de carregamento, ou o usuário não está nela):
   1. Leia o print: para cada card, nome, campeão, feitiços e time.
   2. Chame `scout_jogadores` com os 10 (`riotId` = nome lido, com `#tag` se aparecer; `campeao` = campeão do card). Nomes sem tag vão com `#BR1` e muitas vezes falham: no fim, peça os tags que faltaram em uma linha.
   3. Se der tempo, sugira tentar `scout_partida_ao_vivo` de novo em 20-30 segundos (é mais completo).
3. **Se vier erro de chave da Riot (401/403/expirada):** diga em uma linha que a chave de desenvolvedor venceu e que é só rodar o comando de instalação no servidor com a chave nova. Depois caia para o plano B (OP.GG).
4. **Se vier aviso de limite de requisições:** use o que veio, marque quem ficou incompleto e diga que repetir em 1-2 minutos completa (o que já veio fica em cache).
5. **Usar o print para conferir e completar:** rota de cada um (o scout ao vivo não diz a rota desta partida). Deduza pelo campeão e pelos feitiços: Smite = selva; Heal/Barrier/Exhaust com atirador = bot; suporte pelo campeão. Compare com `forma.rotaPrincipal`: se for diferente, é autofill.
6. **Responder** no formato abaixo. Não salve nada disso na memória.

## Como ler a saída do scout

Cada jogador vem com:

- `eloSolo` / `soloVitoriasDerrotas` e `eloFlex`: elo, PDL e V/D da temporada.
- `forma`: `sequencia` (V/D, mais recente primeiro), `sequenciaAtual` ("3 derrotas seguidas"), `sessaoAtual` (partidas de hoje encadeadas), `kdaMedio`, `mortesMedia`, `csPorMinMedio`, `rotaPrincipal`, `campeoesRecentes`.
- `noCampeao`: `maestria` (nível, pontos, última vez) e `nasUltimasPartidas` (partidas, taxa de vitória e KDA com esse campeão).
- `topMaestrias`: a pool dele.
- `sinais`: rótulos já calculados pelo servidor com o motivo. Use os rótulos como estão: `tilt?`, `fase ruim`, `embalado`, `smurf?`, `subindo rápido`, `primeira vez?`, `main/OTP`, `experiente no campeão`, `em MD`, `inativo`.
- `duosProvaveis` (na raiz): pares do mesmo time que jogaram juntos em 3+ partidas seguidas.
- `aviso` / `erro`: dados incompletos ou jogador não achado.

Regras:
- Os sinais são indícios, não certezas: escreva "tilt?", "smurf?", "duo provável".
- Não invente números. Campo que não veio = "sem dados". Com menos de 5 partidas em `forma.partidas`, marque "(amostra pequena)".
- Estilo, quando os números deixarem claro: muitas mortes e KDA baixo = agressivo/arriscado; CS/min alto e poucas mortes = farmer/escala.

## Formato da resposta

**Resumo em uma linha:** qual time parece mais forte (compare `eloMedioSolo` e os sinais) e por quê.

**Time inimigo**

| Rota | Jogador | Campeão | Elo | No campeão | Forma | Leitura |
| --- | --- | --- | --- | --- | --- | --- |

**Seu time**

(mesma tabela)

- **No campeão:** pontos de maestria (ex.: "230k") e, se houver, "4 jogos, 75%".
- **Forma:** `sequenciaAtual` + V/D recente (ex.: "3 derrotas seguidas · 2V 3D").
- **Leitura:** os rótulos de `sinais` + autofill (rota diferente da principal) + duo.

**Ameaças:** 2 ou 3 linhas com os jogadores mais perigosos e o porquê (OTP, embalado, elo bem acima).

**Elos fracos:** 1 ou 2 linhas com quem explorar (autofill, primeira vez?, tilt?) e como.

**Sua lane:** o oponente direto do usuário, com o perfil dele. Se o usuário estiver de Garen no top e a skill `garen-matchups` estiver disponível, use-a para o plano do matchup (dificuldade, chave, como trocar, ajuste de build) e junte aqui em 3 a 5 linhas.

**Faltou:** jogadores não encontrados ou incompletos, em uma linha. Omita se não faltou ninguém.

## Plano B: sem o LoL Scout

Use isto só se o conector LoL Scout não estiver disponível ou estiver com a chave vencida.

1. **Conector do OP.GG** (`https://mcp-api.op.gg/mcp`), ferramentas terminadas em `lol_get_summoner_profile` e `lol_list_summoner_matches`. Leia o schema real: a maioria exige `desired_output_fields` (peça só os campos que vai usar). Região `br`. Chame os 10 jogadores na mesma rodada, nunca um por vez. Os Riot IDs vêm do print, então a ordem é: texto colado pelo usuário (multi-search/lobby) > tag visível no print > `#BR1` como tentativa. Aplique as mesmas regras de leitura acima (tilt só com 2+ sinais; smurf? só com poucas ranqueadas + nível baixo + KDA muito alto; duo só com 3+ partidas seguidas no mesmo time).
2. **Sem nenhum conector:** se o usuário colou texto do multi-search do OP.GG, use-o como fonte. Se não, entregue só a leitura do print (composições, feitiços, runas visíveis e o plano de lane) e não invente elo, taxa de vitória nem histórico.
