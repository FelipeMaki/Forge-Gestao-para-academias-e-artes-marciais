import { expect, test } from '@playwright/test';
import { expectToast, loginAsAdmin, pageApi, uniqueStamp } from './helpers';

test.describe('Ciclo de vida do aluno', () => {
  test('administrador cadastra, busca, edita e inativa um aluno', async ({ page }) => {
    test.setTimeout(120_000);
    const stamp = uniqueStamp();
    const originalName = `Aluno E2E ${stamp}`;
    const updatedName = `Aluno E2E Editado ${stamp}`;
    const email = `e2e.student.${stamp}@forge.test`;
    const originalNotes = 'Aluno criado pelo E2E Playwright.';
    const updatedNotes = 'Aluno atualizado pelo E2E Playwright.';
    let studentId: string | null = null;
    let deactivated = false;

    try {
      await loginAsAdmin(page);
      await page.goto('/alunos');
      await expect(page.getByRole('heading', { level: 1, name: 'Alunos' })).toBeVisible();

      await test.step('cadastrar aluno com plano e modalidade', async () => {
        await page.getByRole('button', { name: 'Novo aluno' }).first().click();
        const dialog = page.getByRole('dialog', { name: 'Novo aluno' });
        await expect(dialog).toBeVisible();

        await dialog.locator('#student-name').fill(originalName);
        await dialog.locator('#student-phone').fill('(11) 98765-0199');
        await dialog.locator('#student-email').fill(email);

        const planSelect = dialog.locator('#student-plan');
        await expect(planSelect.locator('option')).not.toHaveCount(1);
        await planSelect.selectOption({ index: 1 });
        await expect(dialog.locator('#student-due-day')).toBeVisible();
        await dialog.locator('#student-due-day').fill('12');

        const modalityButton = dialog.locator('button[aria-pressed]').filter({ hasText: 'Jiu-Jitsu' }).first();
        await expect(modalityButton).toBeVisible();
        await modalityButton.click();
        await expect(modalityButton).toHaveAttribute('aria-pressed', 'true');
        await dialog.getByLabel('Graduação em Jiu-Jitsu').fill('Faixa Azul');

        await dialog.locator('#student-notes').fill(originalNotes);
        await dialog.getByRole('button', { name: 'Cadastrar aluno' }).click();

        await expectToast(page, 'Aluno cadastrado com sucesso.');
        await expect(dialog).toBeHidden();
      });

      await test.step('buscar pelo e-mail e abrir a ficha', async () => {
        await page.locator('#students-search').fill(email);
        const studentLink = page.locator('main a[href^="/alunos/"]:visible').filter({ hasText: originalName });
        await expect(studentLink).toHaveCount(1, { timeout: 15_000 });
        await studentLink.click();

        await expect(page).toHaveURL((url) => /^\/alunos\/[0-9a-f-]{36}$/i.test(url.pathname));
        studentId = new URL(page.url()).pathname.split('/').pop() ?? null;
        await expect(page.getByRole('heading', { level: 1, name: originalName })).toBeVisible();
        await expect(page.getByText(originalNotes)).toBeVisible();
        await expect(page.getByText('Faixa Azul')).toBeVisible();
      });

      await test.step('editar nome e observações na ficha', async () => {
        await page.getByRole('button', { name: 'Editar', exact: true }).click();
        const dialog = page.getByRole('dialog', { name: 'Editar aluno' });
        await expect(dialog).toBeVisible();
        await expect(dialog.locator('#student-name')).toHaveValue(originalName);
        await expect(dialog.getByLabel('Graduação em Jiu-Jitsu')).toHaveValue('Faixa Azul');

        await dialog.locator('#student-name').fill(updatedName);
        await dialog.locator('#student-notes').fill(updatedNotes);
        await dialog.getByRole('button', { name: 'Salvar alterações' }).click();

        await expectToast(page, 'Aluno atualizado com sucesso.');
        await expect(dialog).toBeHidden();
        await expect(page.getByRole('heading', { level: 1, name: updatedName })).toBeVisible();
        await expect(page.getByText(updatedNotes)).toBeVisible();
      });

      await test.step('inativar pela ficha do aluno', async () => {
        await page.getByRole('button', { name: 'Inativar', exact: true }).click();
        const confirmDialog = page.getByRole('dialog', { name: 'Inativar aluno' });
        await expect(confirmDialog).toBeVisible();
        await expect(confirmDialog).toContainText(updatedName);
        await confirmDialog.getByRole('button', { name: 'Inativar aluno' }).click();

        await expectToast(page, 'Aluno inativado.');
        await expect(confirmDialog).toBeHidden();
        deactivated = true;
        await expect(page.getByRole('button', { name: 'Reativar aluno' })).toBeVisible();
        await expect(page.locator('main').getByText('Inativo', { exact: true }).first()).toBeVisible();
      });
    } finally {
      if (!deactivated && studentId) {
        try {
          const response = await pageApi(page, 'DELETE', `/api/students/${studentId}`);
          if (![204, 401].includes(response.status)) {
            console.warn(`Limpeza: falha ao inativar aluno ${studentId}: HTTP ${response.status}`);
          }
        } catch (error) {
          console.warn(`Limpeza: erro ao inativar aluno ${studentId}: ${(error as Error).message}`);
        }
      }
    }
  });
});
