import { defineConfig, devices } from '@playwright/test';

// Browser E2E suite. It runs against an already running Forge stack (local compose or CI)
// and shares the same environment contract as scripts/e2e/smoke.mjs:
//   E2E_BASE_URL          URL pública da stack (padrão: http://localhost:8080)
//   E2E_ADMIN_EMAIL       e-mail do administrador (obrigatória)
//   E2E_ADMIN_PASSWORD    senha atual do administrador (obrigatória)
//   E2E_RECEPTION_EMAIL   usuário de recepção já ativo, sem troca de senha pendente (opcional)
//   E2E_RECEPTION_PASSWORD senha atual da recepção (opcional, junto com o e-mail)
const baseURL = (process.env.E2E_BASE_URL || 'http://localhost:8080').replace(/\/+$/, '');

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  // The API rate-limits logins per client (20/min) and some specs share catalog state.
  workers: 1,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: {
    timeout: 10_000,
  },
  reporter: [
    ['list'],
    ['html', { open: 'never', outputFolder: 'playwright-report' }],
  ],
  use: {
    baseURL,
    locale: 'pt-BR',
    timezoneId: 'America/Sao_Paulo',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'off',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } },
    },
  ],
});
