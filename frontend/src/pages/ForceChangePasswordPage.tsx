import { useMutation } from '@tanstack/react-query';
import { AlertCircle, LogOut, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { toast } from 'sonner';
import { useAuth } from '../auth/useAuth';
import { ForgeLogo } from '../components/Logo';
import { PasswordChecklist, PasswordField } from '../components/PasswordField';
import { Button, Field } from '../components/ui';
import { ApiError, api } from '../lib/api';
import { evaluatePassword } from '../lib/password';

export function ForceChangePasswordPage() {
  const { session, refresh, logout } = useAuth();
  const navigate = useNavigate();
  const user = session?.user;
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [formError, setFormError] = useState<string | null>(null);
  const evaluation = evaluatePassword(next);

  const mutation = useMutation({
    mutationFn: () =>
      api<{ message: string }>('/api/auth/change-password', {
        method: 'POST',
        body: { currentPassword: current, newPassword: next },
        skipUnauthorizedEvent: true,
      }),
    onSuccess: async () => {
      toast.success('Nova senha definida. Bem-vindo(a) ao Forge!');
      await refresh();
      navigate('/', { replace: true });
    },
    onError: (error) => {
      const detail = error instanceof ApiError && error.errors ? Object.values(error.errors).flat().join(' ') : '';
      const message = error instanceof Error ? error.message : 'Não foi possível alterar a senha.';
      setFormError(detail ? `${message} ${detail}` : message);
    },
  });

  if (user && !user.mustChangePassword) {
    return <Navigate to="/" replace />;
  }

  const submit = () => {
    setFormError(null);
    if (!current) {
      setFormError('Informe a senha atual (a senha inicial fornecida pelo administrador).');
      return;
    }
    if (!evaluation.valid) {
      setFormError('A nova senha não atende aos requisitos de segurança.');
      return;
    }
    if (next === current) {
      setFormError('A nova senha precisa ser diferente da senha atual.');
      return;
    }
    if (next !== confirm) {
      setFormError('A confirmação não corresponde à nova senha.');
      return;
    }
    mutation.mutate();
  };

  const handleLogout = async () => {
    await logout();
    navigate('/login', { replace: true });
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-forge-glow bg-grid-dark px-4 py-10">
      <div className="w-full max-w-lg">
        <div className="mb-6 flex justify-center">
          <ForgeLogo variant="light" size="md" subtitle="Gestão de academia" />
        </div>

        <div className="rounded-2xl bg-white p-6 shadow-lift sm:p-8">
          <div className="flex items-start gap-4">
            <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-flame-50 text-flame-600">
              <ShieldCheck className="h-5 w-5" />
            </span>
            <div>
              <h1 className="font-display text-3xl font-bold uppercase leading-none tracking-wide text-ink-900">Crie sua nova senha</h1>
              <p className="mt-2 text-sm leading-relaxed text-ink-500">
                Olá, <strong className="font-semibold text-ink-800">{user?.fullName}</strong>. Por segurança, você precisa
                substituir a senha inicial antes de acessar o sistema.
              </p>
              <p className="mt-1 text-xs text-ink-400">{user?.email}</p>
            </div>
          </div>

          <form
            className="mt-7 space-y-4"
            onSubmit={(event) => {
              event.preventDefault();
              submit();
            }}
          >
            {formError ? (
              <div
                role="alert"
                className="flex items-start gap-2.5 rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-3 text-[13px] font-medium leading-relaxed text-danger-700"
              >
                <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{formError}</span>
              </div>
            ) : null}

            <Field label="Senha atual" htmlFor="force-current" required>
              <PasswordField id="force-current" value={current} onChange={setCurrent} autoComplete="current-password" disabled={mutation.isPending} />
            </Field>
            <Field label="Nova senha" htmlFor="force-new" required>
              <PasswordField id="force-new" value={next} onChange={setNext} autoComplete="new-password" disabled={mutation.isPending} />
            </Field>

            <div className="rounded-xl bg-cream-100 px-4 py-3">
              <p className="mb-2 text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">A senha deve conter</p>
              <PasswordChecklist password={next} compact />
            </div>

            <Field label="Confirmar nova senha" htmlFor="force-confirm" required>
              <PasswordField
                id="force-confirm"
                value={confirm}
                onChange={setConfirm}
                autoComplete="new-password"
                disabled={mutation.isPending}
                invalid={confirm.length > 0 && confirm !== next}
              />
            </Field>

            <div className="flex flex-col-reverse gap-2 pt-2 sm:flex-row sm:justify-between">
              <Button type="button" variant="ghost" icon={LogOut} onClick={handleLogout} disabled={mutation.isPending}>
                Sair da conta
              </Button>
              <Button type="submit" loading={mutation.isPending}>
                Salvar senha e continuar
              </Button>
            </div>
          </form>
        </div>

        <p className="mt-5 text-center text-xs text-cream-400">
          A senha deve ter no mínimo 12 caracteres, com letras maiúsculas, minúsculas, número e símbolo.
        </p>
      </div>
    </div>
  );
}
