# Forge — Gestão para academias e artes marciais

Sistema completo de gestão para academias, com interface em português (pt-BR), valores em BRL e fuso
`America/Sao_Paulo`. O **Forge** reúne cadastro de alunos, turmas e matrículas, mensalidades, pagamentos
presenciais e online (Pix e cartão via **Asaas Checkout**), lembretes automáticos de mensalidade vencida pela
**API oficial do WhatsApp Cloud (Meta)**, controle de equipe com dois perfis e trilha de auditoria.

Identidade visual: grafite + laranja-chama + off-white, wordmark **FORGE** com o conceito de bigorna e faísca,
tipografia **Barlow Condensed** (títulos) + **Inter** (texto).

---

## Sumário

- [Stack e arquitetura](#stack-e-arquitetura)
- [Funcionalidades](#funcionalidades)
- [Perfis e permissões](#perfis-e-permissões)
- [Subindo com Docker (recomendado)](#subindo-com-docker-recomendado)
- [Desenvolvimento local sem Docker](#desenvolvimento-local-sem-docker)
- [Primeiro acesso e credenciais](#primeiro-acesso-e-credenciais)
- [Variáveis de ambiente](#variáveis-de-ambiente)
- [Pagamentos online — Asaas Checkout](#pagamentos-online--asaas-checkout)
- [WhatsApp oficial — Meta Cloud API](#whatsapp-oficial--meta-cloud-api)
- [Backup e restauração](#backup-e-restauração)
- [Testes, lint e CI](#testes-lint-e-ci)
- [Segurança e integridade](#segurança-e-integridade)
- [Estrutura do repositório](#estrutura-do-repositório)
- [Solução de problemas](#solução-de-problemas)

---

## Stack e arquitetura

| Camada | Tecnologia |
| --- | --- |
| Front-end | React 19, TypeScript, Vite 8, Tailwind CSS 4, TanStack Query, React Router, Recharts, Sonner, Radix Dialog |
| API | .NET 10 (ASP.NET Core Minimal APIs), Entity Framework Core 10, Npgsql, ASP.NET Identity |
| Banco | PostgreSQL 18 (relacional + colunas **JSONB** para payloads de auditoria, webhooks, pagamentos e WhatsApp) |
| Produção | Docker Compose: `web` (Nginx unprivileged), `api` (.NET runtime não-root, filesystem read-only) e `db` (PostgreSQL) |
| Testes | Backend: xUnit + `WebApplicationFactory`; Front-end: Vitest + Testing Library |

Não há banco NoSQL nem Redis: a fila de lembretes do WhatsApp e o controle de idempotência de webhooks usam
o próprio PostgreSQL. Os dados não relacionais (payloads recebidos/enviados) ficam em colunas `jsonb`.

Fluxo resumido:

```
Navegador ──▶ Nginx (:8080) ──/api/──▶ API .NET (:8080) ──▶ PostgreSQL (:5432)
                                          │
                                          ├─▶ Asaas API (checkout hospedado + consulta de status)
                                          ├─▶ Meta WhatsApp Cloud API (templates utilitários)
                                          └─▶ BillingAutomationWorker (fila, atraso, janela de envio e reconciliação)
```

---

## Funcionalidades

- **Dashboard**: visão do mês (recebido, em aberto, vencido, taxa de inadimplência), agenda de aulas por dia da
  semana, aniversariantes, últimos pagamentos e status das automações (WhatsApp e pagamentos).
- **Alunos**: cadastro completo com plano, dia de vencimento, modalidades/graduações, responsável (para menores),
  consentimento de WhatsApp (opt-in) e histórico de mensalidades. Inativação preserva o histórico e cancela
  mensalidades e lembretes pendentes.
- **Turmas**: criação e edição com modalidade, instrutor, horários, capacidade e sala; matrícula e remoção de
  alunos com validação de vagas e duplicidade.
- **Mensalidades**: geração mensal idempotente para alunos ativos com plano ativo, registro de pagamento
  presencial (Dinheiro, Transferência, Cartão presencial, Outro), cancelamento (Admin), link de pagamento
  Pix/cartão (Asaas Checkout), sincronização de status, estorno (Admin) e lembretes de WhatsApp manuais.
- **Configurações** (somente Administrador): dados da academia, modalidades, planos, instrutores, equipe,
  WhatsApp, pagamentos e auditoria.
- **Equipe**: criação de acessos (Administrador ou Recepção) com senha inicial forte gerada, redefinição de
  senha com encerramento de sessões antigas e bloqueio de auto-desativação/auto-rebaixamento do último admin.
- **Auditoria**: registro de ações sensíveis com usuário, data/hora (São Paulo), IP e detalhes em JSONB.

---

## Perfis e permissões

Existem apenas dois perfis — **não há login de professor**:

| Área | Administrador | Recepção |
| --- | --- | --- |
| Dashboard, alunos, turmas e matrículas | Sim | Sim |
| Mensalidades: gerar, pagar presencialmente, gerar link, lembrete, sincronizar pagamento | Sim | Sim |
| Cancelar mensalidade e estornar pagamento | Sim | Não |
| Configurações: academia, modalidades, planos, instrutores | Sim | Não |
| Equipe, WhatsApp, Pagamentos e Auditoria | Sim | Não |

A rota `/configuracoes` só é acessível ao Administrador no front-end, e a API aplica as políticas
`AdminOnly` / `AdminOrReception` em cada endpoint.

---

## Subindo com Docker (recomendado)

Pré-requisitos: **Docker Desktop** com Docker Compose v2 (no Windows, a instalação do Docker Desktop exige
aprovação de administrador/UAC).

```powershell
# 1. Crie o arquivo de ambiente a partir do modelo e ajuste as senhas
Copy-Item .env.example .env

# 2. Suba os containers (a API aplica as migrações e cria o admin automaticamente)
docker compose up -d --build

# 3. Acompanhe a subida
docker compose ps
docker compose logs -f api
```

Acesse **http://localhost:8080**. Os dados ficam nos volumes nomeados `forge_pgdata` (PostgreSQL) e
`forge_dpkeys` (chaves de Data Protection) e persistem entre reinícios e reconstruções dos containers.

Comandos úteis:

```powershell
docker compose ps                 # status dos serviços
docker compose logs --tail=100 api
docker compose restart api        # reinicia só a API
docker compose down               # para os containers (mantém os volumes/dados)
docker compose up -d --build      # recompila e sobe após mudanças
```

> **Importante:** não use `docker compose down -v` se quiser preservar os dados — a flag `-v` apaga os volumes.

> **Caminho do projeto com `%` (Windows):** algumas versões do Docker Compose falham com
> `invalid URL escape "% a"` quando o diretório atual contém `%` (por exemplo,
> `...\super projeto 2027 100% atualizado\ckfront`). Nesse caso, crie um *junction* sem `%`/espaços e
> execute os comandos `docker compose` a partir dele (os arquivos continuam sendo os mesmos):
> ```powershell
> New-Item -ItemType Junction -Path C:\forge -Target (Get-Location).Path
> Set-Location C:\forge
> docker compose up -d --build
> ```
> Os scripts em `scripts/` já executam o Compose a partir de um diretório neutro com caminhos explícitos,
> então funcionam mesmo a partir da pasta original.

Os containers `api` e `web` rodam com filesystem somente leitura, `no-new-privileges`, todas as capabilities
removidas e usuários não-root. O Nginx adiciona cabeçalhos de segurança (CSP, HSTS, `X-Frame-Options: DENY`,
`X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `COOP`) e faz proxy de `/api/` para a API.

---

## Desenvolvimento local sem Docker

Pré-requisitos: .NET SDK 10, Node.js 24 e um PostgreSQL acessível (pode ser o container `db` do compose).

```powershell
# Banco de dados (se ainda não estiver rodando)
docker compose up -d db

# API (porta 5080 para bater com o proxy do Vite)
cd backend\Forge.Api
$env:ConnectionStrings__Default = 'Host=localhost;Port=5432;Database=forge;Username=forge;Password=<senha-do-.env>'
$env:ADMIN_EMAIL = 'admin@forge.local'
$env:ADMIN_INITIAL_PASSWORD = '<senha-inicial-forte>'   # a mesma definida no .env
dotnet run --urls http://localhost:5080

# Front-end (em outro terminal)
cd frontend
npm install
npm run dev            # http://localhost:5173, proxy /api -> http://localhost:5080
```

Scripts do front-end: `npm run dev`, `npm run typecheck`, `npm run lint`, `npm run test`, `npm run test:watch`,
`npm run build`.

---

## Primeiro acesso e credenciais

O administrador inicial é criado na primeira subida da API a partir de `ADMIN_EMAIL` e
`ADMIN_INITIAL_PASSWORD`. Com `ADMIN_FORCE_PASSWORD_CHANGE=true` (padrão), o primeiro login exige a definição
de uma nova senha antes de liberar o sistema.

- Usuário admin do `.env.example`: `admin@forge.local` com a senha definida em `ADMIN_INITIAL_PASSWORD`
  (o `.env` local usa uma senha inicial própria, que deve ser trocada no primeiro acesso).
- **Troque a senha no primeiro acesso** e nunca versione o `.env`.
- Com `SEED_DEMO_DATA=true`, também é criado o usuário de demonstração da recepção
  (`DEMO_RECEPTION_EMAIL`, padrão `recepcao@forge.local`) com a senha definida em `DEMO_RECEPTION_PASSWORD`
  (sem troca obrigatória; se a senha não for preenchida, o usuário não é criado e a API registra um aviso),
  além de modalidades, planos, instrutores, alunos, turmas e mensalidades de exemplo. O `.env.example` deixa
  `SEED_DEMO_DATA=false` e `DEMO_RECEPTION_PASSWORD` vazio; use `SEED_DEMO_DATA=false` em produção.

Regras de senha (API e interface): mínimo de 12 caracteres, letra maiúscula, letra minúscula, número,
caractere especial e pelo menos 5 caracteres distintos. Após 5 tentativas erradas a conta fica bloqueada por
15 minutos.

---

## Variáveis de ambiente

Arquivo `.env` na raiz (veja `.env.example`). Segredos nunca são exibidos na interface nem versionados.

| Variável | Descrição | Padrão |
| --- | --- | --- |
| `WEB_PORT` | Porta pública do Nginx no host | `8080` |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Credenciais do PostgreSQL | — |
| `ADMIN_EMAIL`, `ADMIN_INITIAL_PASSWORD` | Administrador criado no primeiro boot | — |
| `ADMIN_FORCE_PASSWORD_CHANGE` | Exige troca de senha no primeiro login | `true` |
| `SEED_DEMO_DATA` | Cria dados e usuário de demonstração | `false` |
| `DEMO_RECEPTION_EMAIL`, `DEMO_RECEPTION_PASSWORD` | Usuário demo da recepção (somente com `SEED_DEMO_DATA=true` e senha preenchida) | `recepcao@forge.local` / vazio |
| `PUBLIC_APP_URL` | URL pública HTTPS usada em links de retorno, link de pagamento e webhooks | `http://localhost:8080` |
| `APP_TIMEZONE` | Fuso para regras de negócio e exibição | `America/Sao_Paulo` |
| `AUTOMATION_INTERVAL_SECONDS` | Intervalo do worker de automação | `60` |
| `PAYMENT_RECONCILE_MINUTES` | Intervalo de reconciliação de checkouts pendentes | `5` |
| `PAYMENT_CHECKOUT_EXPIRY_MINUTES` | Validade dos links de pagamento | `1440` |
| `PAYMENT_PROVIDER` | Provedor online ativo (`Asaas`) | `Asaas` |
| `ASAAS_API_KEY` | Chave de API do Asaas | vazio |
| `ASAAS_BASE_URL` | `https://api-sandbox.asaas.com/v3` (sandbox) ou `https://api.asaas.com/v3` (produção) | sandbox |
| `ASAAS_WEBHOOK_TOKEN` | Token validado no cabeçalho `asaas-access-token` | vazio |
| `WHATSAPP_PHONE_NUMBER_ID` | Phone Number ID do WhatsApp Business | vazio |
| `WHATSAPP_ACCESS_TOKEN` | Token da API (recomendado: usuário do sistema, permanente) | vazio |
| `WHATSAPP_APP_SECRET` | App Secret da Meta, usado para validar `X-Hub-Signature-256` | vazio |
| `WHATSAPP_WEBHOOK_VERIFY_TOKEN` | Token de verificação do webhook (GET) | vazio |
| `WHATSAPP_API_VERSION` | Versão da Graph API | `v27.0` |
| `WHATSAPP_TEMPLATE_NAME` | Template utilitário padrão | `mensalidade_vencida` |
| `WHATSAPP_TEMPLATE_LANGUAGE` | Idioma do template | `pt_BR` |
| `WHATSAPP_SEND_DELAY_MS` | Intervalo entre envios na fila | `300` |

---

## Pagamentos online — Asaas Checkout

O Forge usa checkout **hospedado** do Asaas (Pix e cartão de crédito): nenhum dado de cartão passa pelos
servidores do Forge. O adapter `AsaasPaymentGateway` implementa `IPaymentGateway` e pode ser trocado sem
alterar as regras de cobrança.

### Ativação passo a passo

1. Crie uma conta no Asaas e comece pelo **sandbox** (`https://sandbox.asaas.com`).
2. Gere uma chave de API em **Integrações → Chaves de API**.
3. Preencha no `.env`:
   ```env
   PAYMENT_PROVIDER=Asaas
   ASAAS_API_KEY=sua_chave
   ASAAS_BASE_URL=https://api-sandbox.asaas.com/v3
   ASAAS_WEBHOOK_TOKEN=um_token_longo_e_aleatorio
   PUBLIC_APP_URL=https://forge.suaacademia.com.br
   ```
4. Publique a aplicação em uma URL pública **HTTPS** e reinicie: `docker compose up -d --build`.
   (Webhooks do Asaas não alcançam `localhost`; para testes locais use um túnel HTTPS, como o ngrok ou
   cloudflared, apontando para a porta 8080 e ajuste `PUBLIC_APP_URL`.)
5. No Asaas, em **Integrações → Webhooks**, cadastre:
   - URL: `{PUBLIC_APP_URL}/api/webhooks/payments/asaas`
   - Token: o mesmo valor de `ASAAS_WEBHOOK_TOKEN` (enviado no cabeçalho `asaas-access-token`)
   - Eventos: `CHECKOUT_PAID`, `CHECKOUT_CANCELED`, `CHECKOUT_EXPIRED`, `PAYMENT_RECEIVED`,
     `PAYMENT_CONFIRMED`, `PAYMENT_REFUNDED`, `PAYMENT_DELETED`, `PAYMENT_CANCELLED` (o webhook também aceita
     `CHECKOUT_CANCELLED`).
6. Em **Mensalidades**, abra uma cobrança em aberto, clique em **Gerar link Pix ou cartão**, copie o link
   público (`/api/public/pay/{token}`) e pague no sandbox para validar a confirmação automática.
7. Para produção, troque `ASAAS_BASE_URL` para `https://api.asaas.com/v3`, use a chave de produção e refaça o
   cadastro do webhook na conta de produção.

### Como funciona

- Cada mensalidade em aberto gera uma cobrança e um checkout no Asaas; o Forge guarda o payload em JSONB.
- O link público `/api/public/pay/{token}` redireciona o aluno ao checkout hospedado.
- Retornos do checkout vão para `{PUBLIC_APP_URL}/mensalidades?pagamento=sucesso|cancelado|expirado`.
- A confirmação chega pelo webhook (idempotente, com eventos processados registrados em `ProcessedWebhookEvents`)
  e também por reconciliação periódica (`BillingAutomationWorker`) para checkouts pendentes.
- A página **Configurações → Pagamentos** mostra o ambiente (Sandbox/Produção), o que já está configurado, a
  URL do webhook e o passo a passo, sem exibir segredos.

---

## WhatsApp oficial — Meta Cloud API

Os lembretes usam a **API oficial do WhatsApp Cloud (Meta)**, sem automação por QR Code. A integração só é
considerada configurada quando `WHATSAPP_PHONE_NUMBER_ID`, `WHATSAPP_ACCESS_TOKEN`, `WHATSAPP_APP_SECRET` e
`WHATSAPP_WEBHOOK_VERIFY_TOKEN` estão preenchidos.

### Template

Crie no WhatsApp Manager um template **utilitário** chamado `mensalidade_vencida` (idioma `pt_BR`) com:

- **Corpo** com três variáveis, nesta ordem:
  - `{{1}}` — primeiro nome do aluno
  - `{{2}}` — mês de referência (`MM/aaaa`)
  - `{{3}}` — vencimento (`dd/MM/aaaa`)

  Exemplo de texto: `Olá, {{1}}! Sua mensalidade de {{2}}, com vencimento em {{3}}, está em aberto. Regularize para continuar seus treinos.`
- **Botão de URL dinâmica** apontando para `{PUBLIC_APP_URL}/api/public/pay/{{1}}` — o Forge envia como
  parâmetro do botão o token público do checkout da mensalidade, gerando um link curto de pagamento.

Aguarde a aprovação do template na Meta antes de ativar a automação. Nome e idioma podem ser ajustados em
**Configurações → WhatsApp** (ou por `WHATSAPP_TEMPLATE_NAME` / `WHATSAPP_TEMPLATE_LANGUAGE`).

### Ativação passo a passo

1. Crie um app em [Meta for Developers](https://developers.facebook.com/), adicione o produto **WhatsApp** e
   vincule um número do WhatsApp Business.
2. Crie o template utilitário acima e aguarde a aprovação.
3. Gere um token permanente de **usuário do sistema** com permissão `whatsapp_business_messaging` e copie o
   **Phone Number ID** e o **App Secret** do app.
4. Preencha o `.env` (e ajuste `PUBLIC_APP_URL` para a URL pública HTTPS) e reinicie os containers:
   ```env
   WHATSAPP_PHONE_NUMBER_ID=...
   WHATSAPP_ACCESS_TOKEN=...
   WHATSAPP_APP_SECRET=...
   WHATSAPP_WEBHOOK_VERIFY_TOKEN=um_token_de_verificacao_aleatorio
   WHATSAPP_API_VERSION=v27.0
   WHATSAPP_TEMPLATE_NAME=mensalidade_vencida
   WHATSAPP_TEMPLATE_LANGUAGE=pt_BR
   ```
5. No app da Meta, em **WhatsApp → Configuração → Webhook**:
   - URL de retorno: `{PUBLIC_APP_URL}/api/webhooks/whatsapp`
   - Token de verificação: o mesmo de `WHATSAPP_WEBHOOK_VERIFY_TOKEN`
   - Assine o campo `messages` (a Meta também envia status `sent`, `delivered`, `read`, `failed`, usados para
     atualizar o status de cada lembrete).
6. Em **Configurações → WhatsApp**, use **Testar conexão com a Meta**, ative a automação, escolha os dias de
   atraso (1 a 365, máximo 10), o limite de lembretes por mensalidade (1 a 10), a janela de envio e se envia
   apenas em dias úteis.
7. Garanta que o app tenha o número de telefone do aluno cadastrado com DDI (`+55...`) e o aluno com
   **opt-in de WhatsApp** marcado (o padrão no cadastro é autorizado).

### Regras da automação

- **Lembrete manual** (nos detalhes da mensalidade): exige mensalidade pendente/vencida, aluno ativo, opt-in,
  gateway do WhatsApp configurado e cria/reutiliza um checkout ativo para o link de pagamento.
- **Lembrete automático**: exige gateway do WhatsApp e de pagamentos configurados, automação habilitada em
  Configurações → WhatsApp, aluno ativo com opt-in, mensalidade vencida há um dos dias configurados, limite de
  lembretes não atingido e envio dentro da janela permitida (fuso `America/Sao_Paulo`).
- **Fila e retentativas**: os envios ficam numa fila no PostgreSQL processada pelo `BillingAutomationWorker`.
  Falhas são retentadas com backoff por até 5 tentativas; o status é atualizado pelo webhook (`sent`,
  `delivered`, `read`, `failed`).
- **Opt-out**: respostas recebidas no webhook contendo `SAIR`, `PARAR`, `CANCELAR`, `STOP` ou `DESCADASTRAR`
  desmarcam automaticamente o opt-in do aluno. O webhook POST valida a assinatura `X-Hub-Signature-256`
  (HMAC-SHA256 com `WHATSAPP_APP_SECRET`).
- Exemplo de payload de webhook e de chamada à Meta ficam gravados em JSONB para auditoria.

---

## Backup e restauração

Os scripts ficam em `scripts/` (bash e PowerShell) e gravam em `backups/` (ignorado pelo Git). O backup inclui
o dump lógico do PostgreSQL (`pg_dump --clean --if-exists | gzip`) e as chaves de Data Protection.

```powershell
# Windows / PowerShell (containers em execução)
.\scripts\backup.ps1
.\scripts\restore.ps1 -BackupFile .\backups\forge-db-20261221-120000.sql.gz
```

```bash
# Linux / macOS / Git Bash
chmod +x scripts/backup.sh scripts/restore.sh
./scripts/backup.sh
./scripts/restore.sh backups/forge-db-20261221-120000.sql.gz
```

- A retenção padrão remove backups com mais de 30 dias (`BACKUP_RETENTION_DAYS`).
- A restauração pede confirmação (`--yes` ou `-Force` para pular), para API e interface, restaura o dump,
  religa os serviços e, se existir o `forge-dpkeys-*.tar.gz` correspondente, restaura as chaves e reinicia a
  API.
- Guarde os backups em local seguro: eles contêm dados pessoais e segredos da aplicação.
- As chaves de Data Protection são exportadas/restauradas em base64 pelo `exec` (a API roda com
  filesystem read-only e `/tmp` em `tmpfs`, onde `docker cp` não enxerga arquivos), e o dump é enviado ao
  PostgreSQL pela entrada padrão — assim os scripts funcionam também com espaços ou `%` no caminho.
- O endpoint de saúde é exposto pelo Nginx em `http://localhost:8080/health` (proxy para a API).

---

## Testes, lint e CI

```powershell
# Backend (25 testes: autenticação, CSRF, lockout, rate limit, permissões, alunos/turmas, cobrança,
# webhooks Asaas, WhatsApp, automação, dashboard, gateways e validade de payloads)
cd backend\Forge.Api.Tests
dotnet test

# Front-end (34 testes: helpers de formato, política/gerador de senha, cliente HTTP/CSRF, LoginPage,
# SettingsPage e abas)
cd ..\..\frontend
npm run typecheck
npm run lint
npm run test
npm run build
```

O workflow `.github/workflows/ci.yml` executa em cada push/PR para `main`:

- **Backend**: restore, build em Release (warnings são erros), testes e verificação de pacotes NuGet
  vulneráveis (`dotnet list package --vulnerable --include-transitive`).
- **Front-end**: `npm ci`, `npm audit --audit-level=high`, lint, typecheck, testes e build.
- **Docker**: validação de `docker-compose.yml` com `docker compose config`.

---

## Segurança e integridade

- **Autenticação**: cookie `forge_auth` (`HttpOnly`, `SameSite=Strict`, expiração deslizante de 8h, `Secure`
  automático sob HTTPS) via ASP.NET Identity; endpoints protegidos pela política de fallback (exigem usuário
  autenticado).
- **CSRF**: middleware double-submit — cookie `forge_csrf` + cabeçalho `X-CSRF-Token` em toda requisição
  mutante; o cliente busca `/api/auth/csrf` automaticamente.
- **Senhas**: política forte (12+, maiúscula, minúscula, número, símbolo, 5 caracteres distintos), hash do
  Identity, bloqueio de 5 tentativas por 15 minutos e rate limit de 20 tentativas de login por minuto por IP.
- **Sessões**: alteração de perfil ou desativação de usuário rotaciona o security stamp (invalida cookies
  antigos em até 30s); redefinição de senha encerra sessões antigas; renomear a si mesmo não derruba a própria
  sessão.
- **Autorização**: políticas `AdminOnly` e `AdminOrReception` por endpoint; recepção não acessa configurações,
  equipe, auditoria, cancelamentos ou estornos.
- **Auditoria**: ações sensíveis gravadas com usuário, IP, timestamp e detalhes em JSONB.
- **Segredos**: somente em variáveis de ambiente; `.env` fora do Git; respostas de configurações expõem apenas
  indicadores de presença, nunca os valores.
- **Webhooks**: Asaas valida `asaas-access-token` com comparação em tempo constante; WhatsApp valida
  `X-Hub-Signature-256` (HMAC-SHA256) sobre o corpo bruto; ambos são idempotentes.
- **Cabeçalhos e containers**: CSP restritiva, HSTS, `nosniff`, `X-Frame-Options: DENY`, containers não-root,
  filesystem read-only, `cap_drop: ALL` e `no-new-privileges`.
- **Dependências**: auditoria de NuGet e npm (local e no CI).

---

## Estrutura do repositório

```
.
├── .env.example                 # modelo de variáveis de ambiente
├── docker-compose.yml           # db + api + web com volumes persistentes
├── scripts/                     # backup e restauração (sh e ps1)
├── .github/workflows/ci.yml     # integração contínua
├── backend/
│   ├── Forge.Api/               # API .NET 10 (Minimal APIs, EF Core, Identity, integrações)
│   │   ├── Data/                # AppDbContext, migrações e seed
│   │   ├── Domain/              # entidades
│   │   ├── Features/            # endpoints: Auth, Catalog, Students, Classes, Billing, Dashboard, Settings, Webhooks
│   │   ├── Infrastructure/      # opções, relógio, CSRF, auditoria, validação
│   │   ├── Integrations/        # AsaasPaymentGateway, MetaWhatsAppGateway
│   │   └── Services/            # BillingService, WhatsAppService, worker de automação
│   └── Forge.Api.Tests/         # testes xUnit (WebApplicationFactory + InMemory DB)
└── frontend/
    ├── nginx.conf               # proxy /api, SPA fallback, cabeçalhos de segurança
    └── src/
        ├── auth/                # AuthProvider, contexto e hook
        ├── components/          # AppShell, modais, UI e seções de Configurações
        ├── lib/                 # api, tipos, formatos, senha, status, hooks
        ├── pages/               # Login, troca de senha, Dashboard, Alunos, Turmas, Mensalidades, Configurações
        └── test/                # setup do Vitest
```

### Principais endpoints

- **Auth**: `GET /api/auth/csrf`, `GET /api/auth/session`, `POST /api/auth/login`, `POST /api/auth/logout`,
  `POST /api/auth/change-password`
- **Catálogo**: `/api/modalities`, `/api/plans`, `/api/instructors`
- **Alunos**: `/api/students`, `/api/students/{id}`
- **Turmas**: `/api/classes`, `/api/classes/{id}`, `/api/classes/{id}/enrollments`
- **Financeiro**: `/api/invoices`, `/api/invoices/summary`, `/api/invoices/{id}`, `/api/invoices/generate`,
  `/api/invoices/{id}/pay|checkout|cancel|whatsapp-reminder`, `/api/payments/{id}/sync|refund`
- **Dashboard**: `/api/dashboard`
- **Configurações**: `/api/settings/gym`, `/api/settings/whatsapp`, `/api/settings/whatsapp/test`,
  `/api/settings/payments`, `/api/users`, `/api/users/{id}`, `/api/users/{id}/reset-password`, `/api/audit`
- **Público/Webhooks**: `/health`, `GET /api/public/pay/{token}`,
  `POST /api/webhooks/payments/asaas`, `GET|POST /api/webhooks/whatsapp`

---

## Solução de problemas

- **Docker Desktop não instalado / UAC**: no Windows, a instalação do Docker Desktop exige um administrador.
  Instale com `winget install -e --id Docker.DockerDesktop` em um terminal elevado, reinicie se solicitado e
  aguarde o engine iniciar antes de rodar `docker compose up -d --build`.
- **Webhook não chega**: Asaas e Meta exigem URL pública HTTPS. Ajuste `PUBLIC_APP_URL` e recrie os containers;
  as telas Configurações → Pagamentos e Configurações → WhatsApp exibem a URL exata a cadastrar e avisam quando
  ela aponta para `localhost`.
- **Lembrete não é enviado**: verifique em Configurações → WhatsApp se a integração e os pagamentos estão
  configurados, se a automação está ativa, se o aluno tem opt-in e está ativo, se a mensalidade está vencida
  nos dias escolhidos e se o horário atual está dentro da janela de envio.
- **Link de pagamento não confirma**: confirme `ASAAS_API_KEY`, `ASAAS_BASE_URL` e o webhook com o token
  correto; use **Atualizar** nos detalhes da mensalidade para sincronizar o pagamento manualmente.
- **`docker compose` falha com `invalid URL escape "% a"`**: o diretório atual contém `%`. Use o junction
  descrito na seção [Subindo com Docker](#subindo-com-docker-recomendado) ou execute os scripts de
  `scripts/`, que já contornam o problema.
- **Porta 8080 ocupada**: altere `WEB_PORT` no `.env` e recrie os containers.
- **Login bloqueado**: após 5 tentativas erradas a conta fica bloqueada por 15 minutos; aguarde ou redefina a
  senha com outro administrador em Configurações → Equipe.
