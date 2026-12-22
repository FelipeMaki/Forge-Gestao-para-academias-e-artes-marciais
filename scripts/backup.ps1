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
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$composeFile = Join-Path $root 'docker-compose.yml'
$backupDir = Join-Path $root 'backups'

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
  throw 'Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente.'
}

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

function Get-ForgeComposeOutput([string[]]$ComposeArgs) {
  Push-Location ([IO.Path]::GetTempPath())
  try {
    $output = & docker compose --project-directory $root -f $composeFile @ComposeArgs
    $code = $LASTEXITCODE
    return [pscustomobject]@{ Output = (@($output) -join "`n"); ExitCode = $code }
  } finally {
    Pop-Location
  }
}

New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$dbFile = Join-Path $backupDir "forge-db-$stamp.sql.gz"
$keysFile = Join-Path $backupDir "forge-dpkeys-$stamp.tar.gz"

Write-Host 'Gerando dump do PostgreSQL...'
Invoke-ForgeCompose @(
  'exec', '-T', 'db', 'sh', '-c',
  'pg_dump --clean --if-exists --no-owner --no-privileges -U $POSTGRES_USER -d $POSTGRES_DB | gzip -9 > /tmp/forge-backup.sql.gz'
)
if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar o dump do PostgreSQL (os containers estão em execução?).' }

Invoke-ForgeCompose @('cp', 'db:/tmp/forge-backup.sql.gz', $dbFile)
if ($LASTEXITCODE -ne 0) { throw 'Falha ao copiar o dump para a pasta backups.' }
Invoke-ForgeCompose @('exec', '-T', 'db', 'rm', '-f', '/tmp/forge-backup.sql.gz') | Out-Null

Write-Host 'Exportando chaves de Data Protection...'
# A API roda com filesystem read-only e /tmp em tmpfs: o "docker cp" não enxerga o tmpfs,
# então o tar é transmitido em base64 pelo stdout do exec.
$keysResult = Get-ForgeComposeOutput @('exec', '-T', 'api', 'sh', '-c', 'tar czf - -C /app/keys . | base64')
if ($keysResult.ExitCode -eq 0 -and $keysResult.Output.Trim().Length -gt 0) {
  try {
    [IO.File]::WriteAllBytes($keysFile, [Convert]::FromBase64String($keysResult.Output))
  } catch {
    Remove-Item -Force -ErrorAction SilentlyContinue $keysFile
  }
}
if (-not (Test-Path $keysFile) -or (Get-Item $keysFile).Length -eq 0) {
  Remove-Item -Force -ErrorAction SilentlyContinue $keysFile
  Write-Warning 'Não foi possível exportar as chaves de Data Protection (o container da API está em execução?).'
}

$cutoff = (Get-Date).AddDays(-$RetentionDays)
Get-ChildItem -Path $backupDir -File -ErrorAction SilentlyContinue |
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
