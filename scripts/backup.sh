#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Forge - backup do PostgreSQL e das chaves de Data Protection.
#
# Uso (a partir da raiz do projeto, com os containers em execução):
#   ./scripts/backup.sh
#
# Gera em backups/:
#   forge-db-AAAAMMDD-HHMMSS.sql.gz      dump lógico completo (pg_dump | gzip)
#   forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz  chaves usadas para cifrar cookies/tokens
#
# Retenção: backups mais antigos que BACKUP_RETENTION_DAYS (padrão 30 dias) são removidos.
# ---------------------------------------------------------------------------
set -euo pipefail
cd "$(dirname "$0")/.."

if ! command -v docker >/dev/null 2>&1; then
  echo "Erro: Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente." >&2
  exit 1
fi

retention_days="${BACKUP_RETENTION_DAYS:-30}"
mkdir -p backups
stamp="$(date +%Y%m%d-%H%M%S)"
db_file="backups/forge-db-${stamp}.sql.gz"
keys_file="backups/forge-dpkeys-${stamp}.tar.gz"
tmp_file="/tmp/forge-backup-${stamp}.sql.gz"

echo "Gerando dump do PostgreSQL..."
docker compose exec -T db sh -c "pg_dump --clean --if-exists --no-owner --no-privileges -U \"\$POSTGRES_USER\" -d \"\$POSTGRES_DB\" | gzip -9 > '${tmp_file}'"
docker compose cp "db:${tmp_file}" "${db_file}"
docker compose exec -T db rm -f "${tmp_file}"

if docker compose exec -T api tar czf - -C /app/keys . >"${keys_file}" 2>/dev/null && [ -s "${keys_file}" ]; then
  echo "Chaves de Data Protection incluídas: ${keys_file}"
else
  rm -f "${keys_file}"
  echo "Aviso: não foi possível exportar as chaves de Data Protection (o container da API está em execução?)." >&2
fi

# Retenção: remove backups antigos.
find backups -maxdepth 1 -type f -name 'forge-db-*.sql.gz' -mtime "+${retention_days}" -delete 2>/dev/null || true
find backups -maxdepth 1 -type f -name 'forge-dpkeys-*.tar.gz' -mtime "+${retention_days}" -delete 2>/dev/null || true

echo "Backup concluído:"
echo "  ${db_file} ($(du -h "${db_file}" | cut -f1))"
[ -f "${keys_file}" ] && echo "  ${keys_file} ($(du -h "${keys_file}" | cut -f1))"
echo "Guarde os arquivos em local seguro: eles contêm dados pessoais e segredos da aplicação."
