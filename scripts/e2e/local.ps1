<#
.SYNOPSIS
  Forge - executa smoke + Playwright em uma stack Docker descartável (Windows/PowerShell).

.DESCRIPTION
  Sobe uma cópia isolada da stack (projeto "forge-e2e", volumes "forge_e2e_*", rede própria
  e porta 8081 por padrão), com um arquivo .env.e2e temporário e credenciais aleatórias.
  Executa scripts/e2e/smoke.mjs e a suíte Playwright do front-end contra essa stack e,
  ao final (inclusive em caso de falha), derruba os containers e remove os volumes com
  "docker compose down -v" e apaga o .env.e2e.

  A stack local padrão ("forge", porta 8080, volumes forge_pgdata/forge_dpkeys) não é tocada.

.PARAMETER Port
  Porta pública do Nginx na stack descartável (padrão: 8081).

.PARAMETER SkipPlaywright
  Executa apenas o smoke da API (não exige node_modules/Chromium do front-end).

.EXAMPLE
  .\scripts\e2e\local.ps1

.EXAMPLE
  .\scripts\e2e\local.ps1 -Port 8090 -SkipPlaywright
#>
[CmdletBinding()]
param(
  [ValidateRange(1, 65535)]
  [int]$Port = 8081,
  [switch]$SkipPlaywright
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$composeFile = Join-Path $root 'docker-compose.yml'
$envFile = Join-Path $root '.env.e2e'
$adminEmail = 'admin@forge.local'
$receptionEmail = 'recepcao@forge.local'

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
  throw 'Docker CLI não encontrado no PATH. Instale o Docker Desktop e tente novamente.'
}
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
  throw 'Node.js 24+ não encontrado no PATH. Necessário para o smoke test (scripts/e2e/smoke.mjs).'
}
if (-not $SkipPlaywright) {
  if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {
    throw 'npm não encontrado no PATH. Necessário para a suíte Playwright (use -SkipPlaywright para rodar só o smoke).'
  }
  if (-not (Test-Path (Join-Path $root 'frontend\node_modules'))) {
    throw 'Dependências do front-end não instaladas. Execute "npm ci" em frontend e tente novamente (ou use -SkipPlaywright).'
  }
}
if (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue) {
  $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
  if ($listener) {
    throw "A porta $Port já está em uso. Escolha outra porta com -Port ou libere a porta antes de rodar."
  }
}

$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()

function Get-ForgeRandomUInt32 {
  $bytes = [byte[]]::new(4)
  $rng.GetBytes($bytes)
  return [BitConverter]::ToUInt32($bytes, 0)
}

function New-ForgeRandomString {
  param([int]$Length, [string]$Alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789')
  $chars = [char[]]::new($Length)
  for ($i = 0; $i -lt $Length; $i++) {
    $value = Get-ForgeRandomUInt32
    $index = [int]($value % [uint32]$Alphabet.Length)
    $chars[$i] = $Alphabet[$index]
  }
  return -join $chars
}

function New-ForgePassword {
  $upper = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
  $lower = 'abcdefghijkmnopqrstuvwxyz'
  $digits = '23456789'
  $symbols = '!@%&*-_+=?'
  $all = $upper + $lower + $digits + $symbols
  $chars = [System.Collections.Generic.List[char]]::new()
  $chars.Add($upper[[int]((Get-ForgeRandomUInt32) % [uint32]$upper.Length)])
  $chars.Add($lower[[int]((Get-ForgeRandomUInt32) % [uint32]$lower.Length)])
  $chars.Add($digits[[int]((Get-ForgeRandomUInt32) % [uint32]$digits.Length)])
  $chars.Add($symbols[[int]((Get-ForgeRandomUInt32) % [uint32]$symbols.Length)])
  for ($i = 4; $i -lt 24; $i++) {
    $chars.Add($all[[int]((Get-ForgeRandomUInt32) % [uint32]$all.Length)])
  }
  for ($i = $chars.Count - 1; $i -gt 0; $i--) {
    $value = Get-ForgeRandomUInt32
    $j = [int]($value % [uint32]($i + 1))
    $tmp = $chars[$i]
    $chars[$i] = $chars[$j]
    $chars[$j] = $tmp
  }
  return -join $chars
}

$dbPassword = New-ForgePassword
$adminPassword = New-ForgePassword
$receptionPassword = New-ForgePassword
$asaasWebhookToken = 'e2e-asaas-' + (New-ForgeRandomString -Length 24)
$whatsappAppSecret = 'e2e-whatsapp-' + (New-ForgeRandomString -Length 24)
$whatsappVerifyToken = 'e2e-verify-' + (New-ForgeRandomString -Length 24)

# Executa o Compose a partir de um diretório neutro com caminhos explícitos:
# algumas versões do Compose falham ao interpretar "%" no diretório atual.
function Invoke-ForgeE2ECompose([string[]]$ComposeArgs) {
  Push-Location ([IO.Path]::GetTempPath())
  try {
    & docker compose --project-directory $root -f $composeFile --env-file $envFile @ComposeArgs
  } finally {
    Pop-Location
  }
}

$savedEnv = @{}
$overrides = [ordered]@{
  WEB_PORT = [string]$Port
  POSTGRES_DB = 'forge'
  POSTGRES_USER = 'forge'
  POSTGRES_PASSWORD = $dbPassword
  FORGE_PROJECT_NAME = 'forge-e2e'
  FORGE_ENV_FILE = '.env.e2e'
  FORGE_PGDATA_VOLUME = 'forge_e2e_pgdata'
  FORGE_DPKEYS_VOLUME = 'forge_e2e_dpkeys'
  FORGE_NETWORK = 'forge_e2e_internal'
  E2E_BASE_URL = "http://localhost:$Port"
  E2E_ADMIN_EMAIL = $adminEmail
  E2E_ADMIN_PASSWORD = $adminPassword
  E2E_RECEPTION_EMAIL = $receptionEmail
  E2E_RECEPTION_PASSWORD = $receptionPassword
  E2E_ASAAS_WEBHOOK_TOKEN = $asaasWebhookToken
  E2E_WHATSAPP_APP_SECRET = $whatsappAppSecret
}
foreach ($key in $overrides.Keys) {
  $savedEnv[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
  [Environment]::SetEnvironmentVariable($key, [string]$overrides[$key], 'Process')
}

$envLines = @(
  "WEB_PORT=$Port"
  'POSTGRES_DB=forge'
  'POSTGRES_USER=forge'
  "POSTGRES_PASSWORD=$dbPassword"
  "ADMIN_EMAIL=$adminEmail"
  "ADMIN_INITIAL_PASSWORD=$adminPassword"
  'ADMIN_FORCE_PASSWORD_CHANGE=false'
  'SEED_DEMO_DATA=true'
  "DEMO_RECEPTION_EMAIL=$receptionEmail"
  "DEMO_RECEPTION_PASSWORD=$receptionPassword"
  "PUBLIC_APP_URL=http://localhost:$Port"
  'ASPNETCORE_ENVIRONMENT=Production'
  'APP_TIMEZONE=America/Sao_Paulo'
  'TRUSTED_PROXIES=172.16.0.0/12,10.0.0.0/8,192.168.0.0/16,127.0.0.1/8,::1/128'
  'COOKIE_SECURE=same-as-request'
  'AUTOMATION_INTERVAL_SECONDS=60'
  'PAYMENT_RECONCILE_MINUTES=5'
  'PAYMENT_CHECKOUT_EXPIRY_MINUTES=1440'
  'WHATSAPP_SEND_DELAY_MS=300'
  'PAYMENT_PROVIDER=Asaas'
  'ASAAS_API_KEY='
  'ASAAS_BASE_URL=https://api-sandbox.asaas.com/v3'
  "ASAAS_WEBHOOK_TOKEN=$asaasWebhookToken"
  'WHATSAPP_PHONE_NUMBER_ID='
  'WHATSAPP_ACCESS_TOKEN='
  "WHATSAPP_APP_SECRET=$whatsappAppSecret"
  "WHATSAPP_WEBHOOK_VERIFY_TOKEN=$whatsappVerifyToken"
  'WHATSAPP_API_VERSION=v27.0'
  'WHATSAPP_TEMPLATE_NAME=mensalidade_vencida'
  'WHATSAPP_TEMPLATE_LANGUAGE=pt_BR'
)

$envWritten = $false
$baseUrl = "http://localhost:$Port"
try {
  [IO.File]::WriteAllText($envFile, (($envLines -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
  $envWritten = $true

  Write-Host "Subindo a stack descartável forge-e2e em $baseUrl (a stack local 'forge' não é alterada)..."
  Invoke-ForgeE2ECompose @('up', '-d', '--build')
  if ($LASTEXITCODE -ne 0) {
    throw 'Falha ao subir a stack descartável com docker compose up -d --build.'
  }

  Write-Host 'Aguardando /health ficar saudável...'
  $deadline = (Get-Date).AddMinutes(4)
  $healthy = $false
  while (-not $healthy) {
    try {
      $response = Invoke-WebRequest -Uri "$baseUrl/health" -UseBasicParsing -TimeoutSec 5
      if ($response.StatusCode -eq 200) { $healthy = $true; break }
    } catch {
      # ainda subindo
    }
    if ((Get-Date) -gt $deadline) {
      throw "A stack descartável não ficou saudável em $baseUrl/health dentro do tempo esperado."
    }
    Start-Sleep -Seconds 2
  }
  Write-Host "Stack descartável saudável em $baseUrl/health."

  Push-Location $root
  try {
    Write-Host 'Executando smoke test da API...'
    & node (Join-Path $root 'scripts\e2e\smoke.mjs')
    if ($LASTEXITCODE -ne 0) {
      throw 'Smoke test da API falhou.'
    }

    if (-not $SkipPlaywright) {
      Write-Host 'Executando suíte Playwright (frontend)...'
      Push-Location (Join-Path $root 'frontend')
      try {
        & npm run e2e
        if ($LASTEXITCODE -ne 0) {
          throw 'Suíte Playwright falhou.'
        }
      } finally {
        Pop-Location
      }
    } else {
      Write-Host 'Playwright ignorado (-SkipPlaywright).'
    }
  } finally {
    Pop-Location
  }

  Write-Host 'E2E descartável concluído com sucesso.'
} catch {
  Write-Host 'Falha detectada; exibindo logs da stack descartável...' -ForegroundColor Yellow
  try {
    Invoke-ForgeE2ECompose @('ps')
    Invoke-ForgeE2ECompose @('logs', '--no-color', '--tail=150')
  } catch {
    # melhor esforço
  }
  throw
} finally {
  if ($envWritten) {
    Write-Host 'Derrubando a stack descartável e removendo volumes...'
    try {
      Invoke-ForgeE2ECompose @('down', '-v', '--remove-orphans') | Out-Null
    } catch {
      Write-Warning "Falha ao derrubar a stack descartável: $($_.Exception.Message)"
    }
    Remove-Item -LiteralPath $envFile -Force -ErrorAction SilentlyContinue
  }
  foreach ($key in $savedEnv.Keys) {
    [Environment]::SetEnvironmentVariable($key, $savedEnv[$key], 'Process')
  }
  $rng.Dispose()
}
