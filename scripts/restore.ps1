<#
.SYNOPSIS
  Forge - restauração do PostgreSQL a partir de um backup gerado por backup.ps1 (Windows/PowerShell).

.DESCRIPTION
  Para API e interface web, substitui os objetos do banco (o dump usa --clean --if-exists)
  e religa os serviços. Se existir o arquivo forge-dpkeys-AAAAMMDD-HHMMSS.tar.gz
  correspondente, restaura as chaves de Data Protection e reinicia a API.

.PARAMETER BackupFile
  Caminho do arquivo .sql.gz (ou .sql) gerado por backup.ps1.

.PARAMETER Force
  Não solicita confirmação interativa.

.EXAMPLE
  .\scripts\restore.ps1 -BackupFile .\backups\forge-db-20261221-120000.sql.gz
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)]
  [string]$BackupFile,
  [switch]$Force
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
  throw 'Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente.'
}

if (-not (Test-Path -LiteralPath $BackupFile)) {
  throw "Arquivo de backup não encontrado: $BackupFile"
}
$resolved = (Resolve-Path -LiteralPath $BackupFile).Path

if (-not $Force) {
  Write-Host "ATENÇÃO: a restauração substitui os dados atuais do banco pelos dados de $resolved."
  $answer = Read-Host 'Digite SIM para continuar'
  if ($answer -ne 'SIM') {
    Write-Host 'Restauração cancelada.'
    exit 1
  }
}

$keysFile = $resolved -replace 'forge-db-', 'forge-dpkeys-' -replace '\.sql\.gz$', '.tar.gz'

Write-Host 'Parando API e interface web...'
docker compose stop web api

try {
  Write-Host 'Restaurando o banco de dados...'
  docker compose cp $resolved 'db:/tmp/forge-restore.sql.gz'
  if ($LASTEXITCODE -ne 0) { throw 'Falha ao copiar o backup para o container do PostgreSQL.' }

  $psql = 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
  if ($resolved.EndsWith('.gz')) {
    docker compose exec -T db sh -c "gunzip -c /tmp/forge-restore.sql.gz | $psql"
  } else {
    docker compose cp $resolved 'db:/tmp/forge-restore.sql'
    docker compose exec -T db sh -c "psql -v ON_ERROR_STOP=1 -U `"`$POSTGRES_USER`" -d `"`$POSTGRES_DB`" < /tmp/forge-restore.sql"
  }
  if ($LASTEXITCODE -ne 0) { throw 'Falha ao restaurar o banco de dados. Os serviços serão religados; verifique o log do container db.' }
  docker compose exec -T db sh -c 'rm -f /tmp/forge-restore.sql.gz /tmp/forge-restore.sql'
}
finally {
  Write-Host 'Religando os serviços...'
  docker compose start api web | Out-Null
}

if (Test-Path -LiteralPath $keysFile) {
  Write-Host "Restaurando chaves de Data Protection de $keysFile ..."
  docker compose cp $keysFile 'api:/tmp/forge-dpkeys.tar.gz'
  docker compose exec -T api sh -c 'find /app/keys -mindepth 1 -delete && tar xzf /tmp/forge-dpkeys.tar.gz -C /app/keys && rm -f /tmp/forge-dpkeys.tar.gz'
  docker compose restart api
  Write-Host 'Chaves restauradas e API reiniciada.'
}

Write-Host 'Restauração concluída. Verifique o acesso em http://localhost:8080 e o log com: docker compose logs --tail=50 api'
