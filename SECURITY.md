# Política de segurança

O Forge lida com dados pessoais de alunos, mensalidades, credenciais de acesso, chave Pix da academia e
integração com o WhatsApp Cloud API. Levamos a segurança a sério e agradecemos relatos responsáveis de
vulnerabilidades.

## Versões suportadas

O projeto é distribuído como uma aplicação única e recebe correções de segurança apenas na linha atual em `main`.

| Versão | Suporte a correções de segurança |
| --- | --- |
| `main` (versão atual) | Sim |
| Versões anteriores/forkadas | Não |

## Como relatar uma vulnerabilidade

**Não abra uma issue pública, pull request ou post com detalhes de uma vulnerabilidade em aberto.**

1. Prefira o **relato privado de vulnerabilidade do GitHub**: no repositório, acesse **Security → Advisories → Report a
   vulnerability** (ou **Security → Report a vulnerability**). O relato fica visível apenas para os mantenedores.
2. Se o canal privado do GitHub não estiver disponível, entre em contato diretamente com o mantenedor do repositório
   por um canal privado e combine a forma de troca de detalhes.
3. Inclua, na medida do possível:
   - descrição da vulnerabilidade e impacto;
   - passos para reproduzir (requisições, payloads ou trecho de código);
   - versão/commit afetado e ambiente (navegador, sistema, forma de implantação);
   - sugestão de correção ou mitigação, se houver.

Não inclua segredos reais, dados de alunos, credenciais de produção, chaves Pix ou dumps do banco no relato. Se um
segredo foi exposto, revogue-o imediatamente antes de reportar.

## O que esperar

- Confirmação de recebimento em até 5 dias úteis.
- Avaliação inicial e classificação de severidade em até 10 dias úteis.
- Atualizações periódicas até a correção e publicação coordenada dos detalhes.
- Crédito pelo relato, se desejado, após a correção.

Pedimos que você não acesse dados de outros usuários, não degrade o serviço e não execute testes em ambientes de
produção sem autorização por escrito.

## Escopo

Estão no escopo, entre outros:

- autenticação, sessões, CSRF, recuperação/troca de senha e controle de acesso (Administrador × Recepção);
- exposição indevida de segredos, dados pessoais, dados financeiros ou da chave Pix;
- injeção (SQL, comandos, XSS), validação de entrada e limites de requisição;
- geração local do payload Pix/QR Code (BR Code EMV, CRC16) e sua entrega como imagem no template do WhatsApp;
- validação do webhook do WhatsApp Cloud (assinatura HMAC-SHA256, verificação e idempotência);
- configuração de containers, proxy Nginx, cabeçalhos de segurança e pipeline de CI.

Fora do escopo:

- engenharia social, phishing ou ataques físicos;
- denegação de serviço volumétrica/brute force sem falha lógica associada;
- vulnerabilidades em serviços de terceiros (Meta, GitHub, provedor de hospedagem, aplicativo do banco receptor do
  Pix) sem impacto direto no Forge;
- relatos gerados apenas por scanners sem impacto demonstrável.

## Controles de segurança implementados

- **Sessão e autorização**: cookie `forge_auth` `HttpOnly` e `SameSite=Strict`; políticas `AdminOnly` e
  `AdminOrReception`; política de fallback exigindo autenticação; troca de senha obrigatória aplicada no servidor.
- **Revogação imediata**: cada requisição autenticada consulta o estado da conta no PostgreSQL (1 query); contas
  inativas e security stamps rotacionados perdem acesso na hora.
- **Proteção de requisições**: CSRF double-submit (`forge_csrf` + `X-CSRF-Token`) com validação de `Origin`/`Referer`,
  rate limits por cliente, limite de corpo (64 KB nas APIs, 512 KB nos webhooks) e respostas de erro em JSON.
- **Senhas**: mínimo de 12 caracteres com maiúscula, minúscula, número, símbolo e 5 caracteres distintos; hash do
  ASP.NET Identity; bloqueio após 5 tentativas por 15 minutos.
- **Integrações**: o Forge não mantém gateway nem credenciais de pagamento; a cobrança Pix (BR Code EMV + CRC16 +
  QR Code PNG) é gerada localmente com a chave cadastrada pelo Administrador, sem chamadas a APIs bancárias, e
  nenhum dado de cartão é armazenado. No WhatsApp, a assinatura HMAC-SHA256 (`X-Hub-Signature-256`) é validada
  sobre o corpo bruto, o token de verificação é comparado em tempo constante e os eventos são idempotentes no
  PostgreSQL.
- **Segredos**: somente em variáveis de ambiente; `.env` fora do Git; a interface nunca exibe valores de segredos.
  A chave Pix fica em `GymSettings`, acessível apenas ao Administrador em Configurações → Cobrança, e é retornada
  somente para esse perfil.
- **Infraestrutura**: containers não-root com filesystem somente leitura, `cap_drop: ALL` e `no-new-privileges`;
  cabeçalhos CSP/HSTS/COOP/`X-Frame-Options`/`nosniff`/`Referrer-Policy` centralizados no Nginx.
- **Pipeline**: testes unitários e de integração com PostgreSQL real, smoke test, Playwright, `npm audit`, NuGet
  audit, gitleaks, Trivy (configuração de Dockerfiles e infraestrutura) e CodeQL no GitHub Actions, além de
  Dependabot semanal.
- **Backups e operação**: scripts de backup/restauração e checklist de produção no [README](README.md).

## Divulgação responsável

Após a correção, os detalhes podem ser publicados em um GitHub Security Advisory ou nas notas da versão, com
agradecimento ao pesquisador quando autorizado. Obrigado por ajudar a manter o Forge seguro.
