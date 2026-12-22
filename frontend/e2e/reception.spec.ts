import { expect, test } from '@playwright/test';
import { login, pageApi, receptionCredentials } from './helpers';

// Conta de recepção já existente e sem troca de senha pendente (ex.: recepção demo do seed).
// A criação de usuário e a troca obrigatória de senha são cobertas em team-password.spec.ts.
const reception = receptionCredentials();

test.describe('Perfil de recepção', () => {
  test.skip(
    !reception,
    'Defina E2E_RECEPTION_EMAIL e E2E_RECEPTION_PASSWORD para validar uma conta de recepção existente.',
  );

  test('recepção opera o dia a dia sem acessar Configurações', async ({ page }) => {
    const credentials = reception!;
    await login(page, credentials.email, credentials.password);
    await expect(page).toHaveURL((url) => url.pathname === '/');
    await expect(page.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();

    const nav = page.getByRole('navigation', { name: 'Navegação principal' });
    for (const label of ['Dashboard', 'Alunos', 'Turmas', 'Mensalidades']) {
      await expect(nav.getByRole('link', { name: label, exact: true })).toBeVisible();
    }
    await expect(nav.getByRole('link', { name: 'Configurações', exact: true })).toHaveCount(0);
    await expect(page.locator('aside').getByText('Recepção', { exact: true })).toBeVisible();

    // A rota administrativa não é renderizada e a API administrativa responde 403.
    await page.goto('/configuracoes');
    await expect(page).toHaveURL((url) => url.pathname === '/');
    await expect(page.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();

    const users = await pageApi(page, 'GET', '/api/users');
    expect(users.status).toBe(403);
    const settings = await pageApi(page, 'GET', '/api/settings/gym');
    expect(settings.status).toBe(403);
    const audit = await pageApi(page, 'GET', '/api/audit');
    expect(audit.status).toBe(403);
    const students = await pageApi(page, 'GET', '/api/students?pageSize=1');
    expect(students.status).toBe(200);

    for (const [label, path, heading] of [
      ['Alunos', '/alunos', 'Alunos'],
      ['Turmas', '/turmas', 'Turmas'],
      ['Mensalidades', '/mensalidades', 'Mensalidades'],
    ] as const) {
      await nav.getByRole('link', { name: label, exact: true }).click();
      await expect(page).toHaveURL((url) => url.pathname === path);
      await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
    }
  });
});
