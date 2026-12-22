import { act, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthProvider } from './AuthProvider';
import { useAuth } from './useAuth';

function Probe() {
  const { loading, session } = useAuth();
  if (loading) return <div>carregando</div>;
  return (
    <div>
      <span data-testid="authenticated">{String(session?.authenticated ?? false)}</span>
      <span data-testid="must-change">{String(session?.user?.mustChangePassword ?? false)}</span>
    </div>
  );
}

function sessionBody(mustChangePassword: boolean) {
  return {
    authenticated: true,
    gymName: 'Forge',
    user: {
      id: 'user-1',
      fullName: 'Admin Forge',
      email: 'admin@forge.local',
      role: 'Admin',
      mustChangePassword,
    },
  };
}

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': 'application/json' },
  });
}

describe('AuthProvider', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('refreshes the session when the API reports password_change_required', async () => {
    fetchMock
      .mockResolvedValueOnce(jsonResponse(sessionBody(false)))
      .mockResolvedValueOnce(jsonResponse(sessionBody(true)));

    render(
      <AuthProvider>
        <Probe />
      </AuthProvider>,
    );

    await waitFor(() => expect(screen.getByTestId('must-change')).toHaveTextContent('false'));
    expect(fetchMock).toHaveBeenCalledTimes(1);

    act(() => {
      window.dispatchEvent(new Event('forge:password-change-required'));
    });

    await waitFor(() => expect(screen.getByTestId('must-change')).toHaveTextContent('true'));
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1][0]).toBe('/api/auth/session');
  });
});
