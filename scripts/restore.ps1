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
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$composeFile = Join-Path $root 'docker-compose.yml'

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

# Executa o Compose a partir de um diretório neutro com caminhos explícitos:
# algumas versões do Compose falham ao interpretar "%" no diretório atual.
function Invoke-ForgeCompose([string[]]$ComposeArgs) {
  Push-Location ([IO.Path]::GetTempPath())
  try {
    & docker compose --project-directory $root -f $composeFile @ComposeArgs
  } finally {
    Pop-Location
  }
}

Write-Host 'Parando API e interface web...'
Invoke-ForgeCompose @('stop', 'web', 'api') | Out-Null

try {
  Write-Host 'Restaurando o banco de dados...'
  Invoke-ForgeCompose @('cp', $resolved, 'db:/tmp/forge-restore.sql.gz')
  if ($LASTEXITCODE -ne 0) { throw 'Falha ao copiar o backup para o container do PostgreSQL.' }

  if ($resolved.EndsWith('.gz')) {
    Invoke-ForgeCompose @(
      'exec', '-T', 'db', 'sh', '-c',
      'gunzip -c /tmp/forge-restore.sql.gz | psql -q -v ON_ERROR_STOP=1 -U $POSTGRES_USER -d $POSTGRES_DB > /dev/null'
    )
  } else {
    Invoke-ForgeCompose @('cp', $resolved, 'db:/tmp/forge-restore.sql')
    Invoke-ForgeCompose @(
      'exec', '-T', 'db', 'sh', '-c',
      'psql -q -v ON_ERROR_STOP=1 -U $POSTGRES_USER -d $POSTGRES_DB < /tmp/forge-restore.sql > /dev/null'
    )
  }
  if ($LASTEXITCODE -ne 0) { throw 'Falha ao restaurar o banco de dados. Os serviços serão religados; verifique o log do container db.' }
  Invoke-ForgeCompose @('exec', '-T', 'db', 'sh', '-c', 'rm -f /tmp/forge-restore.sql.gz /tmp/forge-restore.sql') | Out-Null
} finally {
  Write-Host 'Religando os serviços...'
  Invoke-ForgeCompose @('start', 'api', 'web') | Out-Null
}

if (Test-Path -LiteralPath $keysFile) {
  Write-Host "Restaurando chaves de Data Protection de $keysFile ..."
  # A API roda com filesystem read-only e /tmp em tmpfs: as chaves são enviadas em base64
  # pelo argumento do sh, sem depender de "docker cp" para dentro do container.
  $keysB64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($keysFile))
  Invoke-ForgeCompose @(
    'exec', '-T', 'api', 'sh', '-c',
    "find /app/keys -mindepth 1 -delete && echo $keysB64 | base64 -d | tar xzf - -C /app/keys"
  )
  if ($LASTEXITCODE -ne 0) { throw 'Falha ao restaurar as chaves de Data Protection.' }
  Invoke-ForgeCompose @('restart', 'api') | Out-Null
  Write-Host 'Chaves restauradas e API reiniciada.'
}

Write-Host 'Restauração concluída. Verifique o acesso em http://localhost:8080 e o log com: docker compose logs --tail=50 api'
