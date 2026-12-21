<#
.SYNOPSIS
  Forge - backup do PostgreSQL e das chaves de Data Protection (Windows/PowerShell).

.DESCRIPTION
  Gera em backups\:
    forge-db-AAAAMMDD-HHMMSS.sql.gz      dump lógico completo (pg_dump | gzip)
    forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz  chaves usadas para cifrar cookies/tokens

  Requer Docker Desktop em execução e o comando "docker compose" disponível.
  Retenção: remove backups mais antigos que BACKUP_RETENTION_DAYS (padrão 30 dias).

.EXAMPLE
  .\scripts\backup.ps1
#>
[CmdletBinding()]
param(
  [int]$RetentionDays = $(if ($env:BACKUP_RETENTION_DAYS) { [int]$env:BACKUP_RETENTION_DAYS } else { 30 })
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
  throw 'Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente.'
}

New-Item -ItemType Directory -Force -Path 'backups' | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$dbFile = "backups\forge-db-$stamp.sql.gz"
$keysFile = "backups\forge-dpkeys-$stamp.tar.gz"

Write-Host 'Gerando dump do PostgreSQL...'
docker compose exec -T db sh -c "pg_dump --clean --if-exists --no-owner --no-privileges -U `"`$POSTGRES_USER`" -d `"`$POSTGRES_DB`" | gzip -9 > /tmp/forge-backup.sql.gz"
if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar o dump do PostgreSQL (os containers estão em execução?).' }
docker compose cp 'db:/tmp/forge-backup.sql.gz' $dbFile
if ($LASTEXITCODE -ne 0) { throw 'Falha ao copiar o dump para a pasta backups.' }
docker compose exec -T db rm -f /tmp/forge-backup.sql.gz

Write-Host 'Exportando chaves de Data Protection...'
docker compose exec -T api tar czf /tmp/forge-dpkeys.tar.gz -C /app/keys .
if ($LASTEXITCODE -eq 0) {
  docker compose cp 'api:/tmp/forge-dpkeys.tar.gz' $keysFile
  docker compose exec -T api rm -f /tmp/forge-dpkeys.tar.gz
  if (-not (Test-Path $keysFile) -or (Get-Item $keysFile).Length -eq 0) {
    Remove-Item -Force -ErrorAction SilentlyContinue $keysFile
    Write-Warning 'Não foi possível exportar as chaves de Data Protection (o container da API está em execução?).'
  }
} else {
  Write-Warning 'Não foi possível exportar as chaves de Data Protection (o container da API está em execução?).'
}

$cutoff = (Get-Date).AddDays(-$RetentionDays)
Get-ChildItem -Path 'backups' -File -ErrorAction SilentlyContinue |
  Where-Object {
    ($_.Name -like 'forge-db-*.sql.gz' -or $_.Name -like 'forge-dpkeys-*.tar.gz') -and $_.LastWriteTime -lt $cutoff
  } |
  Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host 'Backup concluído:'
Get-Item $dbFile | ForEach-Object { Write-Host ("  {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) }
if (Test-Path $keysFile) {
  Get-Item $keysFile | ForEach-Object { Write-Host ("  {0} ({1:N1} KB)" -f $_.FullName, ($_.Length / 1KB)) }
}
Write-Host 'Guarde os arquivos em local seguro: eles contêm dados pessoais e segredos da aplicação.'
