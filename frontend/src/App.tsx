import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Component, lazy, Suspense, useState, type ErrorInfo, type ReactNode } from 'react';
import { Link, Navigate, Outlet, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './auth/useAuth';
import { AppShell } from './components/AppShell';
import { ForgeMark } from './components/Logo';
import { Button, Spinner } from './components/ui';
import { LoginPage } from './pages/LoginPage';

// Protected pages are loaded on demand so the initial bundle stays small (charts only load on the Dashboard).
const ClassesPage = lazy(() => import('./pages/ClassesPage').then((m) => ({ default: m.ClassesPage })));
const DashboardPage = lazy(() => import('./pages/DashboardPage').then((m) => ({ default: m.DashboardPage })));
const ForceChangePasswordPage = lazy(() =>
  import('./pages/ForceChangePasswordPage').then((m) => ({ default: m.ForceChangePasswordPage })),
);
const InvoicesPage = lazy(() => import('./pages/InvoicesPage').then((m) => ({ default: m.InvoicesPage })));
const SettingsPage = lazy(() => import('./pages/SettingsPage').then((m) => ({ default: m.SettingsPage })));
const StudentDetailPage = lazy(() => import('./pages/StudentDetailPage').then((m) => ({ default: m.StudentDetailPage })));
const StudentsPage = lazy(() => import('./pages/StudentsPage').then((m) => ({ default: m.StudentsPage })));

function FullScreenLoader({ label = 'Carregando o Forge…' }: { label?: string }) {
  return (
    <div className="flex min-h-screen flex-col items-center justify-center gap-4 bg-ink-950 bg-grid-dark text-cream-300">
      <ForgeMark className="h-14 w-14 animate-pulse" />
      <div className="flex items-center gap-2 text-sm font-medium">
        <Spinner className="h-4 w-4 text-flame-500" />
        {label}
      </div>
    </div>
  );
}

function RequireAuth() {
  const { loading, session } = useAuth();
  const location = useLocation();

  if (loading) return <FullScreenLoader />;
  if (!session?.authenticated || !session.user) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />;
  }
  if (session.user.mustChangePassword && location.pathname !== '/alterar-senha') {
    return <Navigate to="/alterar-senha" replace />;
  }
  return <Outlet />;
}

function RequireAdmin({ children }: { children: ReactNode }) {
  const { session } = useAuth();
  if (session?.user?.role !== 'Admin') {
    return <Navigate to="/" replace />;
  }
  return <>{children}</>;
}

function NotFoundPage() {
  return (
    <div className="flex flex-col items-center justify-center px-4 py-24 text-center">
      <p className="font-display text-8xl font-bold leading-none text-flame-600">404</p>
      <h1 className="mt-3 font-display text-3xl font-bold uppercase tracking-wide text-ink-900">Página não encontrada</h1>
      <p className="mt-2 max-w-sm text-sm text-ink-500">O endereço que você tentou acessar não existe ou foi movido.</p>
      <Link to="/" className="mt-6">
        <Button variant="dark">Voltar ao Dashboard</Button>
      </Link>
    </div>
  );
}

class ErrorBoundary extends Component<{ children: ReactNode }, { hasError: boolean }> {
  state = { hasError: false };

  static getDerivedStateFromError() {
    return { hasError: true };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('Erro inesperado na interface:', error, info);
  }

  render() {
    if (this.state.hasError) {
      return (
        <div className="flex min-h-screen flex-col items-center justify-center gap-4 bg-cream-100 px-4 text-center">
          <ForgeMark className="h-14 w-14" />
          <h1 className="font-display text-3xl font-bold uppercase tracking-wide text-ink-900">Algo saiu do eixo</h1>
          <p className="max-w-md text-sm text-ink-500">
            Ocorreu um erro inesperado ao exibir esta tela. Recarregue a página para continuar.
          </p>
          <Button variant="dark" onClick={() => window.location.reload()}>
            Recarregar página
          </Button>
        </div>
      );
    }
    return this.props.children;
  }
}

function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: 1,
        refetchOnWindowFocus: false,
        staleTime: 15_000,
      },
    },
  });
}

/** App owns its QueryClient so it can be rendered standalone in tests without shared cache. */
export default function App() {
  const [queryClient] = useState(createQueryClient);
  return (
    <ErrorBoundary>
      <QueryClientProvider client={queryClient}>
        <Suspense fallback={<FullScreenLoader label="Carregando página…" />}>
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route element={<RequireAuth />}>
              <Route path="/alterar-senha" element={<ForceChangePasswordPage />} />
              <Route element={<AppShell />}>
                <Route index element={<DashboardPage />} />
                <Route path="/alunos" element={<StudentsPage />} />
                <Route path="/alunos/:id" element={<StudentDetailPage />} />
                <Route path="/turmas" element={<ClassesPage />} />
                <Route path="/mensalidades" element={<InvoicesPage />} />
                <Route
                  path="/configuracoes"
                  element={
                    <RequireAdmin>
                      <SettingsPage />
                    </RequireAdmin>
                  }
                />
                <Route path="*" element={<NotFoundPage />} />
              </Route>
            </Route>
          </Routes>
        </Suspense>
      </QueryClientProvider>
    </ErrorBoundary>
  );
}
