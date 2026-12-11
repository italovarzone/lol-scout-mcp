#!/usr/bin/env bash
# Instala/atualiza o LoL Scout MCP no servidor. Pode rodar quantas vezes quiser:
# Enter mantém o valor atual. Uso:
#   curl -sL https://raw.githubusercontent.com/italovarzone/lol-scout-mcp/main/deploy/instalar.sh | sudo bash
set -euo pipefail

PASTA=/opt/lol-scout-mcp
IMAGEM=ghcr.io/italovarzone/lol-scout-mcp:latest
DOMINIO_PADRAO=mcp-lol.retrovers.com.br
PORTA=5300

verde() { printf '\n\033[1;32m%s\033[0m\n' "$*"; }
amarelo() { printf '\n\033[1;33m%s\033[0m\n' "$*"; }
vermelho() { printf '\n\033[1;31m%s\033[0m\n' "$*"; }
pergunta() { # pergunta "Texto" "valor atual" -> resposta (Enter mantém)
  local r
  if [ -n "$2" ]; then printf '%s [Enter mantém: %s]: ' "$1" "$3" > /dev/tty; else printf '%s: ' "$1" > /dev/tty; fi
  IFS= read -r r < /dev/tty || true
  r="$(echo "$r" | xargs)"
  echo "${r:-$2}"
}
valor_env() { [ -f "$PASTA/.env" ] && grep -E "^$1=" "$PASTA/.env" | tail -1 | cut -d= -f2- | sed "s/^'//; s/'$//" || true; }

[ "$(id -u)" = 0 ] || { vermelho "Rode como root (com sudo)."; exit 1; }
command -v docker > /dev/null || { vermelho "Docker não está instalado neste servidor."; exit 1; }
if docker compose version > /dev/null 2>&1; then COMPOSE="docker compose"
elif command -v docker-compose > /dev/null; then COMPOSE="docker-compose"
else vermelho "Docker Compose não encontrado."; exit 1; fi

mkdir -p "$PASTA" && cd "$PASTA"
rm -f docket-compose.yml docket-compose.yaml

verde "1/5 Configuração"
CHAVE_ATUAL="$(valor_env Riot__ApiKey)"
RIOTID_ATUAL="$(valor_env Riot__RiotIdPadrao)"
TOKEN="$(valor_env Server__AccessToken)"
DOMINIO_ATUAL="$(valor_env DOMINIO)"; DOMINIO_ATUAL="${DOMINIO_ATUAL:-$DOMINIO_PADRAO}"

CHAVE="$(pergunta "Chave da Riot (RGAPI-...)" "$CHAVE_ATUAL" "${CHAVE_ATUAL:0:12}...")"
RIOTID="$(pergunta "Seu Riot ID (Nome#TAG)" "$RIOTID_ATUAL" "$RIOTID_ATUAL")"
DOMINIO="$(pergunta "Domínio" "$DOMINIO_ATUAL" "$DOMINIO_ATUAL")"
[ -n "$CHAVE" ] || { vermelho "A chave da Riot é obrigatória."; exit 1; }
case "$CHAVE" in RGAPI-*) ;; *) amarelo "Atenção: a chave normalmente começa com RGAPI-.";; esac
if [ -n "$TOKEN" ]; then
  NOVO="$(pergunta "Gerar um token de acesso novo? (s/N)" "n" "não")"
  case "$NOVO" in s|S|sim|SIM) TOKEN="";; esac
fi
[ -n "$TOKEN" ] || TOKEN="$(openssl rand -hex 16 2>/dev/null || head -c 16 /dev/urandom | od -An -tx1 | tr -d ' \n')"

cat > .env <<ENV
Riot__ApiKey=$CHAVE
Riot__RiotIdPadrao=$RIOTID
Riot__Plataforma=br1
Server__AccessToken=$TOKEN
Scout__PartidasPorJogador=5
DOMINIO=$DOMINIO
ENV
chmod 600 .env

cat > docker-compose.yml <<YML
services:
  lol-scout-mcp:
    image: $IMAGEM
    container_name: lol_scout_mcp
    restart: unless-stopped
    env_file: .env
    environment:
      - TZ=America/Sao_Paulo
    ports:
      - "127.0.0.1:$PORTA:8080"
    logging:
      driver: json-file
      options:
        max-size: "10m"
        max-file: "3"
YML

verde "2/5 Baixando a imagem"
if ! docker pull "$IMAGEM"; then
  amarelo "Não deu para baixar do GHCR; vou construir a imagem aqui mesmo a partir do código (leva uns 2 minutos)."
  TMP="$(mktemp -d)"
  curl -fsSL https://codeload.github.com/italovarzone/lol-scout-mcp/tar.gz/refs/heads/main | tar xz -C "$TMP"
  docker build -t "$IMAGEM" "$TMP"/lol-scout-mcp-main
  rm -rf "$TMP"
fi

verde "3/5 Subindo o container"
$COMPOSE up -d --force-recreate
for i in $(seq 1 30); do curl -fs "http://127.0.0.1:$PORTA/health" > /dev/null && break; sleep 1; done
curl -fs "http://127.0.0.1:$PORTA/health" > /dev/null || { vermelho "O container não respondeu. Logs:"; docker logs --tail 40 lol_scout_mcp; exit 1; }
echo "Container no ar."

verde "4/5 HTTPS ($DOMINIO)"
OCUPA80="$(ss -ltnp 2>/dev/null | grep -E ':(80|443)\s' || true)"
if echo "$OCUPA80" | grep -q docker-proxy; then
  amarelo "As portas 80/443 são de um container (proxy em Docker). Não mexi nele. Me mande um print disto:"
  docker ps --format '{{.Names}}  {{.Image}}  {{.Ports}}' | grep -E ':(80|443)->' || true
  exit 0
fi

if ! command -v nginx > /dev/null; then
  if [ -z "$OCUPA80" ] && command -v apt-get > /dev/null; then
    echo "Instalando nginx..."
    apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq nginx > /dev/null
  else
    amarelo "Não achei nginx e não sei o que usa as portas 80/443. Me mande um print disto:"
    echo "$OCUPA80"; exit 0
  fi
fi

if [ -d /etc/nginx/sites-available ]; then SITE=/etc/nginx/sites-available/lol-scout; LINK=/etc/nginx/sites-enabled/lol-scout
else SITE=/etc/nginx/conf.d/lol-scout.conf; LINK=""; fi

if [ ! -f "$SITE" ]; then
  cat > "$SITE" <<NGINX
server {
    listen 80;
    server_name $DOMINIO;

    location / {
        proxy_pass http://127.0.0.1:$PORTA;
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_buffering off;
        proxy_cache off;
        proxy_read_timeout 300s;
    }
}
NGINX
  [ -n "$LINK" ] && ln -sf "$SITE" "$LINK"
fi
nginx -t && (systemctl reload nginx 2>/dev/null || nginx -s reload)

if ! command -v certbot > /dev/null && command -v apt-get > /dev/null; then
  echo "Instalando certbot..."
  apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq certbot python3-certbot-nginx > /dev/null
fi
HTTPS=nao
if command -v certbot > /dev/null; then
  if certbot --nginx -d "$DOMINIO" --non-interactive --agree-tos --redirect --keep-until-expiring --register-unsafely-without-email; then
    HTTPS=sim
  else
    amarelo "O certificado falhou. Quase sempre é o DNS de $DOMINIO ainda propagando. Rode este mesmo comando de novo daqui a pouco (só apertar Enter nas perguntas)."
  fi
fi

verde "5/5 Pronto!"
if [ "$HTTPS" = sim ]; then
  echo "URL do conector (claude.ai > Configurações > Conectores > Adicionar conector personalizado):"
  printf '\n\033[1;36m  https://%s/mcp?token=%s\033[0m\n\n' "$DOMINIO" "$TOKEN"
else
  echo "O servidor está no ar, falta só o HTTPS. Token (guarde): $TOKEN"
fi
echo "Para trocar a chave da Riot quando vencer: rode o mesmo comando e cole a chave nova."
