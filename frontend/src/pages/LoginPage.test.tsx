import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { AuthContext, type AuthContextValue } from '../auth/auth-context';
import { ApiError } from '../lib/api';
import type { Session } from '../lib/types';
import { LoginPage } from './LoginPage';

function renderLogin(overrides: Partial<AuthContextValue> = {}) {
  const value: AuthContextValue = {
    loading: false,
    session: { authenticated: false, user: null, gymName: 'Forge' },
    refresh: vi.fn(async () => null),
    login: vi.fn(async () => undefined),
    logout: vi.fn(async () => undefined),
    ...overrides,
  };
  render(
    <AuthContext.Provider value={value}>
      <MemoryRouter initialEntries={['/login']}>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/" element={<div>Tela inicial</div>} />
          <Route path="/alterar-senha" element={<div>Tela de troca de senha</div>} />
        </Routes>
      </MemoryRouter>
    </AuthContext.Provider>,
  );
  return value;
}

describe('LoginPage', () => {
  it('validates required fields before calling the API', async () => {
    const user = userEvent.setup();
    const auth = renderLogin();

    await user.click(screen.getByRole('button', { name: /acessar o forge/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Informe e-mail e senha para entrar.');
    expect(auth.login).not.toHaveBeenCalled();
  });

  it('submits trimmed credentials', async () => {
    const user = userEvent.setup();
    const auth = renderLogin();

    await user.type(screen.getByLabelText(/e-mail/i), '  admin@forge.local ');
    await user.type(screen.getByLabelText(/^senha/i), 'Forge@Test2026!Admin');
    await user.click(screen.getByRole('button', { name: /acessar o forge/i }));

    expect(auth.login).toHaveBeenCalledWith('admin@forge.local', 'Forge@Test2026!Admin');
  });

  it('explains rate-limited logins and clears the password', async () => {
    const user = userEvent.setup();
    const auth = renderLogin({
      login: vi.fn(async () => {
        throw new ApiError('Too many requests', 429);
      }),
    });

    const password = screen.getByLabelText(/^senha/i);
    await user.type(screen.getByLabelText(/e-mail/i), 'admin@forge.local');
    await user.type(password, 'senha-errada');
    await user.click(screen.getByRole('button', { name: /acessar o forge/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Muitas tentativas de login');
    expect(password).toHaveValue('');
    expect(auth.login).toHaveBeenCalledTimes(1);
  });

  it('shows the API error message for invalid credentials', async () => {
    const user = userEvent.setup();
    renderLogin({
      login: vi.fn(async () => {
        throw new ApiError('E-mail ou senha inválidos.', 401);
      }),
    });

    await user.type(screen.getByLabelText(/e-mail/i), 'admin@forge.local');
    await user.type(screen.getByLabelText(/^senha/i), 'senha-errada');
    await user.click(screen.getByRole('button', { name: /acessar o forge/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent('E-mail ou senha inválidos.');
  });

  it('redirects authenticated users to the password change screen when required', () => {
    const session: Session = {
      authenticated: true,
      gymName: 'Forge',
      user: {
        id: 'user-1',
        fullName: 'Admin Forge',
        email: 'admin@forge.local',
        role: 'Admin',
        mustChangePassword: true,
      },
    };
    renderLogin({ session });

    expect(screen.getByText('Tela de troca de senha')).toBeInTheDocument();
  });
});
