import { expect, test } from '@playwright/test';
import { expectToast, loginAsAdmin, pageApi, uniqueStamp } from './helpers';

test.describe('Autenticação', () => {
  test('rotas protegidas redirecionam anônimos e credenciais inválidas mostram erro', async ({ page }) => {
    await page.goto('/alunos');
    await expect(page).toHaveURL((url) => url.pathname === '/login');
    await expect(page.locator('#login-email')).toBeVisible();

    await page.getByRole('button', { name: 'Acessar o Forge' }).click();
    await expect(page.getByRole('alert')).toContainText('Informe e-mail e senha para entrar.');

    // Use a non-existent account so the admin does not accumulate failed login attempts (lockout).
    const unknownEmail = `inexistente.${uniqueStamp()}@forge.test`;
    await page.locator('#login-email').fill(unknownEmail);
    await page.locator('#login-password').fill('Credencial@Invalida2026!');
    await page.getByRole('button', { name: 'Acessar o Forge' }).click();
    await expect(page.getByRole('alert')).toContainText('E-mail ou senha inválidos.');
    await expect(page.locator('#login-password')).toHaveValue('');
  });

  test('administrador entra com cookie protegido, vê a navegação completa e encerra a sessão', async ({ page }) => {
    await loginAsAdmin(page);

    const session = await pageApi<{ user: { fullName: string; role: string } }>(page, 'GET', '/api/auth/session');
    expect(session.status).toBe(200);
    expect(session.json.user.role).toBe('Admin');

    const cookies = await page.context().cookies();
    const auth = cookies.find((cookie) => cookie.name === 'forge_auth');
    expect(auth, 'cookie forge_auth ausente após o login').toBeTruthy();
    expect(auth!.httpOnly).toBe(true);
    expect(auth!.sameSite).toBe('Strict');
    expect(auth!.path).toBe('/');
    // HttpOnly means JavaScript cannot read the session cookie.
    expect(await page.evaluate(() => document.cookie)).not.toContain('forge_auth=');

    const sidebar = page.locator('aside');
    await expect(sidebar.getByText(session.json.user.fullName, { exact: true })).toBeVisible();
    await expect(sidebar.getByText('Administrador', { exact: true })).toBeVisible();
    const nav = page.getByRole('navigation', { name: 'Navegação principal' });
    for (const label of ['Dashboard', 'Alunos', 'Turmas', 'Mensalidades', 'Configurações']) {
      await expect(nav.getByRole('link', { name: label, exact: true })).toBeVisible();
    }

    await sidebar.getByRole('button', { name: 'Sair', exact: true }).click();
    await expectToast(page, 'Sessão encerrada com segurança.');
    await expect(page).toHaveURL((url) => url.pathname === '/login');

    const afterLogout = await pageApi<{ authenticated: boolean }>(page, 'GET', '/api/auth/session');
    expect(afterLogout.status).toBe(200);
    expect(afterLogout.json.authenticated).toBe(false);

    await page.goto('/alunos');
    await expect(page).toHaveURL((url) => url.pathname === '/login');
  });
});
