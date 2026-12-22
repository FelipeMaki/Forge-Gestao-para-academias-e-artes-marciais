import { expect, test } from '@playwright/test';
import { BASE_URL, expectToast, login, loginAsAdmin, pageApi, uniqueStamp } from './helpers';

test('novo usuário da recepção troca a senha inicial e perde o acesso ao ser desativado', async ({ page, browser }) => {
  test.setTimeout(120_000);
  const stamp = uniqueStamp();
  const fullName = `Recepção E2E ${stamp}`;
  const email = `e2e.reception.${stamp}@forge.test`;
  const initialPassword = 'E2e@Forge2026!Inicial';
  const newPassword = 'E2e@Forge2026!Definitiva';
  let deactivated = false;

  const tempContext = await browser.newContext({
    baseURL: BASE_URL,
    viewport: { width: 1440, height: 900 },
    locale: 'pt-BR',
    timezoneId: 'America/Sao_Paulo',
  });

  try {
    await loginAsAdmin(page);

    await test.step('admin cria usuário de recepção com senha inicial', async () => {
      await page.goto('/configuracoes');
      const sections = page.getByRole('navigation', { name: 'Seções de configurações' });
      await sections.getByRole('button', { name: 'Equipe', exact: true }).click();
      await page.getByRole('button', { name: 'Novo usuário' }).click();

      const dialog = page.getByRole('dialog', { name: 'Novo usuário' });
      await expect(dialog).toBeVisible();
      await dialog.locator('#team-name').fill(fullName);
      await dialog.locator('#team-email').fill(email);
      await dialog.locator('#team-role').selectOption('Reception');
      await dialog.locator('#team-password').fill(initialPassword);
      await dialog.getByRole('button', { name: 'Criar usuário' }).click();

      const credentials = page.getByRole('dialog', { name: 'Usuário criado' });
      await expect(credentials).toBeVisible();
      await expect(credentials).toContainText(email);
      await expect(credentials).toContainText(initialPassword);
      await credentials.getByRole('button', { name: 'Concluir' }).click();
      await expect(credentials).toBeHidden();
      await expect(page.getByText(email, { exact: true })).toBeVisible();
    });

    const tempPage = await tempContext.newPage();

    await test.step('primeiro acesso redireciona para a troca de senha e a API bloqueia o restante', async () => {
      await login(tempPage, email, initialPassword);
      await expect(tempPage).toHaveURL((url) => url.pathname === '/alterar-senha');
      await expect(tempPage.getByRole('heading', { name: 'Crie sua nova senha' })).toBeVisible();
      await expect(tempPage.getByText(fullName)).toBeVisible();

      const blocked = await pageApi<{ code?: string }>(tempPage, 'GET', '/api/students');
      expect(blocked.status).toBe(403);
      expect(blocked.json.code).toBe('password_change_required');

      await tempPage.goto('/alunos');
      await expect(tempPage).toHaveURL((url) => url.pathname === '/alterar-senha');
    });

    await test.step('usuário define a nova senha e entra no Dashboard', async () => {
      await tempPage.locator('#force-current').fill(initialPassword);
      await tempPage.locator('#force-new').fill(newPassword);
      await tempPage.locator('#force-confirm').fill(newPassword);
      await tempPage.getByRole('button', { name: 'Salvar senha e continuar' }).click();

      await expect(tempPage).toHaveURL((url) => url.pathname === '/');
      await expect(tempPage.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();
      const session = await pageApi<{ authenticated: boolean; user: { role: string; mustChangePassword: boolean } }>(
        tempPage,
        'GET',
        '/api/auth/session',
      );
      expect(session.status).toBe(200);
      expect(session.json.authenticated).toBe(true);
      expect(session.json.user.role).toBe('Reception');
      expect(session.json.user.mustChangePassword).toBe(false);
    });

    await test.step('recepção opera o sistema sem acesso à área administrativa', async () => {
      const nav = tempPage.getByRole('navigation', { name: 'Navegação principal' });
      await expect(nav.getByRole('link', { name: 'Alunos', exact: true })).toBeVisible();
      await expect(nav.getByRole('link', { name: 'Configurações', exact: true })).toHaveCount(0);
      await expect(tempPage.locator('aside').getByText(fullName, { exact: true })).toBeVisible();
      await expect(tempPage.locator('aside').getByText('Recepção', { exact: true })).toBeVisible();

      await tempPage.goto('/configuracoes');
      await expect(tempPage).toHaveURL((url) => url.pathname === '/');
      await expect(tempPage.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();

      const users = await pageApi(tempPage, 'GET', '/api/users');
      expect(users.status).toBe(403);
      const settings = await pageApi(tempPage, 'GET', '/api/settings/gym');
      expect(settings.status).toBe(403);
      const students = await pageApi(tempPage, 'GET', '/api/students?pageSize=1');
      expect(students.status).toBe(200);
    });

    await test.step('admin desativa o usuário e a sessão aberta é revogada imediatamente', async () => {
      const editButton = page.getByRole('button', { name: `Editar usuário ${fullName}` });
      await expect(editButton).toBeVisible();
      await editButton.click();

      const dialog = page.getByRole('dialog', { name: 'Editar usuário' });
      await expect(dialog).toBeVisible();
      await expect(dialog.locator('#team-edit-name')).toHaveValue(fullName);
      const activeSwitch = dialog.locator('#team-edit-active');
      await expect(activeSwitch).toHaveAttribute('aria-checked', 'true');
      await activeSwitch.click();
      await expect(activeSwitch).toHaveAttribute('aria-checked', 'false');
      await dialog.getByRole('button', { name: 'Salvar alterações' }).click();

      await expectToast(page, 'Usuário atualizado.');
      await expect(dialog).toBeHidden();
      deactivated = true;

      const row = page.locator('li').filter({ hasText: email });
      await expect(row.getByText('Inativo', { exact: true })).toBeVisible();

      const [revoked] = await Promise.all([
        tempPage.waitForResponse(
          (response) => new URL(response.url()).pathname === '/api/students' && response.request().method() === 'GET',
        ),
        tempPage.getByRole('navigation', { name: 'Navegação principal' }).getByRole('link', { name: 'Alunos', exact: true }).click(),
      ]);
      expect(revoked.status()).toBe(401);
      expect((await revoked.json()).code).toBe('account_inactive');
      await expect(tempPage).toHaveURL((url) => url.pathname === '/login');
      await expect(tempPage.locator('#login-email')).toBeVisible();

      // A conta inativa também não consegue autenticar novamente.
      await tempPage.locator('#login-email').fill(email);
      await tempPage.locator('#login-password').fill(newPassword);
      await tempPage.getByRole('button', { name: 'Acessar o Forge' }).click();
      await expect(tempPage.getByRole('alert')).toContainText('E-mail ou senha inválidos.');
    });
  } finally {
    if (!deactivated) {
      try {
        const users = await pageApi<Array<{ id: string; email: string; fullName: string; role: string; isActive: boolean }>>(
          page,
          'GET',
          '/api/users',
        );
        if (users.status === 200) {
          const user = users.json.find((item) => item.email?.toLowerCase() === email);
          if (user && user.isActive) {
            await pageApi(page, 'PUT', `/api/users/${user.id}`, {
              fullName: user.fullName,
              role: user.role,
              isActive: false,
            });
          }
        }
      } catch (error) {
        console.warn(`Limpeza: não foi possível desativar o usuário temporário ${email}: ${(error as Error).message}`);
      }
    }
    await tempContext.close();
  }
});
