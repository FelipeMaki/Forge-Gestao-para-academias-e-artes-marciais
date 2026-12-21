import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthContext, type AuthContextValue } from '../auth/auth-context';
import type { GymSettings, PaymentSettings, WhatsAppSettings } from '../lib/types';
import { SettingsPage } from './SettingsPage';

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
  webhookUrl: 'http://localhost:8080/api/webhooks/whatsapp',
  publicPaymentBaseUrl: 'http://localhost:8080/api/public/pay',
  apiVersion: 'v27.0',
  phoneNumberIdConfigured: false,
  accessTokenConfigured: false,
  appSecretConfigured: false,
  webhookVerifyTokenConfigured: false,
};

const payments: PaymentSettings = {
  provider: 'Asaas',
  configured: false,
  environment: 'sandbox',
  webhookTokenConfigured: false,
  webhookUrl: 'http://localhost:8080/api/webhooks/payments/asaas',
  checkoutExpiryMinutes: 1440,
};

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

  beforeEach(() => {
    fetchMock.mockReset();
    fetchMock.mockImplementation(async (input) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      if (url === '/api/settings/gym') return json(gym);
      if (url === '/api/settings/whatsapp') return json(whatsapp);
      if (url === '/api/settings/payments') return json(payments);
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
});
