import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthContext, type AuthContextValue } from '../auth/auth-context';
import type { GymSettings, Modality, PaymentSettings, Plan, WhatsAppSettings } from '../lib/types';
import { SettingsPage } from './SettingsPage';

vi.mock('sonner', () => ({
  toast: { success: vi.fn(), error: vi.fn() },
}));

const gym: GymSettings = {
  id: 1,
  name: 'Forge Academia',
  legalName: null,
  document: null,
  phone: null,
  email: null,
  address: null,
  city: null,
  state: null,
  zipCode: null,
  defaultDueDay: 10,
  updatedAt: '2026-12-21T10:00:00Z',
};

const whatsapp: WhatsAppSettings = {
  enabled: false,
  templateName: 'mensalidade_vencida',
  templateLanguage: 'pt_BR',
  reminderDays: [1, 3, 7],
  maxRemindersPerInvoice: 3,
  sendWindowStart: '09:00',
  sendWindowEnd: '18:00',
  sendWeekdaysOnly: true,
  updatedAt: '2026-12-21T10:00:00Z',
  integrationConfigured: false,
  paymentsConfigured: false,
  publicPaymentBaseUrl: 'http://localhost:8080/api/public/pay',
};

const payments: PaymentSettings = {
  provider: 'Asaas',
  configured: false,
  environment: 'sandbox',
  webhookTokenConfigured: false,
  webhookUrl: 'http://localhost:8080/api/webhooks/payments/asaas',
  checkoutExpiryMinutes: 1440,
};

const modalities: Modality[] = [
  { id: 'modality-1', name: 'Kickboxing', type: 'MartialArt', color: '#F25A1C', sortOrder: 1, isActive: true, createdAt: '2026-12-21T10:00:00Z' },
];

const plans: Plan[] = [
  { id: 'plan-1', name: 'Plano Mensal', description: null, monthlyPrice: 129.9, isActive: true, createdAt: '2026-12-21T10:00:00Z' },
];

const authValue: AuthContextValue = {
  loading: false,
  session: {
    authenticated: true,
    gymName: 'Forge Academia',
    user: {
      id: 'admin-1',
      fullName: 'Admin Forge',
      email: 'admin@forge.local',
      role: 'Admin',
      mustChangePassword: false,
    },
  },
  refresh: vi.fn(async () => null),
  login: vi.fn(async () => undefined),
  logout: vi.fn(async () => undefined),
};

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
}

function renderSettings(entry: string) {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false, staleTime: 0 } },
  });
  render(
    <QueryClientProvider client={client}>
      <AuthContext.Provider value={authValue}>
        <MemoryRouter initialEntries={[entry]}>
          <Routes>
            <Route path="/configuracoes" element={<SettingsPage />} />
          </Routes>
        </MemoryRouter>
      </AuthContext.Provider>
    </QueryClientProvider>,
  );
}

describe('SettingsPage', () => {
  const fetchMock = vi.fn<typeof fetch>();
  let deleteModalityResponse: () => Response;
  let deletePlanResponse: () => Response;

  beforeEach(() => {
    fetchMock.mockReset();
    vi.mocked(toast.success).mockReset();
    vi.mocked(toast.error).mockReset();
    deleteModalityResponse = () => new Response(null, { status: 204 });
    deletePlanResponse = () => new Response(null, { status: 204 });
    fetchMock.mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      const method = (init?.method ?? 'GET').toUpperCase();
      if (url === '/api/settings/gym') return json(gym);
      if (url === '/api/settings/whatsapp') return json(whatsapp);
      if (url === '/api/settings/payments') return json(payments);
      if (url === '/api/auth/csrf') return json({});
      if (url === '/api/modalities' && method === 'GET') return json(modalities);
      if (url === '/api/plans' && method === 'GET') return json(plans);
      if (url === '/api/modalities/modality-1' && method === 'DELETE') return deleteModalityResponse();
      if (url === '/api/plans/plan-1' && method === 'DELETE') return deletePlanResponse();
      return json({ message: `Unexpected request: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('opens the section requested in the query string', async () => {
    renderSettings('/configuracoes?secao=whatsapp');

    expect(await screen.findByText('Lembretes automáticos')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'WhatsApp' })).toHaveAttribute('aria-current', 'page');
    expect(fetchMock.mock.calls.some(([url]) => url === '/api/settings/whatsapp')).toBe(true);
  });

  it('does not expose Meta credential details in the WhatsApp section', async () => {
    renderSettings('/configuracoes?secao=whatsapp');

    expect(await screen.findByText('Lembretes automáticos')).toBeInTheDocument();
    expect(screen.queryByText('Conexão com a Meta')).not.toBeInTheDocument();
    expect(screen.queryByText(/WHATSAPP_/)).not.toBeInTheDocument();
    expect(screen.queryByText(/WHATSAPP_ACCESS_TOKEN|WHATSAPP_APP_SECRET/)).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Testar conexão com a Meta' })).not.toBeInTheDocument();
  });

  it('falls back to the gym section for unknown sections', async () => {
    renderSettings('/configuracoes?secao=nao-existe');

    expect(await screen.findByText('Dados da academia')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Academia' })).toHaveAttribute('aria-current', 'page');
    expect(fetchMock.mock.calls.some(([url]) => url === '/api/settings/gym')).toBe(true);
  });

  it('switches sections and loads payment settings on demand', async () => {
    const user = userEvent.setup();
    renderSettings('/configuracoes');

    expect(await screen.findByText('Dados da academia')).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => url === '/api/settings/payments')).toBe(false);

    await user.click(screen.getByRole('button', { name: 'Pagamentos' }));

    expect(await screen.findByText('Pagamentos online — Asaas')).toBeInTheDocument();
    await waitFor(() => {
      expect(fetchMock.mock.calls.some(([url]) => url === '/api/settings/payments')).toBe(true);
    });
    expect(screen.getByRole('button', { name: 'Pagamentos' })).toHaveAttribute('aria-current', 'page');
  });

  it('deletes an unused modality after confirmation', async () => {
    const user = userEvent.setup();
    renderSettings('/configuracoes?secao=modalidades');

    expect(await screen.findByText('Kickboxing')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Excluir modalidade Kickboxing' }));

    const dialog = screen.getByRole('dialog', { name: 'Excluir modalidade' });
    expect(dialog).toHaveTextContent('Kickboxing');
    await user.click(within(dialog).getByRole('button', { name: 'Excluir modalidade' }));

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith('/api/modalities/modality-1', expect.objectContaining({ method: 'DELETE' }));
    });
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Excluir modalidade' })).not.toBeInTheDocument();
    });
    expect(toast.success).toHaveBeenCalledWith('Modalidade excluída.');
  });

  it('deletes an unused plan after confirmation', async () => {
    const user = userEvent.setup();
    renderSettings('/configuracoes?secao=planos');

    expect(await screen.findByText('Plano Mensal')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Excluir plano Plano Mensal' }));

    const dialog = screen.getByRole('dialog', { name: 'Excluir plano' });
    expect(dialog).toHaveTextContent('Plano Mensal');
    await user.click(within(dialog).getByRole('button', { name: 'Excluir plano' }));

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith('/api/plans/plan-1', expect.objectContaining({ method: 'DELETE' }));
    });
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Excluir plano' })).not.toBeInTheDocument();
    });
    expect(toast.success).toHaveBeenCalledWith('Plano excluído.');
  });

  it('surfaces the server reason when a catalog item is in use', async () => {
    const user = userEvent.setup();
    const reason = 'Esta modalidade está vinculada a alunos ou turmas e não pode ser excluída. Desative-a para impedir novos usos.';
    deleteModalityResponse = () => json({ message: reason }, 409);
    renderSettings('/configuracoes?secao=modalidades');

    expect(await screen.findByText('Kickboxing')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Excluir modalidade Kickboxing' }));
    const dialog = screen.getByRole('dialog', { name: 'Excluir modalidade' });
    await user.click(within(dialog).getByRole('button', { name: 'Excluir modalidade' }));

    await waitFor(() => {
      expect(toast.error).toHaveBeenCalledWith(reason);
    });
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Excluir modalidade' })).not.toBeInTheDocument();
    });
    expect(toast.success).not.toHaveBeenCalled();
  });
});
