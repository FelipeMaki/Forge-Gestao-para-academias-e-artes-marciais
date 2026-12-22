import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { api } from '../lib/api';
import type { Session, SessionUser } from '../lib/types';
import { AuthContext } from './auth-context';

const anonymousSession: Session = { authenticated: false, user: null, gymName: 'Forge' };

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(null);
  const [loading, setLoading] = useState(true);

  const refresh = useCallback(async (): Promise<Session | null> => {
    try {
      const next = await api<Session>('/api/auth/session', { skipUnauthorizedEvent: true });
      setSession(next);
      return next;
    } catch {
      setSession(anonymousSession);
      return null;
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    api<Session>('/api/auth/session', { skipUnauthorizedEvent: true })
      .then((next) => {
        if (cancelled) return;
        setSession(next);
      })
      .catch(() => {
        if (cancelled) return;
        setSession(anonymousSession);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    const onUnauthorized = () => {
      setSession((current) => {
        if (!current?.authenticated) return current;
        return { ...anonymousSession, gymName: current.gymName };
      });
    };
    window.addEventListener('forge:unauthorized', onUnauthorized);
    return () => window.removeEventListener('forge:unauthorized', onUnauthorized);
  }, []);

  // The server blocks the API with 403 password_change_required when MustChangePassword is set
  // (for example after an admin reset). Refresh the session so the router redirects to /alterar-senha.
  useEffect(() => {
    const onPasswordChangeRequired = () => {
      void refresh();
    };
    window.addEventListener('forge:password-change-required', onPasswordChangeRequired);
    return () => window.removeEventListener('forge:password-change-required', onPasswordChangeRequired);
  }, [refresh]);

  const login = useCallback(
    async (email: string, password: string) => {
      await api<SessionUser>('/api/auth/login', {
        method: 'POST',
        body: { email, password },
        skipUnauthorizedEvent: true,
      });
      const next = await refresh();
      if (!next?.authenticated) {
        throw new Error('Não foi possível iniciar a sessão. Tente novamente.');
      }
    },
    [refresh],
  );

  const logout = useCallback(async () => {
    try {
      await api<void>('/api/auth/logout', { method: 'POST', skipUnauthorizedEvent: true });
    } catch {
      // Even if the request fails (e.g. expired session), clear the local session.
    }
    setSession(anonymousSession);
  }, []);

  const value = useMemo(() => ({ loading, session, refresh, login, logout }), [loading, session, refresh, login, logout]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
