#!/usr/bin/env node
// Forge - smoke test ponta a ponta contra a stack em execucao.
//
// Uso:
//   E2E_ADMIN_EMAIL=admin@forge.local E2E_ADMIN_PASSWORD=... node scripts/e2e/smoke.mjs
//
// Variaveis:
//   E2E_BASE_URL                  URL publica da stack (padrao: http://localhost:8080)
//   E2E_ADMIN_EMAIL               e-mail do administrador (obrigatoria)
//   E2E_ADMIN_PASSWORD            senha atual do administrador (obrigatoria)
//   E2E_ADMIN_NEW_PASSWORD        nova senha; obrigatoria somente se o admin exigir troca
//   E2E_RECEPTION_EMAIL           usuario de recepcao existente (opcional)
//   E2E_RECEPTION_PASSWORD        senha atual da recepcao (opcional, junto com o e-mail)
//   E2E_RECEPTION_NEW_PASSWORD    nova senha da recepcao; obrigatoria se ela exigir troca
//   E2E_ASAAS_WEBHOOK_TOKEN       token valido do webhook Asaas (opcional; testa JSON malformado -> 400)
//   E2E_WHATSAPP_APP_SECRET       App Secret do WhatsApp (opcional; testa JSON malformado -> 400)
//
// Sem E2E_RECEPTION_*, o script cria uma recepcao temporaria via API, troca a senha,
// valida as restricoes de perfil e desativa o usuario ao final.

import assert from 'node:assert/strict';
import crypto from 'node:crypto';

const BASE_URL = (process.env.E2E_BASE_URL || 'http://localhost:8080').replace(/\/+$/, '');
const ADMIN_EMAIL = (process.env.E2E_ADMIN_EMAIL || '').trim();
const ADMIN_PASSWORD = process.env.E2E_ADMIN_PASSWORD || '';
const ADMIN_NEW_PASSWORD = process.env.E2E_ADMIN_NEW_PASSWORD || '';
const RECEPTION_EMAIL = (process.env.E2E_RECEPTION_EMAIL || '').trim();
const RECEPTION_PASSWORD = process.env.E2E_RECEPTION_PASSWORD || '';
const RECEPTION_NEW_PASSWORD = process.env.E2E_RECEPTION_NEW_PASSWORD || '';
const ASAAS_WEBHOOK_TOKEN = process.env.E2E_ASAAS_WEBHOOK_TOKEN || '';
const WHATSAPP_APP_SECRET = process.env.E2E_WHATSAPP_APP_SECRET || '';

const API_CSP =
  "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
const HSTS = 'max-age=31536000; includeSubDomains';
const PERMISSIONS_POLICY = 'camera=(), microphone=(), geolocation=(), payment=()';

class SmokeClient {
  constructor(name) {
    this.name = name;
    this.cookies = new Map();
    this.lastSetCookies = [];
  }

  cookieHeader() {
    return [...this.cookies.entries()].map(([key, value]) => `${key}=${value}`).join('; ');
  }

  storeCookies(headers) {
    const setCookies = typeof headers.getSetCookie === 'function' ? headers.getSetCookie() : [];
    this.lastSetCookies = setCookies;
    for (const raw of setCookies) {
      const parts = raw.split(';');
      const pair = parts.shift() || '';
      const equals = pair.indexOf('=');
      if (equals <= 0) continue;
      const name = pair.slice(0, equals).trim();
      const value = pair.slice(equals + 1).trim();
      let remove = value === '';
      for (const attr of parts) {
        const trimmed = attr.trim();
        const attrEquals = trimmed.indexOf('=');
        const key = (attrEquals === -1 ? trimmed : trimmed.slice(0, attrEquals)).trim().toLowerCase();
        const attrValue = attrEquals === -1 ? '' : trimmed.slice(attrEquals + 1).trim();
        if (key === 'max-age' && Number(attrValue) <= 0) remove = true;
        if (key === 'expires') {
          const expires = Date.parse(attrValue);
          if (!Number.isNaN(expires) && expires <= Date.now()) remove = true;
        }
      }
      if (remove) this.cookies.delete(name);
      else this.cookies.set(name, value);
    }
  }

  async getCsrfToken() {
    let token = this.cookies.get('forge_csrf');
    if (!token || token.length < 40) {
      const response = await this.send('GET', '/api/auth/csrf', { csrf: false });
      const text = await response.text();
      assert.equal(
        response.status,
        200,
        `${this.name}: falha ao obter token CSRF (HTTP ${response.status}): ${text.slice(0, 300)}`,
      );
      token = this.cookies.get('forge_csrf');
    }
    assert.ok(token && token.length >= 40, `${this.name}: cookie forge_csrf nao foi emitido`);
    return token;
  }

  async send(method, path, { body, rawBody, headers = {}, csrf = true } = {}) {
    const finalHeaders = { ...headers };
    const hasHeader = (name) => Object.keys(finalHeaders).some((key) => key.toLowerCase() === name);

    const hasBody = rawBody !== undefined || body !== undefined;
    if (hasBody && !hasHeader('content-type')) finalHeaders['Content-Type'] = 'application/json';

    const upperMethod = method.toUpperCase();
    const mutating = !['GET', 'HEAD', 'OPTIONS'].includes(upperMethod);
    const needsCsrf =
      csrf &&
      mutating &&
      path.startsWith('/api/') &&
      !path.startsWith('/api/webhooks') &&
      !hasHeader('x-csrf-token');
    if (needsCsrf) {
      finalHeaders['X-CSRF-Token'] = await this.getCsrfToken();
    }

    // Read the cookie jar only after getCsrfToken(): it may have issued forge_csrf on demand.
    const cookie = this.cookieHeader();
    if (cookie && !hasHeader('cookie')) finalHeaders.Cookie = cookie;

    const payload = rawBody !== undefined ? rawBody : hasBody ? JSON.stringify(body) : undefined;
    const response = await fetch(`${BASE_URL}${path}`, {
      method: upperMethod,
      headers: finalHeaders,
      body: payload,
      redirect: 'manual',
    });
    this.storeCookies(response.headers);
    return response;
  }
}

async function expectStatus(response, expected, label) {
  const text = await response.text();
  assert.equal(
    response.status,
    expected,
    `${label}: HTTP ${response.status} (esperado ${expected}). Corpo: ${text.slice(0, 500)}`,
  );
  return { response, text };
}

async function expectJson(response, expected, label) {
  const text = await response.text();
  let json;
  try {
    json = text.length > 0 ? JSON.parse(text) : null;
  } catch {
    assert.fail(`${label}: HTTP ${response.status}, resposta nao e JSON: ${text.slice(0, 500)}`);
  }
  assert.equal(
    response.status,
    expected,
    `${label}: HTTP ${response.status} (esperado ${expected}). Corpo: ${text.slice(0, 500)}`,
  );
  return { response, json, text };
}

function assertHeader(response, name, expected, label) {
  const actual = response.headers.get(name);
  assert.equal(actual, expected, `${label}: cabecalho ${name} invalido (recebido: ${JSON.stringify(actual)})`);
}

function assertSingleHeader(response, name, expected, label) {
  assertHeader(response, name, expected, label);
  const raw = response.headers.get(name) || '';
  assert.equal(raw.split(',').length, expected.split(',').length, `${label}: ${name} duplicado (${raw})`);
}

async function step(label, fn) {
  console.log(`\n> ${label}`);
  try {
    const detail = await fn();
    console.log(`  OK${detail ? ` - ${detail}` : ''}`);
    return detail;
  } catch (error) {
    console.error(`  FALHOU - ${error.message}`);
    throw error;
  }
}

function requireEnv(name) {
  if (!process.env[name]) {
    throw new Error(`Variavel de ambiente obrigatoria ausente: ${name}`);
  }
  return process.env[name];
}

async function main() {
  const adminEmail = requireEnv('E2E_ADMIN_EMAIL').trim();
  const adminPassword = requireEnv('E2E_ADMIN_PASSWORD');
  if (!!RECEPTION_EMAIL !== !!RECEPTION_PASSWORD) {
    throw new Error('Informe E2E_RECEPTION_EMAIL e E2E_RECEPTION_PASSWORD juntos, ou nenhum dos dois.');
  }

  console.log(`Forge smoke E2E em ${BASE_URL}`);
  console.log(`Admin: ${adminEmail}`);
  console.log(
    RECEPTION_EMAIL
      ? `Recepcao: ${RECEPTION_EMAIL} (usuario existente)`
      : 'Recepcao: usuario temporario sera criado e desativado ao final',
  );
  if (!ASAAS_WEBHOOK_TOKEN || !WHATSAPP_APP_SECRET) {
    console.log(
      'Aviso: E2E_ASAAS_WEBHOOK_TOKEN/E2E_WHATSAPP_APP_SECRET nao definidos; JSON malformado de webhook sera verificado apenas como rejeicao de autenticacao (401).',
    );
  }

  const stamp = `${Date.now().toString(36)}-${crypto.randomBytes(3).toString('hex')}`;
  const state = {
    adminLoggedOut: false,
    tempReception: null,
  };
  const admin = new SmokeClient('admin');
  let receptionClient = null;

  try {
    await step('SPA e deep-link servidos pelo Nginx', async () => {
      const anon = new SmokeClient('spa');
      for (const path of ['/', '/alunos']) {
        const response = await anon.send('GET', path);
        const { text } = await expectStatus(response, 200, `GET ${path}`);
        assert.match(response.headers.get('content-type') || '', /text\/html/i, `GET ${path}: content-type`);
        assert.ok(text.includes('<div id="root"></div>'), `GET ${path}: HTML da SPA ausente`);
        assert.ok(text.includes('Forge'), `GET ${path}: titulo/marca Forge ausente`);
        assertSingleHeader(response, 'x-content-type-options', 'nosniff', `GET ${path}`);
        assertSingleHeader(response, 'x-frame-options', 'DENY', `GET ${path}`);
        assertSingleHeader(response, 'referrer-policy', 'strict-origin-when-cross-origin', `GET ${path}`);
        assertSingleHeader(response, 'permissions-policy', PERMISSIONS_POLICY, `GET ${path}`);
        assertSingleHeader(response, 'cross-origin-opener-policy', 'same-origin', `GET ${path}`);
        assertSingleHeader(response, 'strict-transport-security', HSTS, `GET ${path}`);
        const csp = response.headers.get('content-security-policy') || '';
        assert.ok(csp.includes("default-src 'self'"), `GET ${path}: CSP da SPA sem default-src`);
        assert.ok(csp.includes("frame-ancestors 'none'"), `GET ${path}: CSP da SPA sem frame-ancestors`);
        assert.equal((csp.match(/default-src/g) || []).length, 1, `GET ${path}: CSP duplicada (${csp})`);
      }
      return '/ e /alunos responderam HTML com cabecalhos unicos';
    });

    await step('Health check e cabecalhos de seguranca da API', async () => {
      const anon = new SmokeClient('health');
      const response = await anon.send('GET', '/health');
      const { json } = await expectJson(response, 200, 'GET /health');
      assert.equal(json.status, 'ok', 'health.status');
      assert.equal(json.service, 'forge-api', 'health.service');
      assert.match(response.headers.get('content-type') || '', /application\/json/i, 'health content-type');
      assertSingleHeader(response, 'x-content-type-options', 'nosniff', 'GET /health');
      assertSingleHeader(response, 'x-frame-options', 'DENY', 'GET /health');
      assertSingleHeader(response, 'referrer-policy', 'strict-origin-when-cross-origin', 'GET /health');
      assertSingleHeader(response, 'permissions-policy', PERMISSIONS_POLICY, 'GET /health');
      assertSingleHeader(response, 'cross-origin-opener-policy', 'same-origin', 'GET /health');
      assertSingleHeader(response, 'strict-transport-security', HSTS, 'GET /health');
      assertSingleHeader(response, 'cache-control', 'no-store', 'GET /health');
      assertSingleHeader(response, 'pragma', 'no-cache', 'GET /health');
      assertSingleHeader(response, 'content-security-policy', API_CSP, 'GET /health');
      return '200 ok com cabecalhos unicos';
    });

    await step('Rotas protegidas rejeitam anonimos e sessao anonima responde', async () => {
      const anon = new SmokeClient('anonymous');
      for (const path of ['/api/students', '/api/dashboard', '/api/users']) {
        const response = await anon.send('GET', path);
        await expectStatus(response, 401, `GET ${path} sem autenticacao`);
      }
      const sessionResponse = await anon.send('GET', '/api/auth/session');
      const { json } = await expectJson(sessionResponse, 200, 'GET /api/auth/session');
      assert.equal(json.authenticated, false, 'sessao anonima deve ser false');
      assert.equal(json.user, null, 'usuario anonimo deve ser null');
      assert.ok(typeof json.gymName === 'string' && json.gymName.length > 0, 'gymName ausente');
      return '401 nas rotas protegidas e sessao anonima consistente';
    });

    await step('Protecao CSRF rejeita token ausente, token errado e Origin externa', async () => {
      const guest = new SmokeClient('csrf');
      const csrfResponse = await guest.send('GET', '/api/auth/csrf', { csrf: false });
      await expectJson(csrfResponse, 200, 'GET /api/auth/csrf');
      const token = guest.cookies.get('forge_csrf');
      assert.ok(token && token.length >= 40, 'cookie forge_csrf ausente apos /api/auth/csrf');
      const csrfCookie = guest.lastSetCookies.find((item) => item.startsWith('forge_csrf=')) || '';
      assert.match(csrfCookie, /SameSite=Strict/i, 'cookie forge_csrf deve ser SameSite=Strict');

      const bogusLogin = { email: 'smoke.csrf@example.invalid', password: 'Senha@Invalida2026!' };

      const missing = await guest.send('POST', '/api/auth/login', { body: bogusLogin, csrf: false });
      const missingResult = await expectJson(missing, 403, 'POST sem X-CSRF-Token');
      assert.match(missingResult.json.message || '', /Token de seguran/i, 'mensagem de CSRF ausente');

      const wrong = await guest.send('POST', '/api/auth/login', {
        body: bogusLogin,
        csrf: false,
        headers: { 'X-CSRF-Token': 'token-errado-de-proposito' },
      });
      const wrongResult = await expectJson(wrong, 403, 'POST com X-CSRF-Token errado');
      assert.match(wrongResult.json.message || '', /Token de seguran/i, 'mensagem de CSRF ausente');

      const evil = await guest.send('POST', '/api/auth/login', {
        body: bogusLogin,
        headers: { Origin: 'https://evil.example' },
      });
      const evilResult = await expectJson(evil, 403, 'POST com Origin externa');
      assert.match(evilResult.json.message || '', /Origem/i, 'mensagem de Origin ausente');
      return '403 nos tres cenarios sem consumir login';
    });

    await step('Login do administrador e troca de senha obrigatoria', async () => {
      const response = await admin.send('POST', '/api/auth/login', {
        body: { email: adminEmail, password: adminPassword },
      });
      const { json } = await expectJson(response, 200, 'POST /api/auth/login (admin)');
      assert.equal(json.email, adminEmail.toLowerCase(), 'email do admin');
      assert.equal(json.role, 'Admin', 'perfil do admin');
      const authCookie = admin.lastSetCookies.find((item) => item.startsWith('forge_auth=')) || '';
      assert.ok(authCookie, 'cookie forge_auth nao emitido no login');
      assert.match(authCookie, /HttpOnly/i, 'forge_auth deve ser HttpOnly');
      assert.match(authCookie, /SameSite=Strict/i, 'forge_auth deve ser SameSite=Strict');

      if (!json.mustChangePassword) {
        return 'senha do admin ja e definitiva';
      }

      assert.ok(
        ADMIN_NEW_PASSWORD,
        'O administrador exige troca de senha. Defina E2E_ADMIN_NEW_PASSWORD para a nova senha.',
      );
      assert.notEqual(ADMIN_NEW_PASSWORD, adminPassword, 'E2E_ADMIN_NEW_PASSWORD deve ser diferente da senha atual');

      const blocked = await admin.send('GET', '/api/students');
      const blockedResult = await expectJson(blocked, 403, 'GET /api/students antes da troca de senha');
      assert.equal(blockedResult.json.code, 'password_change_required', 'codigo de bloqueio por senha inicial');

      const changed = await admin.send('POST', '/api/auth/change-password', {
        body: { currentPassword: adminPassword, newPassword: ADMIN_NEW_PASSWORD },
      });
      await expectJson(changed, 200, 'POST /api/auth/change-password (admin)');

      const sessionResponse = await admin.send('GET', '/api/auth/session');
      const session = await expectJson(sessionResponse, 200, 'GET /api/auth/session apos troca');
      assert.equal(session.json.authenticated, true, 'sessao deve continuar autenticada');
      assert.equal(session.json.user.mustChangePassword, false, 'mustChangePassword deve ser false');
      assert.equal(session.json.user.role, 'Admin', 'perfil apos troca');

      const oldClient = new SmokeClient('admin-old-password');
      const oldLogin = await oldClient.send('POST', '/api/auth/login', {
        body: { email: adminEmail, password: adminPassword },
      });
      await expectStatus(oldLogin, 401, 'login com a senha antiga do admin');

      return 'API bloqueada antes da troca, senha alterada e senha antiga rejeitada';
    });

    let planId;
    let modalityId;

    await step('Leitura do catalogo pelo administrador', async () => {
      const modalitiesResponse = await admin.send('GET', '/api/modalities');
      const { json: modalities } = await expectJson(modalitiesResponse, 200, 'GET /api/modalities');
      assert.ok(Array.isArray(modalities) && modalities.length > 0, 'catalogo de modalidades vazio');
      const activeModality = modalities.find((item) => item.isActive) || modalities[0];
      modalityId = activeModality.id;

      const plansResponse = await admin.send('GET', '/api/plans');
      const { json: plans } = await expectJson(plansResponse, 200, 'GET /api/plans');
      assert.ok(Array.isArray(plans) && plans.length > 0, 'catalogo de planos vazio');
      const activePlan = plans.find((item) => item.isActive) || plans[0];
      planId = activePlan.id;

      const instructorsResponse = await admin.send('GET', '/api/instructors');
      const { json: instructors } = await expectJson(instructorsResponse, 200, 'GET /api/instructors');
      assert.ok(Array.isArray(instructors), 'resposta de instrutores deve ser uma lista');

      const malformed = await admin.send('POST', '/api/plans', { rawBody: '{not-json' });
      const malformedResult = await expectJson(malformed, 400, 'POST /api/plans com JSON malformado');
      assert.ok(malformedResult.json.message, 'erro de JSON malformado sem mensagem');
      return `${plans.length} planos, ${modalities.length} modalidades, ${instructors.length} instrutores`;
    });

    await step('Ciclo de vida do aluno: criar, buscar, atualizar e desativar (soft delete)', async () => {
      const studentEmail = `smoke.${stamp}@forge.test`;
      const originalName = `Aluno Smoke ${stamp}`;
      const updatedName = `Aluno Smoke Atualizado ${stamp}`;
      const createPayload = {
        fullName: originalName,
        birthDate: '1995-05-10',
        phone: '+5511987650199',
        email: studentEmail,
        address: 'Rua do Smoke, 100',
        guardianName: null,
        guardianPhone: null,
        notes: 'Criado pelo smoke E2E',
        whatsAppOptIn: true,
        status: 'Active',
        planId,
        dueDay: 10,
        planStartDate: null,
        modalities: [{ modalityId, graduation: 'Faixa Branca' }],
      };

      const created = await admin.send('POST', '/api/students', { body: createPayload });
      const createdResult = await expectJson(created, 201, 'POST /api/students');
      const student = createdResult.json;
      assert.ok(student.id, 'aluno criado sem id');
      assert.equal(student.fullName, originalName, 'nome do aluno criado');
      assert.equal(student.email, studentEmail, 'e-mail do aluno criado');
      assert.equal(student.status, 'Active', 'status inicial do aluno');

      const searchResponse = await admin.send(
        'GET',
        `/api/students?search=${encodeURIComponent(studentEmail)}&pageSize=10`,
      );
      const searchResult = await expectJson(searchResponse, 200, 'GET /api/students?search');
      assert.ok(Array.isArray(searchResult.json.items), 'busca de alunos sem items');
      const found = searchResult.json.items.find((item) => item.id === student.id);
      assert.ok(found, 'aluno criado nao encontrado pela busca de e-mail');
      assert.equal(found.fullName, originalName, 'nome divergente na busca');

      const updatePayload = {
        ...createPayload,
        fullName: updatedName,
        notes: 'Atualizado pelo smoke E2E',
      };
      const updated = await admin.send('PUT', `/api/students/${student.id}`, { body: updatePayload });
      const updatedResult = await expectJson(updated, 200, 'PUT /api/students/{id}');
      assert.equal(updatedResult.json.fullName, updatedName, 'nome nao foi atualizado');
      assert.equal(updatedResult.json.notes, 'Atualizado pelo smoke E2E', 'observacoes nao foram atualizadas');

      const deleted = await admin.send('DELETE', `/api/students/${student.id}`);
      await expectStatus(deleted, 204, 'DELETE /api/students/{id}');

      const detailResponse = await admin.send('GET', `/api/students/${student.id}`);
      const detailResult = await expectJson(detailResponse, 200, 'GET /api/students/{id} apos soft delete');
      assert.equal(detailResult.json.status, 'Inactive', 'soft delete deve marcar o aluno como Inactive');
      assert.equal(detailResult.json.fullName, updatedName, 'aluno deve permanecer no historico');
      return `aluno ${student.id} criado, buscado, atualizado e desativado`;
    });

    let receptionEmailForLog;
    await step('Recepcao: operacao permitida (200) e area administrativa bloqueada (403)', async () => {
      let receptionPassword;
      let receptionEmail;
      let receptionFullName = 'Recepcao Smoke E2E';

      if (RECEPTION_EMAIL) {
        receptionEmail = RECEPTION_EMAIL.toLowerCase();
        receptionPassword = RECEPTION_PASSWORD;
        receptionClient = new SmokeClient('reception');
        const loginResponse = await receptionClient.send('POST', '/api/auth/login', {
          body: { email: receptionEmail, password: receptionPassword },
        });
        const loginResult = await expectJson(loginResponse, 200, 'POST /api/auth/login (recepcao)');
        assert.equal(loginResult.json.role, 'Reception', 'perfil da recepcao');
        if (loginResult.json.mustChangePassword) {
          assert.ok(
            RECEPTION_NEW_PASSWORD,
            'A recepcao exige troca de senha. Defina E2E_RECEPTION_NEW_PASSWORD.',
          );
          assert.notEqual(RECEPTION_NEW_PASSWORD, receptionPassword, 'nova senha da recepcao deve ser diferente');
          const blocked = await receptionClient.send('GET', '/api/students');
          const blockedResult = await expectJson(blocked, 403, 'recepcao bloqueada antes da troca de senha');
          assert.equal(blockedResult.json.code, 'password_change_required', 'codigo de troca de senha da recepcao');
          const changed = await receptionClient.send('POST', '/api/auth/change-password', {
            body: { currentPassword: receptionPassword, newPassword: RECEPTION_NEW_PASSWORD },
          });
          await expectJson(changed, 200, 'POST /api/auth/change-password (recepcao)');
        }
      } else {
        receptionEmail = `smoke.reception.${stamp}@forge.test`;
        const tempPassword = 'Smoke@Forge2026!Recepcao1';
        receptionPassword = 'Smoke@Forge2026!Recepcao2';
        const created = await admin.send('POST', '/api/users', {
          body: {
            fullName: receptionFullName,
            email: receptionEmail,
            password: tempPassword,
            role: 'Reception',
          },
        });
        const createdResult = await expectJson(created, 201, 'POST /api/users (recepcao temporaria)');
        assert.equal(createdResult.json.role, 'Reception', 'perfil criado');
        assert.equal(createdResult.json.mustChangePassword, true, 'recepcao temporaria deve exigir troca de senha');
        state.tempReception = {
          id: createdResult.json.id,
          fullName: receptionFullName,
          role: 'Reception',
        };

        receptionClient = new SmokeClient('reception');
        const loginResponse = await receptionClient.send('POST', '/api/auth/login', {
          body: { email: receptionEmail, password: tempPassword },
        });
        const loginResult = await expectJson(loginResponse, 200, 'POST /api/auth/login (recepcao temporaria)');
        assert.equal(loginResult.json.mustChangePassword, true, 'primeiro login da recepcao deve exigir troca');

        const blocked = await receptionClient.send('GET', '/api/students');
        const blockedResult = await expectJson(blocked, 403, 'recepcao bloqueada antes da troca de senha');
        assert.equal(blockedResult.json.code, 'password_change_required', 'codigo de troca de senha');

        const changed = await receptionClient.send('POST', '/api/auth/change-password', {
          body: { currentPassword: tempPassword, newPassword: receptionPassword },
        });
        await expectJson(changed, 200, 'POST /api/auth/change-password (recepcao temporaria)');
      }
      receptionEmailForLog = receptionEmail;

      for (const path of ['/api/students?pageSize=1', '/api/dashboard', '/api/classes', '/api/invoices?pageSize=1']) {
        const response = await receptionClient.send('GET', path);
        await expectJson(response, 200, `recepcao GET ${path}`);
      }

      for (const path of ['/api/users', '/api/settings/gym', '/api/audit']) {
        const response = await receptionClient.send('GET', path);
        await expectStatus(response, 403, `recepcao GET ${path} (admin-only)`);
      }
      const forbiddenMutation = await receptionClient.send('POST', '/api/plans', {
        body: { name: `Plano Proibido ${stamp}`, description: null, monthlyPrice: 99.9, isActive: true },
      });
      await expectStatus(forbiddenMutation, 403, 'recepcao POST /api/plans (admin-only)');
      return `recepcao ${receptionEmail} com 200 operacional e 403 administrativo`;
    });

    await step('Recepcao temporaria e desativada e a sessao e revogada imediatamente', async () => {
      if (!state.tempReception) {
        const logout = await receptionClient.send('POST', '/api/auth/logout');
        await expectStatus(logout, 204, 'logout da recepcao existente');
        return `usuario existente ${receptionEmailForLog} desconectado (nao desativado)`;
      }

      const deactivate = await admin.send('PUT', `/api/users/${state.tempReception.id}`, {
        body: {
          fullName: state.tempReception.fullName,
          role: state.tempReception.role,
          isActive: false,
        },
      });
      await expectJson(deactivate, 200, 'PUT /api/users/{id} desativando recepcao temporaria');
      state.tempReception = null;

      const revoked = await receptionClient.send('GET', '/api/students');
      const revokedResult = await expectJson(revoked, 401, 'recepcao desativada deve perder a sessao');
      assert.equal(revokedResult.json.code, 'account_inactive', 'codigo de conta inativa');
      return 'usuario temporario desativado e cookie rejeitado com 401 account_inactive';
    });

    await step('Webhooks invalidos, malformados e grandes sao rejeitados', async () => {
      const provider = new SmokeClient('webhook-provider');

      const invalidAsaas = await provider.send('POST', '/api/webhooks/payments/asaas', {
        body: { id: `evt_smoke_${stamp}`, event: 'CHECKOUT_PAID' },
        headers: { 'asaas-access-token': 'token-invalido-smoke' },
      });
      await expectJson(invalidAsaas, 401, 'webhook Asaas com token invalido');

      if (ASAAS_WEBHOOK_TOKEN) {
        const malformedAsaas = await provider.send('POST', '/api/webhooks/payments/asaas', {
          rawBody: '{not-json',
          headers: { 'asaas-access-token': ASAAS_WEBHOOK_TOKEN },
        });
        const result = await expectJson(malformedAsaas, 400, 'webhook Asaas com JSON malformado');
        assert.ok(result.json.message, 'erro de JSON malformado do Asaas sem mensagem');
      } else {
        const malformedWithoutToken = await provider.send('POST', '/api/webhooks/payments/asaas', {
          rawBody: '{not-json',
          headers: { 'asaas-access-token': 'token-invalido-smoke' },
        });
        await expectJson(malformedWithoutToken, 401, 'webhook Asaas malformado sem token valido');
      }

      const oversizedAsaas = await provider.send('POST', '/api/webhooks/payments/asaas', {
        rawBody: `{"id":"evt_grande_${stamp}","event":"CHECKOUT_PAID","pad":"${'x'.repeat(300_000)}"}`,
        headers: { 'asaas-access-token': 'token-invalido-smoke' },
      });
      const oversizedAsaasResult = await expectJson(oversizedAsaas, 413, 'webhook Asaas acima de 256 KB');
      assert.ok(oversizedAsaasResult.json.message, '413 do Asaas sem mensagem');

      const badVerify = await provider.send(
        'GET',
        '/api/webhooks/whatsapp?hub.mode=subscribe&hub.verify_token=token-errado-smoke&hub.challenge=12345',
      );
      await expectJson(badVerify, 403, 'verificacao do webhook WhatsApp com token invalido');

      const invalidWhatsApp = await provider.send('POST', '/api/webhooks/whatsapp', {
        body: { object: 'whatsapp_business_account', entry: [] },
        headers: { 'X-Hub-Signature-256': `sha256=${'0'.repeat(64)}` },
      });
      await expectJson(invalidWhatsApp, 401, 'webhook WhatsApp com assinatura invalida');

      if (WHATSAPP_APP_SECRET) {
        const malformedBody = '{not-json';
        const signature = crypto
          .createHmac('sha256', WHATSAPP_APP_SECRET)
          .update(malformedBody, 'utf8')
          .digest('hex');
        const malformedWhatsApp = await provider.send('POST', '/api/webhooks/whatsapp', {
          rawBody: malformedBody,
          headers: { 'X-Hub-Signature-256': `sha256=${signature}` },
        });
        const result = await expectJson(malformedWhatsApp, 400, 'webhook WhatsApp com JSON malformado');
        assert.ok(result.json.message, 'erro de JSON malformado do WhatsApp sem mensagem');
      }

      const oversizedWhatsApp = await provider.send('POST', '/api/webhooks/whatsapp', {
        rawBody: `{"pad":"${'x'.repeat(600_000)}"}`,
        headers: { 'X-Hub-Signature-256': `sha256=${'0'.repeat(64)}` },
      });
      const oversizedWhatsAppResult = await expectJson(oversizedWhatsApp, 413, 'webhook WhatsApp acima de 512 KB');
      assert.ok(oversizedWhatsAppResult.json.message, '413 do WhatsApp sem mensagem');
      const malformedChecks = [
        ASAAS_WEBHOOK_TOKEN ? 'Asaas malformado 400' : 'Asaas malformado sem token 401',
        WHATSAPP_APP_SECRET ? 'WhatsApp malformado 400' : 'WhatsApp assinatura invalida 401',
      ];
      return `autenticacao 401, verificacao 403, payloads grandes 413; ${malformedChecks.join(', ')}`;
    });

    await step('Link publico de pagamento invalido retorna 404 sem vazar Referer', async () => {
      const publicClient = new SmokeClient('public-pay');
      const response = await publicClient.send('GET', '/api/public/pay/smoke-token-inexistente-1234567890');
      const { text } = await expectStatus(response, 404, 'GET /api/public/pay/{token invalido}');
      assert.match(response.headers.get('content-type') || '', /text\/html/i, 'link publico deve responder HTML');
      assert.match(text, /Pagamento|link de pagamento/i, 'pagina de link indisponivel sem texto esperado');
      assertSingleHeader(response, 'referrer-policy', 'no-referrer', 'GET /api/public/pay');
      assertSingleHeader(response, 'x-content-type-options', 'nosniff', 'GET /api/public/pay');
      assertSingleHeader(response, 'x-frame-options', 'DENY', 'GET /api/public/pay');
      assertSingleHeader(response, 'permissions-policy', PERMISSIONS_POLICY, 'GET /api/public/pay');
      assertSingleHeader(response, 'cross-origin-opener-policy', 'same-origin', 'GET /api/public/pay');
      assertSingleHeader(response, 'strict-transport-security', HSTS, 'GET /api/public/pay');
      assertSingleHeader(response, 'cache-control', 'no-store', 'GET /api/public/pay');
      assertSingleHeader(response, 'pragma', 'no-cache', 'GET /api/public/pay');
      assertSingleHeader(response, 'content-security-policy', API_CSP, 'GET /api/public/pay');
      return '404 com Referrer-Policy no-referrer e cabecalhos unicos';
    });

    await step('Logout do administrador encerra a sessao', async () => {
      const logout = await admin.send('POST', '/api/auth/logout');
      await expectStatus(logout, 204, 'POST /api/auth/logout (admin)');
      state.adminLoggedOut = true;

      const afterLogout = await admin.send('GET', '/api/students');
      await expectStatus(afterLogout, 401, 'GET /api/students apos logout');

      const sessionResponse = await admin.send('GET', '/api/auth/session');
      const session = await expectJson(sessionResponse, 200, 'GET /api/auth/session apos logout');
      assert.equal(session.json.authenticated, false, 'sessao deve ser anonima apos logout');
      return '204 no logout e cookie sem acesso';
    });

    console.log('\nSmoke E2E concluido com sucesso.');
  } finally {
    if (state.tempReception && !state.adminLoggedOut) {
      try {
        const cleanup = await admin.send('PUT', `/api/users/${state.tempReception.id}`, {
          body: {
            fullName: state.tempReception.fullName,
            role: state.tempReception.role,
            isActive: false,
          },
        });
        const text = await cleanup.text();
        if (cleanup.status === 200) {
          console.log(`Limpeza: recepcao temporaria ${state.tempReception.id} desativada.`);
          state.tempReception = null;
        } else {
          console.error(
            `Limpeza: falha ao desativar recepcao temporaria ${state.tempReception.id} (HTTP ${cleanup.status}): ${text.slice(0, 300)}`,
          );
        }
      } catch (error) {
        console.error(`Limpeza: erro ao desativar recepcao temporaria: ${error.message}`);
      }
    }
  }
}

main().catch((error) => {
  console.error(`\nSmoke E2E falhou: ${error.message}`);
  process.exitCode = 1;
});
