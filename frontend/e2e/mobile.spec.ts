import { expect, test } from '@playwright/test';
import { adminCredentials, expectNoHorizontalOverflow, login, pageApi } from './helpers';

test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });

test('mobile: login, menu lateral, alunos em cards, senha e logout', async ({ page }) => {
  test.setTimeout(90_000);
  const admin = adminCredentials();

  await login(page, admin.email, admin.password);
  await expect(page).toHaveURL((url) => url.pathname === '/');
  await expect(page.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();

  // Em telas pequenas a sidebar fica oculta e o cabeçalho oferece o menu.
  await expect(page.locator('aside')).toBeHidden();
  const menuButton = page.getByRole('button', { name: 'Abrir menu' });
  await expect(menuButton).toBeVisible();
  await expect(page.getByRole('button', { name: 'Minha conta e senha' })).toBeVisible();
  await expectNoHorizontalOverflow(page, 'Dashboard mobile');

  await menuButton.click();
  const menu = page.getByRole('dialog', { name: 'Menu de navegação' });
  await expect(menu).toBeVisible();
  for (const label of ['Dashboard', 'Alunos', 'Turmas', 'Mensalidades', 'Configurações']) {
    await expect(menu.getByRole('link', { name: label, exact: true })).toBeVisible();
  }
  await expect(menu.getByRole('button', { name: 'Sair', exact: true })).toBeVisible();

  await menu.getByRole('link', { name: 'Alunos', exact: true }).click();
  await expect(page).toHaveURL((url) => url.pathname === '/alunos');
  await expect(page.getByRole('heading', { level: 1, name: 'Alunos' })).toBeVisible();
  await expect(menu).toBeHidden();

  // Lista em cards: a tabela desktop fica oculta e os cards aparecem quando há alunos.
  await expect(page.locator('main table').first()).toBeHidden();
  await expectNoHorizontalOverflow(page, 'Alunos mobile');
  const students = await pageApi<{ total: number }>(page, 'GET', '/api/students?pageSize=1');
  expect(students.status).toBe(200);
  if (students.json.total > 0) {
    await expect(page.locator('main a[href^="/alunos/"]:visible').first()).toBeVisible();
  }

  await page.getByRole('button', { name: 'Minha conta e senha' }).click();
  const passwordDialog = page.getByRole('dialog', { name: 'Alterar minha senha' });
  await expect(passwordDialog).toBeVisible();
  await passwordDialog.getByRole('button', { name: 'Cancelar' }).click();
  await expect(passwordDialog).toBeHidden();

  await menuButton.click();
  await expect(menu).toBeVisible();
  await menu.getByRole('button', { name: 'Sair', exact: true }).click();
  await expect(page).toHaveURL((url) => url.pathname === '/login');
  await expect(page.locator('#login-email')).toBeVisible();
  await expectNoHorizontalOverflow(page, 'Login mobile');
});
