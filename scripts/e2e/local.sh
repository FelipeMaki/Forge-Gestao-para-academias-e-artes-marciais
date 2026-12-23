#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Forge - executa smoke + Playwright em uma stack Docker descartável (Linux/macOS/Git Bash).
#
# Uso:
#   ./scripts/e2e/local.sh              # porta 8081: smoke + Playwright
#   E2E_LOCAL_PORT=8090 ./scripts/e2e/local.sh
#   E2E_SKIP_PLAYWRIGHT=1 ./scripts/e2e/local.sh   # apenas smoke
#
# Sobe uma cópia isolada da stack (projeto "forge-e2e", volumes "forge_e2e_*", rede própria),
# com um .env.e2e temporário e credenciais aleatórias. Ao final (inclusive em falha), executa
# "docker compose down -v" e remove o .env.e2e. A stack local ("forge", porta 8080) não é tocada.
# ---------------------------------------------------------------------------
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "${script_dir}/../.." && pwd)"
compose_file="${root}/docker-compose.yml"
env_file="${root}/.env.e2e"
port="${E2E_LOCAL_PORT:-8081}"
skip_playwright="${E2E_SKIP_PLAYWRIGHT:-0}"
admin_email="admin@forge.local"
reception_email="recepcao@forge.local"

if ! command -v docker >/dev/null 2>&1; then
  echo "Erro: Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente." >&2
  exit 1
fi
if ! command -v node >/dev/null 2>&1; then
  echo "Erro: Node.js 24+ não encontrado no PATH. Necessário para o smoke test." >&2
  exit 1
fi
if [ "${skip_playwright}" != "1" ]; then
  if ! command -v npm >/dev/null 2>&1; then
    echo "Erro: npm não encontrado no PATH (use E2E_SKIP_PLAYWRIGHT=1 para rodar só o smoke)." >&2
    exit 1
  fi
  if [ ! -d "${root}/frontend/node_modules" ]; then
    echo "Erro: dependências do front-end não instaladas. Execute 'npm ci' em frontend (ou use E2E_SKIP_PLAYWRIGHT=1)." >&2
    exit 1
  fi
fi

random_string() {
  local length="$1"
  LC_ALL=C tr -dc 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789' </dev/urandom | head -c "${length}" || true
}

new_password() {
  # 20 caracteres com maiúscula, minúscula, número e símbolo (atende à política de senha).
  printf 'Fg7!%s' "$(random_string 16)"
}

db_password="$(new_password)"
admin_password="$(new_password)"
reception_password="$(new_password)"
asaas_webhook_token="e2e-asaas-$(random_string 24)"
whatsapp_app_secret="e2e-whatsapp-$(random_string 24)"
whatsapp_verify_token="e2e-verify-$(random_string 24)"

export FORGE_PROJECT_NAME="forge-e2e"
export FORGE_ENV_FILE=".env.e2e"
export FORGE_PGDATA_VOLUME="forge_e2e_pgdata"
export FORGE_DPKEYS_VOLUME="forge_e2e_dpkeys"
export FORGE_NETWORK="forge_e2e_internal"
export WEB_PORT="${port}"
export POSTGRES_DB="forge"
export POSTGRES_USER="forge"
export POSTGRES_PASSWORD="${db_password}"

base_url="http://localhost:${port}"

# Executa o Compose a partir de um diretório neutro com caminhos explícitos:
# algumas versões do Compose falham ao interpretar "%" no diretório atual.
compose() {
  (cd "${TMPDIR:-/tmp}" && docker compose --project-directory "${root}" -f "${compose_file}" --env-file "${env_file}" "$@")
}

cleanup() {
  local status=$?
  if [ "${status}" -ne 0 ]; then
    echo "Falha detectada; exibindo logs da stack descartável..." >&2
    compose ps >&2 || true
    compose logs --no-color --tail=150 >&2 || true
  fi
  if [ -f "${env_file}" ]; then
    echo "Derrubando a stack descartável e removendo volumes..."
    compose down -v --remove-orphans >/dev/null 2>&1 || true
    rm -f "${env_file}"
  fi
  exit "${status}"
}
trap cleanup EXIT

cat > "${env_file}" <<EOF
WEB_PORT=${port}
POSTGRES_DB=forge
POSTGRES_USER=forge
POSTGRES_PASSWORD=${db_password}
ADMIN_EMAIL=${admin_email}
ADMIN_INITIAL_PASSWORD=${admin_password}
ADMIN_FORCE_PASSWORD_CHANGE=false
SEED_DEMO_DATA=true
DEMO_RECEPTION_EMAIL=${reception_email}
DEMO_RECEPTION_PASSWORD=${reception_password}
PUBLIC_APP_URL=${base_url}
ASPNETCORE_ENVIRONMENT=Production
APP_TIMEZONE=America/Sao_Paulo
TRUSTED_PROXIES=172.16.0.0/12,10.0.0.0/8,192.168.0.0/16,127.0.0.1/8,::1/128
COOKIE_SECURE=same-as-request
AUTOMATION_INTERVAL_SECONDS=60
PAYMENT_RECONCILE_MINUTES=5
PAYMENT_CHECKOUT_EXPIRY_MINUTES=1440
WHATSAPP_SEND_DELAY_MS=300
PAYMENT_PROVIDER=Asaas
ASAAS_API_KEY=
ASAAS_BASE_URL=https://api-sandbox.asaas.com/v3
ASAAS_WEBHOOK_TOKEN=${asaas_webhook_token}
WHATSAPP_PHONE_NUMBER_ID=
WHATSAPP_ACCESS_TOKEN=
WHATSAPP_APP_SECRET=${whatsapp_app_secret}
WHATSAPP_WEBHOOK_VERIFY_TOKEN=${whatsapp_verify_token}
WHATSAPP_API_VERSION=v27.0
WHATSAPP_TEMPLATE_NAME=mensalidade_vencida
WHATSAPP_TEMPLATE_LANGUAGE=pt_BR
EOF

echo "Subindo a stack descartável forge-e2e em ${base_url} (a stack local 'forge' não é alterada)..."
compose up -d --build

echo "Aguardando /health ficar saudável..."
healthy=0
for _ in $(seq 1 80); do
  if curl -fsS "${base_url}/health" >/dev/null 2>&1; then
    healthy=1
    break
  fi
  sleep 2
done
if [ "${healthy}" != "1" ]; then
  echo "Erro: a stack descartável não ficou saudável em ${base_url}/health dentro do tempo esperado." >&2
  exit 1
fi
echo "Stack descartável saudável em ${base_url}/health."

export E2E_BASE_URL="${base_url}"
export E2E_ADMIN_EMAIL="${admin_email}"
export E2E_ADMIN_PASSWORD="${admin_password}"
export E2E_RECEPTION_EMAIL="${reception_email}"
export E2E_RECEPTION_PASSWORD="${reception_password}"
export E2E_ASAAS_WEBHOOK_TOKEN="${asaas_webhook_token}"
export E2E_WHATSAPP_APP_SECRET="${whatsapp_app_secret}"

echo "Executando smoke test da API..."
node "${root}/scripts/e2e/smoke.mjs"

if [ "${skip_playwright}" != "1" ]; then
  echo "Executando suíte Playwright (frontend)..."
  (cd "${root}/frontend" && npm run e2e)
else
  echo "Playwright ignorado (E2E_SKIP_PLAYWRIGHT=1)."
fi

echo "E2E descartável concluído com sucesso."
