import { createContext } from 'react';
import type { Session } from '../lib/types';

export interface AuthContextValue {
  loading: boolean;
  session: Session | null;
  refresh: () => Promise<Session | null>;
  login: (email: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);
