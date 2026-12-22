import { expect, type Page } from '@playwright/test';
import { randomBytes } from 'node:crypto';

export const BASE_URL = (process.env.E2E_BASE_URL || 'http://localhost:8080').replace(/\/+$/, '');

export interface Credentials {
  email: string;
  password: string;
}

export interface ApiResult<T = any> {
  status: number;
  json: T;
}

function requiredEnv(name: string): string {
  const value = process.env[name]?.trim();
  if (!value) {
    throw new Error(
      `Variável de ambiente obrigatória ausente: ${name}. Defina E2E_ADMIN_EMAIL e E2E_ADMIN_PASSWORD antes de rodar "npm run e2e".`,
    );
  }
  return value;
}

export function adminCredentials(): Credentials {
  return { email: requiredEnv('E2E_ADMIN_EMAIL'), password: requiredEnv('E2E_ADMIN_PASSWORD') };
}

export function receptionCredentials(): Credentials | null {
  const email = process.env.E2E_RECEPTION_EMAIL?.trim() ?? '';
  const password = process.env.E2E_RECEPTION_PASSWORD ?? '';
  if (!email && !password) return null;
  if (!email || !password) {
    throw new Error('Informe E2E_RECEPTION_EMAIL e E2E_RECEPTION_PASSWORD juntos, ou nenhum dos dois.');
  }
  return { email, password };
}

export function uniqueStamp(): string {
  return `${Date.now().toString(36)}-${randomBytes(3).toString('hex')}`;
}

/** Fills the login form and waits for the SPA to leave /login (to '/' or '/alterar-senha'). */
export async function login(page: Page, email: string, password: string): Promise<void> {
  await page.goto('/login');
  await expect(page.locator('#login-email')).toBeVisible();
  await page.locator('#login-email').fill(email);
  await page.locator('#login-password').fill(password);

  const loginResponse = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/auth/login' && response.request().method() === 'POST',
  );
  await page.getByRole('button', { name: 'Acessar o Forge' }).click();
  const response = await loginResponse;
  expect(response.ok(), `Falha no login de ${email}: HTTP ${response.status()}`).toBe(true);
  await expect.poll(() => new URL(page.url()).pathname).not.toBe('/login');
}

export async function loginAsAdmin(page: Page): Promise<void> {
  const admin = adminCredentials();
  await login(page, admin.email, admin.password);
  await expect(page).toHaveURL((url) => url.pathname === '/');
  await expect(page.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();
}

export async function expectToast(page: Page, text: string): Promise<void> {
  await expect(page.locator('[data-sonner-toast]').filter({ hasText: text }).first()).toBeVisible();
}

/**
 * Calls the API from inside the page using the browser session (cookies + double-submit CSRF token).
 * Useful to assert server-side authorization independently from what the UI chooses to render.
 */
export async function pageApi<T = any>(page: Page, method: string, apiPath: string, body?: unknown): Promise<ApiResult<T>> {
  return page.evaluate(
    async ({ method, path, body }) => {
      const upper = method.toUpperCase();
      const headers: Record<string, string> = { Accept: 'application/json' };
      if (body !== undefined) headers['Content-Type'] = 'application/json';

      const readCookie = (name: string): string | null => {
        const prefix = `${name}=`;
        for (const part of document.cookie.split(';')) {
          const trimmed = part.trim();
          if (trimmed.startsWith(prefix)) return decodeURIComponent(trimmed.slice(prefix.length));
        }
        return null;
      };

      if (!['GET', 'HEAD', 'OPTIONS'].includes(upper)) {
        let token = readCookie('forge_csrf');
        if (!token) {
          await fetch('/api/auth/csrf', { credentials: 'include' });
          token = readCookie('forge_csrf');
        }
        if (token) headers['X-CSRF-Token'] = token;
      }

      const response = await fetch(path, {
        method: upper,
        headers,
        credentials: 'include',
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      const text = await response.text();
      let json: unknown = null;
      if (text) {
        try {
          json = JSON.parse(text);
        } catch {
          json = text;
        }
      }
      return { status: response.status, json };
    },
    { method, path: apiPath, body },
  ) as Promise<ApiResult<T>>;
}

export async function expectNoHorizontalOverflow(page: Page, label: string): Promise<void> {
  const metrics = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }));
  expect(
    metrics.scrollWidth,
    `${label}: conteúdo excede a largura da tela (${metrics.scrollWidth}px > ${metrics.innerWidth}px)`,
  ).toBeLessThanOrEqual(metrics.innerWidth + 1);
}
