import { AlertCircle, CalendarDays, MessageCircle, ReceiptText, ShieldCheck, Users } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuth } from '../auth/useAuth';
import { ForgeLogo } from '../components/Logo';
import { PasswordField } from '../components/PasswordField';
import { Button, Field, Input, Spinner } from '../components/ui';
import { ApiError } from '../lib/api';

const HIGHLIGHTS = [
  { icon: Users, title: 'Alunos e planos', text: 'Cadastro completo, modalidades e histórico de cada aluno.' },
  { icon: CalendarDays, title: 'Turmas e horários', text: 'Organize aulas, vagas e matrículas por modalidade.' },
  { icon: ReceiptText, title: 'Mensalidades em dia', text: 'Cobranças com QR Code Pix, registro de pagamentos e lembretes pelo WhatsApp.' },
  { icon: MessageCircle, title: 'Lembretes no WhatsApp', text: 'Avisos automáticos de vencimento pela API oficial da Meta.' },
];

export function LoginPage() {
  const { loading, session, login } = useAuth();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  if (!loading && session?.authenticated && session.user) {
    return <Navigate to={session.user.mustChangePassword ? '/alterar-senha' : '/'} replace />;
  }

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    if (!email.trim() || !password) {
      setError('Informe e-mail e senha para entrar.');
      return;
    }
    setSubmitting(true);
    try {
      await login(email.trim(), password);
    } catch (err) {
      if (err instanceof ApiError) {
        setError(err.status === 429 ? 'Muitas tentativas de login. Aguarde um minuto e tente novamente.' : err.message);
      } else {
        setError('Não foi possível entrar. Tente novamente.');
      }
      setPassword('');
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) {
    return (
      <div className="flex min-h-screen items-center justify-center bg-ink-950">
        <Spinner className="h-8 w-8 text-flame-500" />
      </div>
    );
  }

  return (
    <div className="grid min-h-screen bg-cream-50 lg:grid-cols-[1.08fr_1fr]">
      {/* Painel de marca */}
      <section className="relative hidden overflow-hidden bg-forge-glow bg-grid-dark lg:flex lg:flex-col lg:justify-between lg:px-14 lg:py-12">
        <ForgeLogo variant="light" size="lg" subtitle="Gestão para academias e artes marciais" />

        <div className="relative max-w-xl">
          <p className="mb-4 text-[11px] font-bold uppercase tracking-[0.28em] text-flame-400">Disciplina vira resultado</p>
          <h1 className="font-display text-[76px] font-bold uppercase leading-[0.9] tracking-[0.01em] text-cream-50">
            Treino forte.
            <br />
            <span className="text-flame-500">Gestão</span> em ordem.
          </h1>
          <p className="mt-6 max-w-md text-[15px] leading-relaxed text-cream-300">
            Do cadastro do aluno ao lembrete de mensalidade no WhatsApp: tudo o que a sua academia precisa para manter a
            operação afiada todos os dias.
          </p>

          <ul className="mt-10 grid gap-4 sm:grid-cols-2">
            {HIGHLIGHTS.map((item) => (
              <li key={item.title} className="rounded-2xl border border-white/[0.08] bg-white/[0.04] p-4">
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-flame-500/15 text-flame-400">
                  <item.icon className="h-[18px] w-[18px]" />
                </span>
                <p className="mt-3 text-sm font-semibold text-cream-50">{item.title}</p>
                <p className="mt-1 text-xs leading-relaxed text-cream-400">{item.text}</p>
              </li>
            ))}
          </ul>
        </div>

        <div className="flex items-center gap-2 text-xs text-cream-400">
          <ShieldCheck className="h-4 w-4 text-flame-400" />
          Acesso protegido com autenticação segura e perfis de Administrador e Recepção.
        </div>
        <div aria-hidden className="pointer-events-none absolute -bottom-24 -right-24 h-96 w-96 rounded-full border border-flame-500/10" />
        <div aria-hidden className="pointer-events-none absolute -bottom-10 -right-10 h-64 w-64 rounded-full border border-flame-500/15" />
      </section>

      {/* Formulário */}
      <section className="flex flex-col justify-center px-5 py-10 sm:px-10 lg:px-16">
        <div className="mx-auto w-full max-w-[420px]">
          <div className="mb-8 lg:hidden">
            <ForgeLogo size="md" variant="dark" />
          </div>

          <p className="text-[11px] font-bold uppercase tracking-[0.24em] text-flame-600">Área da equipe</p>
          <h2 className="mt-1 font-display text-5xl font-bold uppercase leading-none tracking-[0.01em] text-ink-900">Entrar</h2>
          <p className="mt-3 text-sm leading-relaxed text-ink-500">
            Use o e-mail e a senha fornecidos pelo administrador da academia.
          </p>

          <form onSubmit={handleSubmit} className="mt-8 space-y-4" noValidate>
            {error ? (
              <div
                role="alert"
                className="flex items-start gap-2.5 rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-3 text-[13px] font-medium leading-relaxed text-danger-700"
              >
                <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{error}</span>
              </div>
            ) : null}

            <Field label="E-mail" htmlFor="login-email" required>
              <Input
                id="login-email"
                type="email"
                inputMode="email"
                autoComplete="username"
                placeholder="voce@academia.com"
                value={email}
                onChange={(event) => setEmail(event.target.value)}
                disabled={submitting}
                autoFocus
                className="h-11"
              />
            </Field>

            <Field label="Senha" htmlFor="login-password" required>
              <PasswordField
                id="login-password"
                value={password}
                onChange={setPassword}
                placeholder="Sua senha de acesso"
                autoComplete="current-password"
                disabled={submitting}
              />
            </Field>

            <Button type="submit" size="lg" className="mt-2 w-full" loading={submitting}>
              {submitting ? 'Entrando…' : 'Acessar o Forge'}
            </Button>
          </form>

          <p className="mt-6 text-center text-xs leading-relaxed text-ink-400">
            Esqueceu sua senha? Solicite a redefinição a um administrador da academia.
          </p>

          <div className="mt-10 border-t border-cream-200 pt-5 text-center text-[11px] text-ink-400">
            Forge © {new Date().getFullYear()} · Gestão de academia
          </div>
        </div>
      </section>
    </div>
  );
}
