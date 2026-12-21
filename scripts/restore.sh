#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Forge - restauração do PostgreSQL a partir de um backup gerado por backup.sh.
#
# Uso (a partir da raiz do projeto, com os containers em execução):
#   ./scripts/restore.sh backups/forge-db-AAAAMMDD-HHMMSS.sql.gz
#   ./scripts/restore.sh backups/forge-db-AAAAMMDD-HHMMSS.sql.gz --yes   # sem confirmação
#
# O script para API e interface web, substitui os objetos do banco (o dump usa
# --clean --if-exists), religa os serviços e, se existir o arquivo
# forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz correspondente, restaura as chaves de
# Data Protection e reinicia a API.
# ---------------------------------------------------------------------------
set -euo pipefail
cd "$(dirname "$0")/.."

if [ $# -lt 1 ]; then
  echo "Uso: $0 backups/forge-db-AAAAMMDD-HHMMSS.sql.gz [--yes]" >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "Erro: Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente." >&2
  exit 1
fi

file="$1"
assume_yes="${2:-}"
if [ ! -f "${file}" ]; then
  echo "Erro: arquivo de backup não encontrado: ${file}" >&2
  exit 1
fi

keys_file="${file/forge-db-/forge-dpkeys-}"
keys_file="${keys_file%.sql.gz}.tar.gz"

if [ "${assume_yes}" != "--yes" ]; then
  echo "ATENÇÃO: a restauração substitui os dados atuais do banco pelos dados de ${file}."
  read -r -p "Digite SIM para continuar: " answer
  if [ "${answer}" != "SIM" ]; then
    echo "Restauração cancelada."
    exit 1
  fi
fi

restart_services() {
  docker compose start api web >/dev/null 2>&1 || true
}
trap restart_services EXIT

echo "Parando API e interface web..."
docker compose stop web api

echo "Restaurando o banco de dados..."
case "${file}" in
  *.gz)
    docker compose exec -T db sh -c 'gunzip -c | psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' <"${file}"
    ;;
  *)
    docker compose exec -T db sh -c 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' <"${file}"
    ;;
esac

echo "Religando os serviços..."
docker compose start api web
trap - EXIT

if [ -f "${keys_file}" ]; then
  echo "Restaurando chaves de Data Protection de ${keys_file}..."
  docker compose cp "${keys_file}" "api:/tmp/forge-dpkeys.tar.gz"
  docker compose exec -T api sh -c 'find /app/keys -mindepth 1 -delete && tar xzf /tmp/forge-dpkeys.tar.gz -C /app/keys && rm -f /tmp/forge-dpkeys.tar.gz'
  docker compose restart api
  echo "Chaves restauradas e API reiniciada."
fi

echo "Restauração concluída. Verifique o acesso em http://localhost:${WEB_PORT:-8080} e o log com: docker compose logs --tail=50 api"
