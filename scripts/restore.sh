#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Forge - restauração do PostgreSQL a partir de um backup gerado por backup.sh.
#
# Uso (com os containers em execução):
#   ./scripts/restore.sh backups/forge-db-AAAAMMDD-HHMMSS.sql.gz
#   ./scripts/restore.sh backups/forge-db-AAAAMMDD-HHMMSS.sql.gz --yes   # sem confirmação
#
# O script para API e interface web, substitui os objetos do banco (o dump usa
# --clean --if-exists), religa os serviços e, se existir o arquivo
# forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz correspondente, restaura as chaves de
# Data Protection e reinicia a API.
# ---------------------------------------------------------------------------
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "${script_dir}/.." && pwd)"
compose_file="${root}/docker-compose.yml"

if [ $# -lt 1 ]; then
  echo "Uso: $0 backups/forge-db-AAAAMMDD-HHMMSS.sql.gz [--yes]" >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "Erro: Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente." >&2
  exit 1
fi

if [ ! -f "$1" ]; then
  echo "Erro: arquivo de backup não encontrado: $1" >&2
  exit 1
fi

# Caminho absoluto do backup (aceita caminhos relativos à pasta atual).
file="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
assume_yes="${2:-}"
keys_file="${file/forge-db-/forge-dpkeys-}"
keys_file="${keys_file%.sql.gz}.tar.gz"

# Executa o Compose a partir de um diretório neutro com caminhos explícitos:
# algumas versões do Compose falham ao interpretar "%" no diretório atual.
compose() {
  (cd "${TMPDIR:-/tmp}" && docker compose --project-directory "${root}" -f "${compose_file}" "$@")
}

if [ "${assume_yes}" != "--yes" ]; then
  echo "ATENÇÃO: a restauração substitui os dados atuais do banco pelos dados de ${file}."
  read -r -p "Digite SIM para continuar: " answer
  if [ "${answer}" != "SIM" ]; then
    echo "Restauração cancelada."
    exit 1
  fi
fi

restart_services() {
  compose start api web >/dev/null 2>&1 || true
}
trap restart_services EXIT

echo "Parando API e interface web..."
compose stop web api

echo "Restaurando o banco de dados..."
# O backup é enviado pela entrada padrão (stdin) do exec: evita o "docker compose cp"
# com caminhos locais que contêm espaços ou "%" (comuns no Windows/Git Bash).
case "${file}" in
  *.gz)
    compose exec -T db sh -c 'gunzip -c | psql -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" > /dev/null' < "${file}"
    ;;
  *)
    compose exec -T db sh -c 'psql -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" > /dev/null' < "${file}"
    ;;
esac

echo "Religando os serviços..."
compose start api web
trap - EXIT

if [ -f "${keys_file}" ]; then
  echo "Restaurando chaves de Data Protection de ${keys_file}..."
  # A API roda com filesystem read-only e /tmp em tmpfs: as chaves são enviadas em base64
  # pelo argumento do sh, sem depender de "docker cp" para dentro do container.
  keys_b64="$(base64 < "${keys_file}" | tr -d '\r\n')"
  compose exec -T api sh -c "find /app/keys -mindepth 1 -delete && echo '${keys_b64}' | base64 -d | tar xzf - -C /app/keys"
  compose restart api
  echo "Chaves restauradas e API reiniciada."
fi

echo "Restauração concluída. Verifique o acesso em http://localhost:${WEB_PORT:-8080} e o log com: docker compose logs --tail=50 api"
