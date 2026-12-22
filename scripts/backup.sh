#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# Forge - backup do PostgreSQL e das chaves de Data Protection.
#
# Uso (com os containers em execução):
#   ./scripts/backup.sh
#
# Gera em backups/:
#   forge-db-AAAAMMDD-HHMMSS.sql.gz      dump lógico completo (pg_dump | gzip)
#   forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz  chaves usadas para cifrar cookies/tokens
#
# Retenção: backups mais antigos que BACKUP_RETENTION_DAYS (padrão 30 dias) são removidos.
# ---------------------------------------------------------------------------
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "${script_dir}/.." && pwd)"
compose_file="${root}/docker-compose.yml"
backup_dir="${root}/backups"

if ! command -v docker >/dev/null 2>&1; then
  echo "Erro: Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente." >&2
  exit 1
fi

# Executa o Compose a partir de um diretório neutro com caminhos explícitos:
# algumas versões do Compose falham ao interpretar "%" no diretório atual.
compose() {
  (cd "${TMPDIR:-/tmp}" && docker compose --project-directory "${root}" -f "${compose_file}" "$@")
}

retention_days="${BACKUP_RETENTION_DAYS:-30}"
mkdir -p "${backup_dir}"
stamp="$(date +%Y%m%d-%H%M%S)"
db_file="${backup_dir}/forge-db-${stamp}.sql.gz"
keys_file="${backup_dir}/forge-dpkeys-${stamp}.tar.gz"

echo "Gerando dump do PostgreSQL..."
compose exec -T db sh -c 'pg_dump --clean --if-exists --no-owner --no-privileges -U "$POSTGRES_USER" -d "$POSTGRES_DB" | gzip -9 > /tmp/forge-backup.sql.gz'
compose cp "db:/tmp/forge-backup.sql.gz" "${db_file}"
compose exec -T db rm -f /tmp/forge-backup.sql.gz

# A API roda com filesystem read-only e /tmp em tmpfs: o "docker cp" não enxerga o tmpfs,
# então o tar é transmitido em base64 pelo stdout do exec.
if keys_b64="$(compose exec -T api sh -c 'tar czf - -C /app/keys . | base64' 2>/dev/null)" \
  && [ -n "${keys_b64}" ] \
  && printf '%s' "${keys_b64}" | base64 -d > "${keys_file}" 2>/dev/null \
  && [ -s "${keys_file}" ]; then
  echo "Chaves de Data Protection incluídas: ${keys_file}"
else
  rm -f "${keys_file}"
  echo "Aviso: não foi possível exportar as chaves de Data Protection (o container da API está em execução?)." >&2
fi

# Retenção: remove backups antigos.
find "${backup_dir}" -maxdepth 1 -type f -name 'forge-db-*.sql.gz' -mtime "+${retention_days}" -delete 2>/dev/null || true
find "${backup_dir}" -maxdepth 1 -type f -name 'forge-dpkeys-*.tar.gz' -mtime "+${retention_days}" -delete 2>/dev/null || true

echo "Backup concluído:"
echo "  ${db_file} ($(du -h "${db_file}" | cut -f1))"
[ -f "${keys_file}" ] && echo "  ${keys_file} ($(du -h "${keys_file}" | cut -f1))"
echo "Guarde os arquivos em local seguro: eles contêm dados pessoais e segredos da aplicação."
