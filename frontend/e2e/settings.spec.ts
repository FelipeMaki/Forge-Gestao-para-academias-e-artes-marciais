import { expect, test } from '@playwright/test';
import { expectToast, loginAsAdmin, uniqueStamp } from './helpers';

test.describe('Configurações administrativas', () => {
  test('administrador cria e edita modalidade e plano', async ({ page }) => {
    test.setTimeout(90_000);
    const stamp = uniqueStamp();
    const modalityName = `E2E Modalidade ${stamp}`;
    const modalityUpdated = `E2E Modalidade Editada ${stamp}`;
    const planName = `E2E Plano ${stamp}`;
    const planUpdated = `E2E Plano Editado ${stamp}`;

    await loginAsAdmin(page);
    await page.goto('/configuracoes');
    await expect(page.getByRole('heading', { level: 1, name: 'Configurações' })).toBeVisible();

    const sections = page.getByRole('navigation', { name: 'Seções de configurações' });
    await expect(sections.getByRole('button', { name: 'Academia', exact: true })).toHaveAttribute('aria-current', 'page');

    await test.step('modalidade: criar e editar', async () => {
      await sections.getByRole('button', { name: 'Modalidades', exact: true }).click();
      await page.getByRole('button', { name: 'Nova modalidade' }).click();

      const createDialog = page.getByRole('dialog', { name: 'Nova modalidade' });
      await expect(createDialog).toBeVisible();
      await createDialog.locator('#modality-name').fill(modalityName);
      await createDialog.locator('#modality-type').selectOption('MartialArt');
      await createDialog.locator('#modality-order').fill('42');
      await createDialog.locator('#modality-color').fill('#12AB34');
      await createDialog.getByRole('button', { name: 'Criar modalidade' }).click();

      await expectToast(page, 'Modalidade criada.');
      await expect(createDialog).toBeHidden();
      await expect(page.getByText(modalityName, { exact: true })).toBeVisible();

      await page.getByRole('button', { name: `Editar modalidade ${modalityName}` }).click();
      const editDialog = page.getByRole('dialog', { name: 'Editar modalidade' });
      await expect(editDialog).toBeVisible();
      await expect(editDialog.locator('#modality-name')).toHaveValue(modalityName);
      await editDialog.locator('#modality-name').fill(modalityUpdated);
      await editDialog.locator('#modality-order').fill('7');
      await editDialog.getByRole('button', { name: 'Salvar alterações' }).click();

      await expectToast(page, 'Modalidade atualizada.');
      await expect(editDialog).toBeHidden();
      await expect(page.getByText(modalityUpdated, { exact: true })).toBeVisible();
      await expect(page.getByText(modalityName, { exact: true })).toHaveCount(0);
    });

    await test.step('plano: criar e editar', async () => {
      await sections.getByRole('button', { name: 'Planos', exact: true }).click();
      await page.getByRole('button', { name: 'Novo plano' }).click();

      const createDialog = page.getByRole('dialog', { name: 'Novo plano' });
      await expect(createDialog).toBeVisible();
      await createDialog.locator('#plan-name').fill(planName);
      await createDialog.locator('#plan-price').fill('123,45');
      await createDialog.locator('#plan-description').fill('Plano criado pelo E2E Playwright.');
      await createDialog.getByRole('button', { name: 'Criar plano' }).click();

      await expectToast(page, 'Plano criado.');
      await expect(createDialog).toBeHidden();
      const createdItem = page.locator('li').filter({ hasText: planName });
      await expect(createdItem).toContainText('123,45');
      await expect(createdItem.getByText('Ativo', { exact: true })).toBeVisible();

      await page.getByRole('button', { name: `Editar plano ${planName}` }).click();
      const editDialog = page.getByRole('dialog', { name: 'Editar plano' });
      await expect(editDialog).toBeVisible();
      await expect(editDialog.locator('#plan-price')).toHaveValue('123,45');
      await editDialog.locator('#plan-name').fill(planUpdated);
      await editDialog.locator('#plan-price').fill('199,90');
      await editDialog.locator('#plan-description').fill('Plano atualizado pelo E2E Playwright.');
      await editDialog.getByRole('button', { name: 'Salvar alterações' }).click();

      await expectToast(page, 'Plano atualizado.');
      await expect(editDialog).toBeHidden();
      const updatedItem = page.locator('li').filter({ hasText: planUpdated });
      await expect(updatedItem).toBeVisible();
      await expect(updatedItem).toContainText('199,90');
      await expect(updatedItem).toContainText('Plano atualizado pelo E2E Playwright.');
      await expect(page.locator('li').filter({ hasText: planName })).toHaveCount(0);
    });
  });
});
