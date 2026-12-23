# Forge — Gestão para academias e artes marciais

Sistema completo de gestão para academias, com interface em português (pt-BR), valores em BRL e fuso
`America/Sao_Paulo`. O **Forge** reúne cadastro de alunos, turmas e matrículas, mensalidades, cobrança via
**Pix gerado localmente** (BR Code EMV + QR Code, sem gateway ou API bancária), registro de pagamentos
presenciais, lembretes automáticos e manuais de mensalidade pelo **WhatsApp Cloud API (Meta)** e controle de
equipe com dois perfis e trilha de auditoria.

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
- [Cobrança via Pix e pagamentos](#cobrança-via-pix-e-pagamentos)
- [WhatsApp oficial — Meta Cloud API](#whatsapp-oficial--meta-cloud-api)
- [Backup e restauração](#backup-e-restauração)
- [Testes, lint e CI](#testes-lint-e-ci)
- [Segurança e integridade](#segurança-e-integridade)
- [Checklist de produção](#checklist-de-produção)
- [Estrutura do repositório](#estrutura-do-repositório)
- [Solução de problemas](#solução-de-problemas)

---

## Stack e arquitetura

| Camada | Tecnologia |
| --- | --- |
| Front-end | React 19, TypeScript, Vite 8, Tailwind CSS 4, TanStack Query, React Router, Recharts, Sonner, Radix Dialog |
| API | .NET 10 (ASP.NET Core Minimal APIs), Entity Framework Core 10, Npgsql, ASP.NET Identity |
| Banco | PostgreSQL 18 (relacional + colunas **JSONB** para payloads de auditoria, webhooks e WhatsApp) |
| Cobrança | Pix BR Code (EMV) + CRC16 + QR Code PNG gerados na própria API (`QRCoder`); sem gateway de pagamento |
| Produção | Docker Compose: `web` (Nginx unprivileged), `api` (.NET runtime não-root, filesystem read-only) e `db` (PostgreSQL) |
| Testes | Backend: xUnit + `WebApplicationFactory` (InMemory e PostgreSQL real); Front-end: Vitest + Testing Library; E2E: smoke em Node 24 e Playwright |

Não há banco NoSQL, Redis nem gateway de pagamento externo: a fila de lembretes do WhatsApp e o controle de
idempotência de webhooks usam o próprio PostgreSQL, e o Pix é montado localmente a partir da chave cadastrada
pela academia. Os dados não relacionais (payloads recebidos/enviados) ficam em colunas `jsonb`.

Fluxo resumido:

```
Navegador ──▶ Nginx (:8080) ──/api/──▶ API .NET (:8080) ──▶ PostgreSQL (:5432)
                                          │
                                          ├─▶ Pix local (BR Code EMV + CRC16 + QR Code PNG, sem API externa)
                                          ├─▶ Meta WhatsApp Cloud API (mídia do QR Code + template utilitário)
                                          └─▶ BillingAutomationWorker (fila, atraso, janela de envio e retentativas)
```

---

## Funcionalidades

- **Dashboard**: visão do mês (recebido, em aberto, vencido, taxa de inadimplência), agenda de aulas por dia da
  semana, aniversariantes, últimos pagamentos e indicadores do WhatsApp (lembretes do mês, entregues e se a
  integração + chave Pix estão configuradas).
- **Alunos**: cadastro completo com plano, dia de vencimento, modalidades/graduações, responsável (para menores),
  consentimento de WhatsApp (opt-in) e histórico de mensalidades. A lista traz a ação **Cobrar no WhatsApp** em
  **Ações** (e no card mobile): envia imediatamente a cobrança da mensalidade pendente mais antiga pelo template
  oficial, com o QR Code Pix no cabeçalho; fica desabilitada para aluno inativo ou sem opt-in. Inativação preserva
  o histórico e cancela mensalidades e lembretes pendentes.
- **Turmas**: criação e edição com modalidade, instrutor, horários, capacidade e sala; matrícula e remoção de
  alunos com validação de vagas e duplicidade.
- **Mensalidades**: geração mensal idempotente para alunos ativos com plano ativo; QR Code Pix e Pix copia e cola
  gerados localmente nos detalhes da cobrança em aberto; registro de pagamento com **forma de pagamento
  obrigatória** (Dinheiro, Pix, Cartão de crédito, Cartão de débito, Transferência ou Outro); cancelamento
  (Admin); **Desfazer pagamento** (Admin) que marca o pagamento como **Desfeito** e reabre a mensalidade como
  pendente; lembretes de WhatsApp manuais (inclusive pela lista de alunos).
- **Configurações** (somente Administrador): dados da academia, modalidades, planos, instrutores, equipe,
  WhatsApp, **Cobrança** (chave Pix) e auditoria. Modalidades e planos sem alunos, turmas ou mensalidades
  vinculados podem ser excluídos definitivamente (com confirmação e auditoria); quando há vínculos, a API responde
  `409` e orienta a inativar o item para preservar o histórico.
- **Equipe**: criação de acessos (Administrador ou Recepção) com senha inicial forte gerada, redefinição de
  senha com encerramento de sessões antigas e bloqueio de auto-desativação/auto-rebaixamento do último admin.
- **Auditoria**: registro de ações sensíveis com usuário, data/hora (São Paulo), IP e detalhes em JSONB.

---

## Perfis e permissões

Existem apenas dois perfis — **não há login de professor**:

| Área | Administrador | Recepção |
| --- | --- | --- |
| Dashboard, alunos, turmas e matrículas | Sim | Sim |
| Mensalidades: gerar, registrar pagamento, lembrete no WhatsApp, cobrar aluno no WhatsApp | Sim | Sim |
| Cancelar mensalidade e desfazer pagamento | Sim | Não |
| Configurações: academia, modalidades, planos, instrutores | Sim | Não |
| Equipe, WhatsApp, Cobrança (chave Pix) e Auditoria | Sim | Não |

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

O `docker-compose.yml` aceita variáveis opcionais para isolar instâncias ou testes sem alterar a stack padrão:
`FORGE_PROJECT_NAME` (padrão `forge`), `FORGE_ENV_FILE` (`.env`), `FORGE_PGDATA_VOLUME` (`forge_pgdata`),
`FORGE_DPKEYS_VOLUME` (`forge_dpkeys`) e `FORGE_NETWORK` (`forge_internal`). O script
`scripts/e2e/local.ps1`/`local.sh` usa esses parâmetros para subir uma stack descartável na porta 8081 sem
tocar na stack local nem nos volumes `forge_pgdata`/`forge_dpkeys`.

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
`npm run build`, `npm run e2e` e `npm run e2e:install` (Playwright).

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
  além de modalidades, planos, instrutores, alunos, turmas, mensalidades e pagamentos de exemplo (com formas de
  pagamento manuais, como Pix). O `.env.example` deixa `SEED_DEMO_DATA=false` e `DEMO_RECEPTION_PASSWORD` vazio;
  use `SEED_DEMO_DATA=false` em produção.

Regras de senha (API e interface): mínimo de 12 caracteres, letra maiúscula, letra minúscula, número,
caractere especial e pelo menos 5 caracteres distintos. Após 5 tentativas erradas a conta fica bloqueada por
15 minutos.

---

## Variáveis de ambiente

Arquivo `.env` na raiz (veja `.env.example`). Segredos nunca são exibidos na interface nem versionados. Não há
variáveis de gateway de pagamento (`ASAAS_*` / `PAYMENT_*`): a chave Pix é cadastrada na própria interface.

| Variável | Descrição | Padrão |
| --- | --- | --- |
| `WEB_PORT` | Porta pública do Nginx no host | `8080` |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Credenciais do PostgreSQL | — |
| `ADMIN_EMAIL`, `ADMIN_INITIAL_PASSWORD` | Administrador criado no primeiro boot | — |
| `ADMIN_FORCE_PASSWORD_CHANGE` | Exige troca de senha no primeiro login | `true` |
| `SEED_DEMO_DATA` | Cria dados e usuário de demonstração | `false` |
| `DEMO_RECEPTION_EMAIL`, `DEMO_RECEPTION_PASSWORD` | Usuário demo da recepção (somente com `SEED_DEMO_DATA=true` e senha preenchida) | `recepcao@forge.local` / vazio |
| `PUBLIC_APP_URL` | URL pública HTTPS da aplicação, usada como referência para configurar o webhook do WhatsApp na Meta (`{PUBLIC_APP_URL}/api/webhooks/whatsapp`) | `http://localhost:8080` |
| `APP_TIMEZONE` | Fuso para regras de negócio e exibição | `America/Sao_Paulo` |
| `TRUSTED_PROXIES` | Redes/IPs confiáveis para `X-Forwarded-For`/`X-Forwarded-Proto` (CIDRs separados por vírgula); fora delas os cabeçalhos são ignorados | Redes privadas + loopback |
| `COOKIE_SECURE` | `Secure` nos cookies de sessão/CSRF: `always` (atrás de HTTPS), `none` ou `same-as-request` | `same-as-request` |
| `AUTOMATION_INTERVAL_SECONDS` | Intervalo do worker de automação | `60` |
| `WHATSAPP_PHONE_NUMBER_ID` | Phone Number ID do WhatsApp Business | vazio |
| `WHATSAPP_ACCESS_TOKEN` | Token da API (recomendado: usuário do sistema, permanente) | vazio |
| `WHATSAPP_APP_SECRET` | App Secret da Meta, usado para validar `X-Hub-Signature-256` | vazio |
| `WHATSAPP_WEBHOOK_VERIFY_TOKEN` | Token de verificação do webhook (GET) | vazio |
| `WHATSAPP_API_VERSION` | Versão da Graph API | `v27.0` |
| `WHATSAPP_TEMPLATE_NAME` | Template utilitário padrão | `mensalidade_vencida` |
| `WHATSAPP_TEMPLATE_LANGUAGE` | Idioma do template | `pt_BR` |
| `WHATSAPP_SEND_DELAY_MS` | Intervalo entre envios na fila | `300` |

---

## Cobrança via Pix e pagamentos

O Forge **não integra gateway ou API de pagamento**. A cobrança via Pix é montada localmente a partir da chave
Pix da própria academia, e o pagamento é confirmado manualmente pela recepção quando o aluno paga (presencial ou
por Pix). Nenhum dado de cartão ou credencial bancária passa ou é armazenado no sistema.

### Configuração da chave Pix

Em **Configurações → Cobrança** (somente Administrador), preencha:

- **Tipo de chave**: `CPF`, `CNPJ`, `E-mail`, `Telefone` ou `Chave aleatória` (`cpf`, `cnpj`, `email`, `phone`,
  `random`);
- **Chave Pix**, **Nome do recebedor** (até 60 caracteres) e **Cidade do recebedor** (até 40 caracteres).

A API valida e normaliza a chave conforme o tipo (CPF/CNPJ só dígitos, e-mail em minúsculas, telefone em
E.164 com `+`, chave aleatória de 16 a 77 caracteres) e grava em `GymSettings` (`PixKeyType`, `PixKey`,
`PixHolderName`, `PixCity`). A tela mostra uma **pré-visualização** (payload BR Code sem valor e QR Code PNG em
data URL) e permite **limpar a configuração** (com confirmação). Salvar dados parcialmente/inválidos retorna
`400`; limpar tudo (campos nulos/vazios) remove a configuração. Cada alteração gera auditoria
`settings.billing_update`.

Endpoints: `GET /api/settings/billing` (retorna `pixKeyType`, `pixKey`, `pixHolderName`, `pixCity`,
`configured` e `preview: { payload, qrCodeDataUrl }`) e `PUT /api/settings/billing`.

### Como o Pix é gerado

- A API monta o payload **BR Code (EMV)** com a chave cadastrada (`00`, `26` com `br.gov.bcb.pix`, `52`, `53`
  moeda `986`, `54` valor opcional, `58` `BR`, `59` recebedor, `60` cidade, `62` com `05` identificador da
  cobrança), finaliza com `6304` e o **CRC16** em hexadecimal maiúsculo.
- Para cada mensalidade, o identificador (`txId`) é `FORGE` + 20 caracteres hex do ID da cobrança, e o valor da
  mensalidade é incluído no campo `54`.
- O **QR Code PNG** é renderizado localmente (`QRCoder`, correção de erro M) e devolvido como data URL para a
  interface; no envio pelo WhatsApp, o PNG é enviado à Meta pela Media API.
- Os detalhes da mensalidade retornam `pixConfigured` e `pix: { payload, qrCodeDataUrl }` somente enquanto a
  mensalidade está pendente e a chave Pix está configurada (mensalidades pagas ou canceladas retornam
  `pix: null`). A listagem/detalhe calcula o status exibido como **Vencida** quando pendente e com vencimento
  passado.
- A migração `RemoveAsaasAddPix` remove as colunas de checkout/online de `Payments` e adiciona as colunas Pix em
  `GymSettings`; pagamentos já confirmados permanecem no histórico.

### Registro manual de pagamento

- Em **Mensalidades → Detalhes**, enquanto a mensalidade está pendente/vencida, a recepção registra o pagamento
  escolhendo obrigatoriamente uma **forma de pagamento** entre: **Dinheiro, Pix, Cartão de crédito, Cartão de
  débito, Transferência ou Outro**. A API rejeita método ausente ou não aceito com `400`.
- Podem ser informados data do pagamento (padrão hoje) e observação (até 500 caracteres). O pagamento é criado
  como `Confirmed`, a mensalidade fica `Paid` e os lembretes na fila são cancelados.
- **Desfazer pagamento** (somente Administrador, botão nos detalhes ou em cada pagamento confirmado):
  `POST /api/payments/{id}/undo` marca o pagamento como `Refunded` (exibido como **Desfeito**) e, se não houver
  outro pagamento confirmado na mensalidade, reabre a cobrança como `Pending`, limpando `PaidAt` e
  `PaymentMethod`. Não há contato com banco ou gateway — o estorno financeiro é operacional, fora do sistema.
- **Cancelar mensalidade** (somente Administrador) só é permitido para mensalidades pendentes e cancela os
  lembretes na fila.

### O que foi removido

Foram removidos o gateway Asaas e todas as rotas de pagamento online: `GET /api/public/pay/{token}`,
`POST /api/webhooks/payments/asaas`, `GET /api/settings/payments`, `POST /api/invoices/{id}/checkout`,
`POST /api/invoices/{id}/sync`, `POST /api/invoices/{id}/refund` (nomenclatura antiga de estorno), além das
colunas `Provider*`, `CheckoutUrl`, `PublicToken`, `ExpiresAt`, `Source` e `RawData` de `Payments`. Rotas
removidas sob `/api/*` respondem `401` para anônimos (política de fallback) e `404` para usuários autenticados.

---

## WhatsApp oficial — Meta Cloud API

Os lembretes usam a **API oficial do WhatsApp Cloud (Meta)**, sem automação por QR Code. A integração só é
considerada configurada quando `WHATSAPP_PHONE_NUMBER_ID`, `WHATSAPP_ACCESS_TOKEN`, `WHATSAPP_APP_SECRET` e
`WHATSAPP_WEBHOOK_VERIFY_TOKEN` estão preenchidos. O envio de cobranças também exige a **chave Pix configurada**
em **Configurações → Cobrança**.

### Template

Crie no WhatsApp Manager um template **utilitário** chamado `mensalidade_vencida` (idioma `pt_BR`) com:

- **Cabeçalho de imagem** (`IMAGE`) — o Forge gera o QR Code Pix da mensalidade localmente, faz upload do PNG
  pela Media API (`POST /{WHATSAPP_API_VERSION}/{WHATSAPP_PHONE_NUMBER_ID}/media`) e envia o `id` da mídia no
  parâmetro de imagem do cabeçalho.
- **Corpo** com quatro variáveis, nesta ordem:
  - `{{1}}` — primeiro nome do aluno
  - `{{2}}` — mês de referência (`MM/aaaa`)
  - `{{3}}` — data de vencimento (`dd/MM/aaaa`)
  - `{{4}}` — valor da mensalidade em BRL (ex.: `R$ 199,90`)
- **Sem botão de URL.**

Exemplo de texto: `Olá, {{1}}! Sua mensalidade de {{2}}, com vencimento em {{3}}, no valor de {{4}}, está em aberto. Pague pelo QR Code Pix abaixo e regularize seus treinos.`

Aguarde a aprovação do template na Meta antes de ativar a automação. Nome e idioma podem ser ajustados em
**Configurações → WhatsApp** (ou por `WHATSAPP_TEMPLATE_NAME` / `WHATSAPP_TEMPLATE_LANGUAGE`).

### Ativação passo a passo

1. Cadastre a chave Pix da academia em **Configurações → Cobrança**.
2. Crie um app em [Meta for Developers](https://developers.facebook.com/), adicione o produto **WhatsApp** e
   vincule um número do WhatsApp Business.
3. Crie o template utilitário acima (cabeçalho de imagem + quatro variáveis no corpo, sem botão) e aguarde a
   aprovação.
4. Gere um token permanente de **usuário do sistema** com permissão `whatsapp_business_messaging` e copie o
   **Phone Number ID** e o **App Secret** do app.
5. Preencha o `.env` (e ajuste `PUBLIC_APP_URL` para a URL pública HTTPS) e reinicie os containers:
   ```env
   WHATSAPP_PHONE_NUMBER_ID=...
   WHATSAPP_ACCESS_TOKEN=...
   WHATSAPP_APP_SECRET=...
   WHATSAPP_WEBHOOK_VERIFY_TOKEN=um_token_de_verificacao_aleatorio
   WHATSAPP_API_VERSION=v27.0
   WHATSAPP_TEMPLATE_NAME=mensalidade_vencida
   WHATSAPP_TEMPLATE_LANGUAGE=pt_BR
   ```
6. No app da Meta, em **WhatsApp → Configuração → Webhook**:
   - URL de retorno: `{PUBLIC_APP_URL}/api/webhooks/whatsapp`
   - Token de verificação: o mesmo de `WHATSAPP_WEBHOOK_VERIFY_TOKEN`
   - Assine o campo `messages` (a Meta também envia status `sent`, `delivered`, `read`, `failed`, usados para
     atualizar o status de cada lembrete).
7. Em **Configurações → WhatsApp**, ative a automação, escolha os dias de atraso (1 a 365, máximo 10), o limite
   de lembretes por mensalidade (1 a 10), a janela de envio e se envia apenas em dias úteis.
8. Garanta que o app tenha o número de telefone do aluno cadastrado com DDI (`+55...`) e o aluno com
   **opt-in de WhatsApp** marcado (o padrão no cadastro é autorizado).

### Regras da automação

- **Lembrete manual nos detalhes da mensalidade** (`POST /api/invoices/{id}/whatsapp-reminder`): exige
  mensalidade pendente, aluno ativo, opt-in, WhatsApp configurado e chave Pix configurada. A mensagem é enviada
  imediatamente pela Meta; se houver falha temporária, ela permanece `Queued` com nova tentativa agendada e a
  resposta informa status/mensagem/erro.
- **Cobrar no WhatsApp** na lista de alunos (`POST /api/students/{id}/whatsapp-charge`): escolhe a mensalidade
  pendente mais antiga do aluno (vencimento e depois criação), enfileira e envia imediatamente pelo mesmo fluxo
  síncrono, sem fallback `wa.me`. Enquanto ela continuar pendente, novas cobranças continuam mirando a mesma
  mensalidade. Sem mensalidade pendente retorna `400`; sem chave Pix configurada retorna `400` com orientação
  para configurá-la em Configurações → Cobrança.
- **Lembrete automático**: exige WhatsApp configurado **e** chave Pix configurada, automação habilitada em
  Configurações → WhatsApp, aluno ativo com opt-in, mensalidade pendente vencida há um dos dias configurados,
  limite de lembretes não atingido e envio dentro da janela permitida (fuso `America/Sao_Paulo`; opcionalmente
  apenas dias úteis). Há deduplicação por mensalidade + dias de atraso + template.
- **Fila e retentativas**: os envios ficam numa fila no PostgreSQL processada pelo `BillingAutomationWorker`.
  Falhas são retentadas com backoff de 1, 5, 15, 60 e 240 minutos por até 5 tentativas; o status é atualizado
  pelo webhook (`sent`, `delivered`, `read`, `failed`). Mensagens de mensalidades já pagas/canceladas ou de
  alunos sem opt-in/inativos são canceladas antes do envio.
- **Opt-out**: respostas recebidas no webhook contendo `SAIR`, `PARAR`, `CANCELAR`, `STOP` ou `DESCADASTRAR`
  desmarcam automaticamente o opt-in do aluno e cancelam a fila dele. O webhook POST valida a assinatura
  `X-Hub-Signature-256` (HMAC-SHA256 com `WHATSAPP_APP_SECRET`).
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

### Testes automatizados

```powershell
# Backend: 42 testes + 6 de integração PostgreSQL (48 no total quando FORGE_TEST_POSTGRES está definido).
# Cobre autenticação, CSRF, lockout, rate limit, limites de corpo, permissões, alunos/turmas, catálogo
# (incluindo exclusão protegida de modalidades/planos), cobrança, Pix local/BR Code, remoção do gateway,
# pagamentos e desfazer pagamento, WhatsApp, automação, dashboard e validade de payloads.
cd backend\Forge.Api.Tests
dotnet test

# Front-end (42 testes em 6 arquivos: helpers de formato, política/gerador de senha, cliente HTTP/CSRF,
# LoginPage e SettingsPage com abas, cobrança Pix, pré-visualização de QR Code e exclusão de catálogo)
cd ..\..\frontend
npm run typecheck
npm run lint
npm run test
npm run build
```

| Suíte | Comando | Testes | Dependências |
| --- | --- | --- | --- |
| Backend (xUnit + InMemory) | `dotnet test` em `backend/Forge.Api.Tests` | 42 (+6 de integração ignorados sem banco) | Nenhuma |
| Integração PostgreSQL | `FORGE_TEST_POSTGRES=... dotnet test` | 6 (total 48) | PostgreSQL 18 com permissão de `CREATE DATABASE` |
| Front-end (Vitest) | `npm run test` em `frontend` | 42 (6 arquivos) | Nenhuma (jsdom) |
| Smoke da API | `node scripts/e2e/smoke.mjs` | 12 etapas | Stack em execução |
| Navegador (Playwright) | `npm run e2e` em `frontend` | 7 (1 é ignorado sem a recepção existente) | Stack em execução + Chromium |

### Testes de integração com PostgreSQL real

Os testes marcados com `[PostgresFact]` validam as migrações EF Core (inclusive alinhamento entre snapshot e modelo),
round-trip e operadores JSONB, índices únicos/filtrados, chaves estrangeiras (restrição, inserção e cascata),
precisão de `numeric(10,2)`, presença das colunas Pix em `GymSettings` e ausência das colunas de gateway em
`Payments`, além da idempotência concorrente do webhook WhatsApp. Cada teste cria um banco descartável
`forge_it_<guid>` no servidor apontado por `FORGE_TEST_POSTGRES` e o remove ao final (encerrando sessões
remanescentes).

```powershell
# Exemplo com um PostgreSQL descartável em Docker
docker run --rm -d --name forge-pg-test -e POSTGRES_USER=forge -e POSTGRES_PASSWORD=forge_test_2026 -e POSTGRES_DB=postgres -p 55432:5432 postgres:18-alpine
cd backend\Forge.Api.Tests
$env:FORGE_TEST_POSTGRES = 'Host=localhost;Port=55432;Database=postgres;Username=forge;Password=forge_test_2026'
dotnet test
docker stop forge-pg-test
```

Sem `FORGE_TEST_POSTGRES`, os 6 testes de integração são reportados como ignorados e o restante roda normalmente.
No CI, um service container `postgres:18-alpine` é usado para executá-los.

### Smoke test da API

O script `scripts/e2e/smoke.mjs` (Node 24, sem dependências) exercita a stack em execução com cookies manuais e
CSRF: SPA e deep-link pelo Nginx, `/health` e cabeçalhos de segurança, rotas protegidas, CSRF/Origin, login do
administrador (incluindo troca de senha obrigatória), catálogo, ciclo de vida de aluno, permissões da recepção,
criação/troca de senha/desativação de recepção temporária com revogação imediata, webhooks inválidos/malformados/
grandes, confirmação de que o gateway/rotas de pagamento online foram removidos (`401` anônimo / `404`
autenticado) e de que `GET /api/settings/billing` e `GET /api/settings/whatsapp` expõem os campos esperados
(chave Pix, preview QR e indicadores de integração sem `paymentsConfigured`), e logout. As variáveis seguem o
mesmo contrato do Playwright:

```powershell
$env:E2E_BASE_URL = 'http://localhost:8080'
$env:E2E_ADMIN_EMAIL = 'admin@forge.local'
$env:E2E_ADMIN_PASSWORD = '<senha-atual-do-admin>'
$env:E2E_ADMIN_NEW_PASSWORD = '<nova-senha>'            # só se o admin exigir troca
$env:E2E_RECEPTION_EMAIL = 'recepcao@forge.local'       # opcional
$env:E2E_RECEPTION_PASSWORD = '<senha-atual-da-recepcao>'
$env:E2E_WHATSAPP_APP_SECRET = '<app-secret>'           # opcional (testa JSON malformado -> 400)
node scripts/e2e/smoke.mjs
```

Sem `E2E_RECEPTION_*`, o script cria uma recepção temporária via API, troca a senha e a desativa ao final.
`E2E_ADMIN_EMAIL` e `E2E_ADMIN_PASSWORD` são obrigatórias.

### E2E no navegador (Playwright)

A suíte em `frontend/e2e/` roda contra a stack já em execução (`http://localhost:8080` por padrão), em Chromium
com viewport desktop 1440×900 e cenário mobile 390×844, locale `pt-BR` e fuso `America/Sao_Paulo`:

- `auth.spec.ts`: redirecionamento de rotas protegidas, validação de login, cookie `forge_auth` (`HttpOnly`,
  `SameSite=Strict`, ilegível por JavaScript), navegação do administrador e logout.
- `settings.spec.ts`: criação/edição/exclusão de modalidade e plano (incluindo moeda `123,45` → `199,90` e
  limpeza via API em caso de falha).
- `students.spec.ts`: cadastro completo, busca por e-mail, ficha, edição e inativação (com limpeza via API em caso
  de falha).
- `team-password.spec.ts`: administrador cria recepção temporária, primeiro acesso vai para `/alterar-senha`, API
  responde `403 password_change_required`, troca de senha, restrições de recepção e revogação imediata ao desativar
  o usuário.
- `reception.spec.ts`: usuário de recepção existente opera o sistema sem Configurações (ignorado se
  `E2E_RECEPTION_*` não for informado).
- `mobile.spec.ts`: menu lateral em diálogo, alunos em cards, troca de senha, logout e ausência de overflow
  horizontal.

```powershell
cd frontend
npm ci
npm run e2e:install       # baixa o Chromium do Playwright
$env:E2E_ADMIN_EMAIL = 'admin@forge.local'
$env:E2E_ADMIN_PASSWORD = '<senha-atual-do-admin>'
$env:E2E_RECEPTION_EMAIL = 'recepcao@forge.local'       # opcional
$env:E2E_RECEPTION_PASSWORD = '<senha-atual-da-recepcao>'
npm run e2e
```

Contrato de ambiente: `E2E_ADMIN_EMAIL` e `E2E_ADMIN_PASSWORD` são obrigatórias; `E2E_RECEPTION_EMAIL` e
`E2E_RECEPTION_PASSWORD` devem ser informadas juntas (ou nenhuma) e a conta precisa estar ativa e sem troca de senha
pendente — a recepção demo criada com `SEED_DEMO_DATA=true` atende. `E2E_BASE_URL` permite apontar para outra URL. A
suíte usa `workers: 1` por causa do rate limit de autenticação e do estado compartilhado do catálogo; o relatório HTML
fica em `frontend/playwright-report/` e os artefatos de falha em `frontend/test-results/` (ambos ignorados pelo Git).
Os testes criam dados únicos por execução, desativam usuários/alunos temporários e excluem as modalidades/planos
criados (pela própria interface e, em caso de falha, pela API no `finally`).

### E2E descartável (stack Docker isolada)

Para validar o projeto localmente sem poluir a stack `forge` (porta 8080) nem seus volumes, use o script
descartável. Ele gera credenciais aleatórias, sobe uma stack isolada (`forge-e2e`, volumes `forge_e2e_pgdata`/
`forge_e2e_dpkeys`, rede `forge_e2e_internal`, porta 8081), executa o smoke e o Playwright nessa stack e, ao final
(inclusive em caso de falha), executa `docker compose down -v`, remove os volumes e apaga o `.env.e2e` temporário:

```powershell
.\scripts\e2e\local.ps1                 # smoke + Playwright na porta 8081
.\scripts\e2e\local.ps1 -Port 8090      # outra porta
.\scripts\e2e\local.ps1 -SkipPlaywright # só o smoke da API
```

```bash
./scripts/e2e/local.sh
E2E_LOCAL_PORT=8090 ./scripts/e2e/local.sh
E2E_SKIP_PLAYWRIGHT=1 ./scripts/e2e/local.sh
```

Pré-requisitos: Docker Compose v2, Node.js 24 (`npm ci` e `npm run e2e:install` em `frontend` para o Playwright).
O script usa o mesmo `docker-compose.yml` parametrizado e não altera `.env`, containers ou dados da stack local.
Em caso de falha, os logs da stack descartável são exibidos antes da limpeza.

### CI e verificações de segurança

O workflow `.github/workflows/ci.yml` executa em cada push/PR para `main`:

- **Backend**: restore, build em Release (warnings são erros), testes e verificação de pacotes NuGet vulneráveis
  (`dotnet list package --vulnerable --include-transitive`).
- **PostgreSQL integration**: service container `postgres:18-alpine` e a suíte completa com `FORGE_TEST_POSTGRES`,
  cobrindo migrações, JSONB, constraints e concorrência.
- **Front-end**: `npm ci`, `npm audit --audit-level=high`, lint, typecheck, testes e build.
- **End-to-end**: sobe a stack com `docker compose up -d --build` usando um `.env` descartável (admin e recepção
  demo, segredos fictícios), aguarda `/health`, executa `scripts/e2e/smoke.mjs`, instala o Chromium e roda
  `npm run e2e`; publica o relatório do Playwright como artefato e derruba os containers ao final.
- **Secret scan (gitleaks)**: instala o binário v8.30.1 com verificação de checksum e varre todo o histórico Git
  (`gitleaks git --log-opts="--all"`).
- **Config scan (Trivy)**: analisa Dockerfiles e arquivos de infraestrutura (`scan-type: config`), falha em achados
  `HIGH`/`CRITICAL` e envia o SARIF ao GitHub Code Scanning.
- **CodeQL**: análise semântica de `csharp` (build manual do backend) e `javascript-typescript`, com envio dos
  resultados ao Code Scanning.
- **Docker**: validação de `docker-compose.yml` com `docker compose config`.

O CodeQL usa o Code Scanning do GitHub (disponível em repositórios públicos ou privados com GitHub Advanced
Security). O Dependabot (`.github/dependabot.yml`) abre atualizações semanais para NuGet, npm, imagens Docker e
GitHub Actions. A política de reporte de vulnerabilidades está em [SECURITY.md](SECURITY.md).

---

## Segurança e integridade

- **Autenticação**: cookie `forge_auth` (`HttpOnly`, `SameSite=Strict`, expiração deslizante de 8h; `Secure`
  controlado por `COOKIE_SECURE`, padrão `same-as-request`) via ASP.NET Identity; endpoints protegidos pela política
  de fallback (exigem usuário autenticado).
- **CSRF**: middleware double-submit — cookie `forge_csrf` + cabeçalho `X-CSRF-Token` em toda requisição mutante
  autenticada; quando o navegador envia `Origin`/`Referer`, a origem precisa bater com o host da requisição. O
  cliente busca `/api/auth/csrf` automaticamente.
- **Senhas**: política forte (12+, maiúscula, minúscula, número, símbolo, 5 caracteres distintos), hash do
  Identity e bloqueio de 5 tentativas por 15 minutos. Alterar a própria senha rotaciona o security stamp e renova o
  cookie; a troca obrigatória do primeiro acesso é imposta pelo servidor.
- **Sessões e revogação imediata**: o `AccountStateMiddleware` consulta o estado da conta no PostgreSQL a cada
  requisição autenticada (1 query): conta inativa responde `401 account_inactive`; security stamp divergente (mudança
  de perfil, redefinição de senha, desativação) responde `401 session_revoked`, com logout do cookie; enquanto
  `MustChangePassword` estiver ativo, a API só permite `/api/auth/session`, `/api/auth/csrf`, `/api/auth/logout` e
  `/api/auth/change-password`, respondendo `403 password_change_required` no restante. Renomear a si mesmo não
  derruba a própria sessão.
- **Rate limit**: janelas fixas de 1 minuto por cliente (IP, ou usuário + IP quando autenticado): `auth` e
  `sensitive` 20/min e `webhooks` 120/min. Excedentes recebem `429` com `Retry-After` e corpo JSON
  `{ "code": "rate_limited" }`.
- **Erros e limites de corpo**: JSON malformado, enum inválido e query/rota inválidos viram `400` no mesmo envelope
  JSON de erro; APIs limitam o corpo a 64 KB e webhooks a 512 KB (inclusive com `Content-Length` antecipado) com
  `413`, além de leitura limitada no provedor (WhatsApp 512.000 bytes). O Nginx também limita `/api/` a 1 MB.
- **Proxy reverso confiável**: `X-Forwarded-For`/`X-Forwarded-Proto` só são aceitos de `TRUSTED_PROXIES`; o Nginx
  é a única borda exposta.
- **Autorização**: políticas `AdminOnly` e `AdminOrReception` por endpoint; recepção não acessa configurações,
  equipe, auditoria, cancelamentos ou desfazer pagamentos.
- **Auditoria**: ações sensíveis gravadas com usuário, IP, timestamp e detalhes em JSONB.
- **Segredos e Pix**: credenciais da Meta somente em variáveis de ambiente; `.env` fora do Git; respostas de
  configurações expõem apenas indicadores de presença, nunca os valores dos segredos. A chave Pix fica em
  `GymSettings`, é visível apenas para o Administrador em Configurações → Cobrança e é usada localmente para montar
  o BR Code e o QR Code — não há gateway, API bancária, dados de cartão nem segredos de pagamento no sistema.
- **Webhooks**: somente o WhatsApp é exposto (`GET|POST /api/webhooks/whatsapp`); o POST valida a assinatura
  `X-Hub-Signature-256` (HMAC-SHA256) sobre o corpo bruto e é idempotente com eventos processados em
  `ProcessedWebhookEvents`. O token de verificação do GET é comparado em tempo constante.
- **Cabeçalhos e containers**: o Nginx centraliza uma única versão dos cabeçalhos de segurança (CSP, HSTS,
  `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy` e
  COOP), removendo os cabeçalhos duplicados da API. Containers não-root, filesystem read-only, `cap_drop: ALL` e
  `no-new-privileges`.
- **Dependências e código**: auditoria de NuGet e npm, gitleaks (segredos no histórico), Trivy (configuração de
  Dockerfiles e infraestrutura), CodeQL (C# e TypeScript/JavaScript) e Dependabot semanal.

---

## Checklist de produção

- [ ] **HTTPS obrigatório**: publique atrás de um proxy reverso TLS (Caddy, Traefik, Nginx ou balanceador da nuvem)
  apontando para `WEB_PORT`, defina `PUBLIC_APP_URL=https://...` e `COOKIE_SECURE=always`. Não exponha a API
  diretamente.
- [ ] **Proxy confiável**: ajuste `TRUSTED_PROXIES` para apenas a rede/IP do seu proxy reverso (CIDRs separados por
  vírgula); fora dela, `X-Forwarded-*` é ignorado.
- [ ] **Segredos fortes e exclusivos**: gere `POSTGRES_PASSWORD`, `ADMIN_INITIAL_PASSWORD` e tokens de webhook
  aleatórios (ex.: 32+ caracteres). Nunca reutilize os valores do `.env.example` nem versione o `.env`.
- [ ] **Primeiro acesso**: mantenha `ADMIN_FORCE_PASSWORD_CHANGE=true` até trocar a senha inicial do administrador e
  não deixe `SEED_DEMO_DATA=true` em produção (`DEMO_RECEPTION_PASSWORD` vazio).
- [ ] **Cobrança Pix**: cadastre em **Configurações → Cobrança** a chave Pix correta da academia (tipo, chave, nome
  e cidade do recebedor) e confira a pré-visualização do QR Code antes de divulgar.
- [ ] **Integrações**: use credenciais de produção do WhatsApp Cloud API (Meta) e o template `mensalidade_vencida`
  aprovado com cabeçalho de imagem + quatro variáveis no corpo e sem botão de URL; cadastre o webhook
  `{PUBLIC_APP_URL}/api/webhooks/whatsapp` com o token de verificação e valide o recebimento real.
- [ ] **Banco**: não publique a porta do PostgreSQL (o compose já não a expõe), use o volume persistente
  `forge_pgdata` e monitore espaço em disco.
- [ ] **Backups**: agende `scripts/backup.ps1`/`scripts/backup.sh`, teste periodicamente `restore` e guarde cópias
  fora do servidor (os arquivos contêm dados pessoais e chaves).
- [ ] **Observabilidade**: monitore `GET /health` e os logs dos containers; acompanhe falhas de webhook e a fila de
  lembretes em Configurações → WhatsApp.
- [ ] **Atualizações**: mantenha imagens base, pacotes NuGet/npm e GitHub Actions atualizados (Dependabot) e revise os
  alertas do Code Scanning/Trivy.
- [ ] **Auditoria e acessos**: use contas individuais (sem compartilhar senha), desative imediatamente quem sair e
  revise periodicamente Configurações → Auditoria.
- [ ] **Validação pós-deploy**: rode `scripts/e2e/smoke.mjs` (e, se desejado, o Playwright em ambiente de
  homologação) contra a URL pública antes de liberar o uso.

---

## Estrutura do repositório

```
.
├── .env.example                 # modelo de variáveis de ambiente
├── docker-compose.yml           # db + api + web com volumes persistentes
├── SECURITY.md                  # política de reporte de vulnerabilidades
├── scripts/
│   ├── backup/restore (sh e ps1)
│   └── e2e/
│       ├── smoke.mjs            # smoke test da API (Node 24, sem dependências)
│       └── local (sh e ps1)     # stack Docker descartável: smoke + Playwright
├── .github/
│   ├── dependabot.yml           # atualizações semanais de dependências
│   └── workflows/ci.yml         # integração contínua e verificações de segurança
├── backend/
│   ├── Forge.Api/               # API .NET 10 (Minimal APIs, EF Core, Identity, integrações)
│   │   ├── Data/                # AppDbContext, migrações e seed
│   │   ├── Domain/              # entidades
│   │   ├── Features/            # endpoints: Auth, Catalog, Students, Classes, Billing, Dashboard, Settings, Webhooks
│   │   ├── Infrastructure/      # opções, relógio, CSRF, limites, revogação de sessão, auditoria, validação
│   │   ├── Integrations/        # WhatsApp/MetaWhatsAppGateway (somente Meta WhatsApp Cloud API)
│   │   └── Services/            # BillingService, PixService, WhatsAppService, worker de automação
│   └── Forge.Api.Tests/         # xUnit (WebApplicationFactory + InMemory) e testes [PostgresFact]
└── frontend/
    ├── nginx.conf               # proxy /api, SPA fallback, cabeçalhos de segurança
    ├── playwright.config.ts     # configuração da suíte de navegador
    ├── e2e/                     # specs Playwright (auth, settings, students, team-password, reception, mobile)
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
- **Catálogo**: `/api/modalities`, `/api/plans`, `/api/instructors` (incluindo `DELETE /api/modalities/{id}` e
  `DELETE /api/plans/{id}`, somente Admin; `204` se excluído, `404` se inexistente e `409` se vinculado a
  alunos, turmas ou mensalidades)
- **Alunos**: `/api/students`, `/api/students/{id}`, `POST /api/students/{id}/whatsapp-charge` (cobrança manual
  pelo WhatsApp da mensalidade pendente mais antiga)
- **Turmas**: `/api/classes`, `/api/classes/{id}`, `/api/classes/{id}/enrollments`
- **Financeiro**: `/api/invoices`, `/api/invoices/summary`, `/api/invoices/{id}`, `/api/invoices/generate`,
  `/api/invoices/{id}/pay|cancel|whatsapp-reminder`, `POST /api/payments/{id}/undo` (Admin)
- **Dashboard**: `/api/dashboard`
- **Configurações**: `/api/settings/gym`, `/api/settings/whatsapp`, `/api/settings/whatsapp/test`,
  `/api/settings/billing` (GET/PUT), `/api/users`, `/api/users/{id}`, `/api/users/{id}/reset-password`,
  `/api/audit`
- **Público/Webhooks**: `/health`, `GET|POST /api/webhooks/whatsapp`
- **Removidos**: `/api/public/pay/{token}`, `/api/webhooks/payments/asaas`, `/api/settings/payments`,
  `/api/invoices/{id}/checkout|sync`, `/api/payments/{id}/refund`

---

## Solução de problemas

- **Docker Desktop não instalado / UAC**: no Windows, a instalação do Docker Desktop exige um administrador.
  Instale com `winget install -e --id Docker.DockerDesktop` em um terminal elevado, reinicie se solicitado e
  aguarde o engine iniciar antes de rodar `docker compose up -d --build`.
- **Webhook do WhatsApp não chega**: a Meta exige URL pública HTTPS. Ajuste `PUBLIC_APP_URL`, recrie os
  containers e cadastre `{PUBLIC_APP_URL}/api/webhooks/whatsapp` na Meta com o `WHATSAPP_WEBHOOK_VERIFY_TOKEN`.
- **QR Code Pix não aparece nos detalhes**: confirme em **Configurações → Cobrança** se a chave Pix está
  configurada (tipo, chave, recebedor e cidade válidos). A pré-visualização deve exibir QR Code e Pix copia e
  cola; mensalidades pagas/canceladas não exibem Pix.
- **Lembrete/cobrança não é enviada**: verifique em Configurações → WhatsApp se as credenciais da Meta e a chave
  Pix estão configuradas (indicadores `integrationConfigured` e `pixConfigured`), se a automação está ativa, se o
  aluno tem opt-in e está ativo, se a mensalidade está vencida nos dias escolhidos e se o horário atual está
  dentro da janela de envio. Confirme também se o template aprovado tem cabeçalho de imagem e as quatro variáveis
  no corpo, sem botão de URL.
- **Cobrança manual retorna erro**: sem mensalidade pendente ou sem chave Pix a API responde `400` com orientação;
  se a Meta falhar temporariamente, a mensagem fica `Queued` com nova tentativa agendada e é retentada pelo worker
  (até 5 tentativas com backoff). Verifique as credenciais `WHATSAPP_*` e os logs da API.
- **Mensagem fica em “Na fila”**: o worker processa a fila a cada `AUTOMATION_INTERVAL_SECONDS`; falhas
  temporárias são retentadas em 1, 5, 15, 60 e 240 minutos, até 5 tentativas.
- **Desfazer pagamento não aparece**: a ação é exclusiva do perfil **Administrador** e só está disponível para
  pagamentos com status **Confirmado**.
- **`docker compose` falha com `invalid URL escape "% a"`**: o diretório atual contém `%`. Use o junction
  descrito na seção [Subindo com Docker](#subindo-com-docker-recomendado) ou execute os scripts de
  `scripts/`, que já contornam o problema.
- **Porta 8080 ocupada**: altere `WEB_PORT` no `.env` e recrie os containers.
- **Login bloqueado**: após 5 tentativas erradas a conta fica bloqueada por 15 minutos; aguarde ou redefina a
  senha com outro administrador em Configurações → Equipe.
- **Playwright não encontra o Chromium**: rode `cd frontend; npm run e2e:install` (ou
  `npx playwright install --with-deps chromium` no Linux).
- **Testes PostgreSQL ignorados**: defina `FORGE_TEST_POSTGRES` com uma connection string com permissão de
  `CREATE DATABASE`, conforme a seção [Testes, lint e CI](#testes-lint-e-ci).
- **`429 rate_limited` ao testar localmente**: as janelas são de 1 minuto por cliente; aguarde o `Retry-After` ou
  reinicie a API para zerar os contadores em memória.
- **Excluir modalidade/plano retorna `409`**: o item está vinculado a alunos, turmas ou mensalidades e o histórico
  é preservado; desative-o em Configurações para impedir novos usos.
- **Porta do E2E descartável ocupada**: rode `.\scripts\e2e\local.ps1 -Port 8090` (ou
  `E2E_LOCAL_PORT=8090 ./scripts/e2e/local.sh`) ou libere a porta 8081.
