import * as Dialog from '@radix-ui/react-dialog';
import {
  CalendarDays,
  KeyRound,
  LayoutDashboard,
  LogOut,
  Menu,
  ReceiptText,
  Settings,
  Users,
  X,
  type LucideIcon,
} from 'lucide-react';
import { useState } from 'react';
import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import { toast } from 'sonner';
import { useAuth } from '../auth/useAuth';
import { cn, initials, ROLE_LABELS } from '../lib/format';
import { ChangePasswordDialog } from './ChangePasswordDialog';
import { ForgeLogo } from './Logo';

interface NavItem {
  to: string;
  label: string;
  icon: LucideIcon;
  end?: boolean;
  adminOnly?: boolean;
}

const NAV_ITEMS: NavItem[] = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard, end: true },
  { to: '/alunos', label: 'Alunos', icon: Users },
  { to: '/turmas', label: 'Turmas', icon: CalendarDays },
  { to: '/mensalidades', label: 'Mensalidades', icon: ReceiptText },
  { to: '/configuracoes', label: 'Configurações', icon: Settings, adminOnly: true },
];

function SidebarContent({
  onNavigate,
  onOpenPassword,
  onLogout,
}: {
  onNavigate?: () => void;
  onOpenPassword: () => void;
  onLogout: () => void;
}) {
  const { session } = useAuth();
  const user = session?.user;
  const gymName = session?.gymName || 'Forge';
  const items = NAV_ITEMS.filter((item) => !item.adminOnly || user?.role === 'Admin');

  return (
    <div className="flex h-full flex-col bg-ink-950 bg-grid-dark text-cream-100">
      <div className="px-5 pb-5 pt-6">
        <ForgeLogo variant="light" size="sm" subtitle={gymName === 'Forge' ? 'Gestão de academia' : gymName} />
      </div>
      <div className="mx-5 h-px bg-white/[0.08]" />

      <nav aria-label="Navegação principal" className="scrollbar-thin flex-1 space-y-1 overflow-y-auto px-3 py-5">
        <p className="px-3 pb-2 text-[10px] font-bold uppercase tracking-[0.24em] text-cream-400/70">Operação</p>
        {items.map((item) => (
          <NavLink
            key={item.to}
            to={item.to}
            end={item.end}
            onClick={onNavigate}
            className={({ isActive }) =>
              cn(
                'group relative flex items-center gap-3 rounded-xl px-3 py-2.5 text-sm font-medium transition-colors',
                isActive
                  ? 'bg-flame-600/15 text-cream-50'
                  : 'text-cream-400 hover:bg-white/[0.05] hover:text-cream-100',
              )
            }
          >
            {({ isActive }) => (
              <>
                {isActive ? <span className="absolute inset-y-2 left-0 w-[3px] rounded-full bg-flame-500" /> : null}
                <item.icon className={cn('h-[18px] w-[18px] shrink-0', isActive ? 'text-flame-400' : 'text-cream-400/80 group-hover:text-cream-200')} />
                <span>{item.label}</span>
              </>
            )}
          </NavLink>
        ))}

        <div className="mx-3 mt-6 rounded-xl border border-white/[0.06] bg-white/[0.03] p-3.5">
          <p className="font-display text-lg font-semibold uppercase leading-none tracking-wide text-cream-100">Forje o hábito.</p>
          <p className="mt-1.5 text-[11.5px] leading-relaxed text-cream-400">
            Cadastre alunos, organize turmas e acompanhe as mensalidades em um só lugar.
          </p>
        </div>
      </nav>

      <div className="border-t border-white/[0.08] p-3">
        {user ? (
          <div className="rounded-xl bg-white/[0.04] p-3">
            <div className="flex items-center gap-3">
              <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-gradient-to-br from-flame-500 to-flame-700 text-xs font-bold text-white">
                {initials(user.fullName)}
              </span>
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-semibold text-cream-50" title={user.fullName}>
                  {user.fullName}
                </p>
                <p className="truncate text-[11px] text-cream-400">{ROLE_LABELS[user.role] ?? user.role}</p>
              </div>
            </div>
            <div className="mt-3 grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={onOpenPassword}
                className="flex items-center justify-center gap-1.5 rounded-lg border border-white/[0.08] bg-white/[0.04] px-2 py-1.5 text-[11.5px] font-semibold text-cream-200 transition-colors hover:bg-white/[0.09] hover:text-white"
              >
                <KeyRound className="h-3.5 w-3.5" />
                Senha
              </button>
              <button
                type="button"
                onClick={onLogout}
                className="flex items-center justify-center gap-1.5 rounded-lg border border-white/[0.08] bg-white/[0.04] px-2 py-1.5 text-[11.5px] font-semibold text-cream-200 transition-colors hover:bg-danger-500/20 hover:text-white"
              >
                <LogOut className="h-3.5 w-3.5" />
                Sair
              </button>
            </div>
          </div>
        ) : null}
      </div>
    </div>
  );
}

export function AppShell() {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const [mobileOpen, setMobileOpen] = useState(false);
  const [passwordOpen, setPasswordOpen] = useState(false);
  const user = session?.user;

  const handleLogout = async () => {
    setMobileOpen(false);
    await logout();
    toast.success('Sessão encerrada com segurança.');
    navigate('/login', { replace: true });
  };

  return (
    <div className="min-h-screen bg-cream-100">
      <aside className="fixed inset-y-0 left-0 z-30 hidden w-64 lg:block">
        <SidebarContent onOpenPassword={() => setPasswordOpen(true)} onLogout={handleLogout} />
      </aside>

      <Dialog.Root open={mobileOpen} onOpenChange={setMobileOpen}>
        <Dialog.Portal>
          <Dialog.Overlay className="fixed inset-0 z-50 bg-ink-950/60 backdrop-blur-[3px] data-[state=open]:animate-fade-in lg:hidden" />
          <Dialog.Content className="fixed inset-y-0 left-0 z-50 w-[284px] max-w-[86vw] overflow-hidden shadow-lift outline-none data-[state=open]:animate-slide-in-left lg:hidden">
            <Dialog.Title className="sr-only">Menu de navegação</Dialog.Title>
            <Dialog.Description className="sr-only">Navegação principal da Forge</Dialog.Description>
            <SidebarContent
              onNavigate={() => setMobileOpen(false)}
              onOpenPassword={() => {
                setMobileOpen(false);
                setPasswordOpen(true);
              }}
              onLogout={handleLogout}
            />
            <Dialog.Close asChild>
              <button
                type="button"
                aria-label="Fechar menu"
                className="absolute right-3 top-5 flex h-9 w-9 items-center justify-center rounded-lg text-cream-300 transition-colors hover:bg-white/10 hover:text-white"
              >
                <X className="h-5 w-5" />
              </button>
            </Dialog.Close>
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>

      <div className="lg:pl-64">
        <header className="sticky top-0 z-20 flex h-16 items-center justify-between border-b border-cream-200 bg-cream-50/90 px-4 backdrop-blur lg:hidden">
          <button
            type="button"
            onClick={() => setMobileOpen(true)}
            aria-label="Abrir menu"
            className="flex h-10 w-10 items-center justify-center rounded-xl border border-cream-300 bg-white text-ink-700 transition-colors hover:bg-cream-100"
          >
            <Menu className="h-5 w-5" />
          </button>
          <ForgeLogo size="sm" subtitle="" />
          <button
            type="button"
            onClick={() => setPasswordOpen(true)}
            aria-label="Minha conta e senha"
            title={user?.fullName}
            className="flex h-10 w-10 items-center justify-center rounded-full bg-ink-900 text-xs font-bold text-cream-50"
          >
            {user ? initials(user.fullName) : '?'}
          </button>
        </header>

        <main className="mx-auto w-full max-w-[1440px] px-4 py-6 sm:px-6 lg:px-10 lg:py-9">
          <Outlet />
        </main>
      </div>

      <ChangePasswordDialog open={passwordOpen} onOpenChange={setPasswordOpen} />
    </div>
  );
}
