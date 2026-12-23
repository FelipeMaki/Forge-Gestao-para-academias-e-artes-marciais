import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, Copy, KeyRound, Mail, Pencil, ShieldCheck, UserPlus, Users, WandSparkles } from 'lucide-react';
import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { toast } from 'sonner';
import { useAuth } from '../../auth/useAuth';
import { ApiError, api } from '../../lib/api';
import { copyToClipboard } from '../../lib/clipboard';
import { formatDate, initials, ROLE_LABELS } from '../../lib/format';
import { evaluatePassword, generateStrongPassword } from '../../lib/password';
import type { Role, UserItem } from '../../lib/types';
import { PasswordChecklist, PasswordField } from '../PasswordField';
import { Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, Select, Spinner, Switch } from '../ui';

interface CredentialInfo {
  title: string;
  description: string;
  fullName: string;
  email: string;
  password: string;
}

function flattenApiError(error: unknown, fallback: string): string {
  if (error instanceof ApiError) {
    const detail = error.errors ? Object.values(error.errors).flat().join(' ') : '';
    return detail ? `${error.message} ${detail}` : error.message;
  }
  return error instanceof Error ? error.message : fallback;
}

async function copyText(value: string, successMessage: string): Promise<void> {
  const ok = await copyToClipboard(value);
  if (ok) toast.success(successMessage);
  else toast.error('Não foi possível copiar. Selecione o texto e copie manualmente.');
}

function CredentialModal({ credential, onClose }: { credential: CredentialInfo | null; onClose: () => void }) {
  const [copied, setCopied] = useState<'password' | 'all' | null>(null);

  const credentialText = credential
    ? `Forge — acesso ao sistema\nE-mail: ${credential.email}\nSenha: ${credential.password}\nNo primeiro acesso, será solicitada a criação de uma nova senha.`
    : '';

  return (
    <Modal
      open={credential !== null}
      onOpenChange={(open) => {
        if (!open) onClose();
      }}
      title={credential?.title ?? ''}
      description={credential?.description}
      size="sm"
      footer={
        <Button variant="dark" onClick={onClose}>
          Concluir
        </Button>
      }
    >
      {credential ? (
        <div className="space-y-4">
          <div className="flex items-start gap-3 rounded-2xl border border-success-500/25 bg-success-50 p-4">
            <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-success-100 text-success-700">
              <Check className="h-5 w-5" strokeWidth={3} />
            </span>
            <div className="min-w-0">
              <p className="font-semibold text-success-700">{credential.fullName}</p>
              <p className="mt-0.5 break-all text-xs text-success-700/85">{credential.email}</p>
            </div>
          </div>

          <div className="rounded-2xl border border-cream-200 bg-cream-50/70 p-4">
            <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">Senha inicial</p>
            <div className="mt-2 flex items-center gap-2">
              <code className="min-w-0 flex-1 select-all break-all rounded-xl border border-cream-300 bg-white px-3 py-2.5 font-mono text-base font-semibold tracking-wide text-ink-900">
                {credential.password}
              </code>
              <button
                type="button"
                onClick={() => {
                  void copyText(credential.password, 'Senha copiada para a área de transferência.');
                  setCopied('password');
                }}
                title="Copiar senha"
                aria-label="Copiar senha"
                className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl border border-cream-300 bg-white text-ink-500 transition-colors hover:bg-cream-50 hover:text-ink-900"
              >
                {copied === 'password' ? <Check className="h-4 w-4 text-success-600" /> : <Copy className="h-4 w-4" />}
              </button>
            </div>
            <p className="mt-2.5 text-xs leading-relaxed text-ink-400">
              Por segurança, esta senha não será exibida novamente. Copie e entregue as credenciais por um canal seguro.
            </p>
          </div>

          <Button
            variant="secondary"
            icon={copied === 'all' ? Check : Copy}
            className="w-full"
            onClick={() => {
              void copyText(credentialText, 'Credenciais copiadas.');
              setCopied('all');
            }}
          >
            {copied === 'all' ? 'Credenciais copiadas' : 'Copiar e-mail e senha'}
          </Button>
        </div>
      ) : null}
    </Modal>
  );
}

export function TeamSection() {
  const { session, refresh, logout } = useAuth();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const currentUserId = session?.user?.id;

  const query = useQuery({
    queryKey: ['users'],
    queryFn: () => api<UserItem[]>('/api/users'),
  });

  const [createOpen, setCreateOpen] = useState(false);
  const [createName, setCreateName] = useState('');
  const [createEmail, setCreateEmail] = useState('');
  const [createRole, setCreateRole] = useState<Role>('Reception');
  const [createPassword, setCreatePassword] = useState('');
  const [createError, setCreateError] = useState<string | null>(null);

  const [editing, setEditing] = useState<UserItem | null>(null);
  const [editName, setEditName] = useState('');
  const [editRole, setEditRole] = useState<Role>('Reception');
  const [editActive, setEditActive] = useState(true);
  const [editError, setEditError] = useState<string | null>(null);

  const [resetTarget, setResetTarget] = useState<UserItem | null>(null);
  const [resetPassword, setResetPassword] = useState('');
  const [resetError, setResetError] = useState<string | null>(null);

  const [credential, setCredential] = useState<CredentialInfo | null>(null);
  const [selfResetPending, setSelfResetPending] = useState(false);

  const editingSelf = editing !== null && editing.id === currentUserId;

  const createMutation = useMutation({
    mutationFn: (payload: { fullName: string; email: string; password: string; role: Role }) =>
      api<UserItem>('/api/users', { method: 'POST', body: payload }),
    onSuccess: (created, payload) => {
      void queryClient.invalidateQueries({ queryKey: ['users'] });
      setCreateOpen(false);
      setCredential({
        title: 'Usuário criado',
        description: 'Compartilhe as credenciais iniciais com a pessoa responsável. A troca de senha será exigida no primeiro acesso.',
        fullName: created.fullName,
        email: created.email,
        password: payload.password,
      });
    },
    onError: (error) => setCreateError(flattenApiError(error, 'Não foi possível criar o usuário.')),
  });

  const editMutation = useMutation({
    mutationFn: (payload: { fullName: string; role: Role; isActive: boolean }) =>
      api<{ message: string }>(`/api/users/${editing?.id}`, { method: 'PUT', body: payload }),
    onSuccess: () => {
      toast.success('Usuário atualizado.');
      void queryClient.invalidateQueries({ queryKey: ['users'] });
      if (editingSelf) void refresh();
      setEditing(null);
    },
    onError: (error) => setEditError(flattenApiError(error, 'Não foi possível atualizar o usuário.')),
  });

  const resetMutation = useMutation({
    mutationFn: (payload: { id: string; newPassword: string }) =>
      api<{ message: string }>(`/api/users/${payload.id}/reset-password`, { method: 'POST', body: { newPassword: payload.newPassword } }),
    onSuccess: (_data, variables) => {
      const target = resetTarget;
      void queryClient.invalidateQueries({ queryKey: ['users'] });
      setResetTarget(null);
      if (!target) return;
      const isSelf = target.id === currentUserId;
      setSelfResetPending(isSelf);
      setCredential({
        title: 'Senha redefinida',
        description: isSelf
          ? 'Sua senha foi redefinida. Ao concluir, sua sessão atual será encerrada e você deverá entrar novamente com a nova senha.'
          : 'Entregue a nova senha ao usuário. A troca será exigida no próximo acesso.',
        fullName: target.fullName,
        email: target.email,
        password: variables.newPassword,
      });
    },
    onError: (error) => setResetError(flattenApiError(error, 'Não foi possível redefinir a senha.')),
  });

  const openCreate = () => {
    setCreateName('');
    setCreateEmail('');
    setCreateRole('Reception');
    setCreatePassword(generateStrongPassword());
    setCreateError(null);
    setCreateOpen(true);
  };

  const openEdit = (user: UserItem) => {
    setEditing(user);
    setEditName(user.fullName);
    setEditRole(user.role);
    setEditActive(user.isActive);
    setEditError(null);
  };

  const openReset = (user: UserItem) => {
    setResetTarget(user);
    setResetPassword(generateStrongPassword());
    setResetError(null);
  };

  const closeCredential = () => {
    setCredential(null);
    if (selfResetPending) {
      setSelfResetPending(false);
      void (async () => {
        await logout();
        navigate('/login', { replace: true });
      })();
    }
  };

  const submitCreate = () => {
    setCreateError(null);
    if (createName.trim().length < 3) {
      setCreateError('Informe o nome completo do usuário.');
      return;
    }
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(createEmail.trim())) {
      setCreateError('Informe um e-mail válido.');
      return;
    }
    if (!evaluatePassword(createPassword).valid) {
      setCreateError('A senha inicial não atende aos requisitos de segurança.');
      return;
    }
    createMutation.mutate({
      fullName: createName.trim(),
      email: createEmail.trim().toLowerCase(),
      password: createPassword,
      role: createRole,
    });
  };

  const submitEdit = () => {
    setEditError(null);
    if (editName.trim().length < 3) {
      setEditError('Informe o nome completo do usuário.');
      return;
    }
    editMutation.mutate({
      fullName: editName.trim(),
      role: editRole,
      isActive: editingSelf ? true : editActive,
    });
  };

  const submitReset = () => {
    setResetError(null);
    if (!resetTarget) return;
    if (!evaluatePassword(resetPassword).valid) {
      setResetError('A nova senha não atende aos requisitos de segurança.');
      return;
    }
    resetMutation.mutate({ id: resetTarget.id, newPassword: resetPassword });
  };

  const users = query.data ?? [];
  const activeAdmins = users.filter((user) => user.isActive && user.role === 'Admin').length;

  return (
    <div className="space-y-5">
      <Card>
        <CardHeader
          title="Equipe"
          description="Usuários com acesso ao Forge. Cada pessoa recebe uma senha inicial e define a própria senha no primeiro acesso."
          icon={Users}
          action={
            <Button size="sm" icon={UserPlus} onClick={openCreate}>
              Novo usuário
            </Button>
          }
        />

        {query.isLoading ? (
          <div className="flex items-center justify-center gap-2 py-12 text-sm text-ink-400">
            <Spinner /> Carregando usuários…
          </div>
        ) : query.isError ? (
          <div className="p-5">
            <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />
          </div>
        ) : users.length === 0 ? (
          <EmptyState
            icon={Users}
            title="Nenhum usuário encontrado"
            description="Crie os acessos da equipe com perfil de Administrador ou Recepção."
            action={
              <Button icon={UserPlus} onClick={openCreate}>
                Novo usuário
              </Button>
            }
          />
        ) : (
          <ul className="divide-y divide-cream-200">
            {users.map((user) => (
              <li key={user.id} className="flex flex-col gap-3 px-5 py-4 sm:flex-row sm:items-center">
                <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-ink-900 text-xs font-bold text-cream-50">
                  {initials(user.fullName)}
                </span>
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="truncate text-sm font-semibold text-ink-900">{user.fullName}</p>
                    {user.id === currentUserId ? <Badge tone="dark">Você</Badge> : null}
                  </div>
                  <p className="mt-0.5 flex items-center gap-1.5 truncate text-xs text-ink-400">
                    <Mail className="h-3.5 w-3.5 shrink-0" />
                    <span className="truncate">{user.email}</span>
                  </p>
                  <p className="mt-0.5 text-[11px] text-ink-400">Acesso criado em {formatDate(user.createdAt)}</p>
                </div>
                <div className="flex flex-wrap items-center gap-1.5 sm:max-w-[240px] sm:justify-end">
                  <Badge tone={user.role === 'Admin' ? 'flame' : 'neutral'}>{ROLE_LABELS[user.role] ?? user.role}</Badge>
                  <Badge tone={user.isActive ? 'success' : 'neutral'} dot>
                    {user.isActive ? 'Ativo' : 'Inativo'}
                  </Badge>
                  {user.mustChangePassword ? <Badge tone="warn">Troca de senha pendente</Badge> : null}
                </div>
                <div className="flex shrink-0 items-center gap-1.5 sm:ml-2">
                  <button
                    type="button"
                    title="Redefinir senha"
                    aria-label={`Redefinir senha de ${user.fullName}`}
                    onClick={() => openReset(user)}
                    className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-flame-50 hover:text-flame-700"
                  >
                    <KeyRound className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    title="Editar usuário"
                    aria-label={`Editar usuário ${user.fullName}`}
                    onClick={() => openEdit(user)}
                    className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
                  >
                    <Pencil className="h-4 w-4" />
                  </button>
                </div>
              </li>
            ))}
          </ul>
        )}

        <div className="grid gap-3 border-t border-cream-200 bg-cream-50/60 p-5 sm:grid-cols-2">
          <div className="flex items-start gap-2.5">
            <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-flame-600" />
            <p className="text-xs leading-relaxed text-ink-500">
              <strong className="font-semibold text-ink-800">Administrador:</strong> acesso total, incluindo configurações,
              equipe, auditoria, cancelamento de mensalidades e desfazer pagamentos.
            </p>
          </div>
          <div className="flex items-start gap-2.5">
            <Users className="mt-0.5 h-4 w-4 shrink-0 text-ink-400" />
            <p className="text-xs leading-relaxed text-ink-500">
              <strong className="font-semibold text-ink-800">Recepção:</strong> alunos, turmas, mensalidades, registro de
              pagamentos, cobranças e lembretes pelo WhatsApp. Não acessa Configurações.
            </p>
          </div>
          <p className="text-[11px] text-ink-400 sm:col-span-2">
            {activeAdmins === 1
              ? 'A academia precisa de pelo menos um administrador ativo. O último administrador não pode ser desativado nem rebaixado.'
              : `${activeAdmins} administradores ativos no momento.`}
          </p>
        </div>
      </Card>

      {/* Criar usuário */}
      <Modal
        open={createOpen}
        onOpenChange={(value) => {
          if (!createMutation.isPending) setCreateOpen(value);
        }}
        title="Novo usuário"
        description="Crie o acesso de um membro da equipe. A pessoa deverá definir uma nova senha no primeiro login."
        size="md"
        footer={
          <>
            <Button variant="secondary" onClick={() => setCreateOpen(false)} disabled={createMutation.isPending}>
              Cancelar
            </Button>
            <Button icon={UserPlus} onClick={submitCreate} loading={createMutation.isPending}>
              Criar usuário
            </Button>
          </>
        }
      >
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault();
            submitCreate();
          }}
        >
          {createError ? (
            <div role="alert" className="rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-2.5 text-[13px] font-medium leading-relaxed text-danger-700">
              {createError}
            </div>
          ) : null}

          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Nome completo" htmlFor="team-name" required className="sm:col-span-2">
              <Input
                id="team-name"
                value={createName}
                onChange={(event) => setCreateName(event.target.value)}
                placeholder="Ex.: Maria Oliveira"
                autoComplete="off"
                disabled={createMutation.isPending}
              />
            </Field>
            <Field label="E-mail de acesso" htmlFor="team-email" required>
              <Input
                id="team-email"
                type="email"
                value={createEmail}
                onChange={(event) => setCreateEmail(event.target.value)}
                placeholder="maria@academia.com"
                autoComplete="off"
                disabled={createMutation.isPending}
              />
            </Field>
            <Field
              label="Perfil de acesso"
              htmlFor="team-role"
              required
              hint={
                createRole === 'Admin'
                  ? 'Acesso total ao sistema, incluindo Configurações e Auditoria.'
                  : 'Acesso à operação diária. Não acessa Configurações.'
              }
            >
              <Select
                id="team-role"
                value={createRole}
                onChange={(event) => setCreateRole(event.target.value as Role)}
                disabled={createMutation.isPending}
              >
                <option value="Reception">Recepção</option>
                <option value="Admin">Administrador</option>
              </Select>
            </Field>
          </div>

          <div className="space-y-2 border-t border-cream-200 pt-4">
            <Field label="Senha inicial" htmlFor="team-password" required>
              <PasswordField
                id="team-password"
                value={createPassword}
                onChange={setCreatePassword}
                autoComplete="new-password"
                disabled={createMutation.isPending}
              />
            </Field>
            <div className="flex flex-wrap gap-2">
              <Button
                variant="soft"
                size="sm"
                icon={WandSparkles}
                disabled={createMutation.isPending}
                onClick={() => setCreatePassword(generateStrongPassword())}
              >
                Gerar senha forte
              </Button>
              <Button
                variant="secondary"
                size="sm"
                icon={Copy}
                disabled={createMutation.isPending || !createPassword}
                onClick={() => void copyText(createPassword, 'Senha copiada para a área de transferência.')}
              >
                Copiar
              </Button>
            </div>
            <PasswordChecklist password={createPassword} compact />
          </div>

          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>

      {/* Editar usuário */}
      <Modal
        open={editing !== null}
        onOpenChange={(value) => {
          if (!editMutation.isPending) setEditing(value ? editing : null);
        }}
        title="Editar usuário"
        description={editing ? editing.email : ''}
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setEditing(null)} disabled={editMutation.isPending}>
              Cancelar
            </Button>
            <Button onClick={submitEdit} loading={editMutation.isPending}>
              Salvar alterações
            </Button>
          </>
        }
      >
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault();
            submitEdit();
          }}
        >
          {editError ? (
            <div role="alert" className="rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-2.5 text-[13px] font-medium leading-relaxed text-danger-700">
              {editError}
            </div>
          ) : null}

          <Field label="Nome completo" htmlFor="team-edit-name" required>
            <Input
              id="team-edit-name"
              value={editName}
              onChange={(event) => setEditName(event.target.value)}
              autoComplete="off"
              disabled={editMutation.isPending}
            />
          </Field>
          <Field
            label="Perfil de acesso"
            htmlFor="team-edit-role"
            required
            hint={editingSelf ? 'Você não pode remover o próprio perfil de administrador.' : undefined}
          >
            <Select
              id="team-edit-role"
              value={editRole}
              onChange={(event) => setEditRole(event.target.value as Role)}
              disabled={editMutation.isPending || editingSelf}
            >
              <option value="Reception">Recepção</option>
              <option value="Admin">Administrador</option>
            </Select>
          </Field>
          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="team-edit-active"
              checked={editingSelf ? true : editActive}
              onCheckedChange={setEditActive}
              disabled={editMutation.isPending || editingSelf}
              label="Usuário ativo"
              description={
                editingSelf
                  ? 'Você não pode desativar o seu próprio acesso.'
                  : 'Usuários inativos perdem o acesso imediatamente. O histórico permanece preservado.'
              }
            />
          </div>
          <p className="text-xs leading-relaxed text-ink-400">
            Para trocar a senha deste usuário, use a opção <strong className="font-semibold text-ink-600">Redefinir senha</strong> na
            lista da equipe.
          </p>
          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>

      {/* Redefinir senha */}
      <Modal
        open={resetTarget !== null}
        onOpenChange={(value) => {
          if (!resetMutation.isPending) setResetTarget(value ? resetTarget : null);
        }}
        title="Redefinir senha"
        description={
          resetTarget
            ? `Defina uma nova senha inicial para ${resetTarget.fullName} (${resetTarget.email}).`
            : undefined
        }
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setResetTarget(null)} disabled={resetMutation.isPending}>
              Cancelar
            </Button>
            <Button icon={KeyRound} onClick={submitReset} loading={resetMutation.isPending}>
              Redefinir senha
            </Button>
          </>
        }
      >
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault();
            submitReset();
          }}
        >
          {resetError ? (
            <div role="alert" className="rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-2.5 text-[13px] font-medium leading-relaxed text-danger-700">
              {resetError}
            </div>
          ) : null}

          {resetTarget?.id === currentUserId ? (
            <div className="rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-2.5 text-xs leading-relaxed text-warn-700">
              Você está redefinindo a sua própria senha. Ao concluir, sua sessão atual será encerrada e você deverá entrar
              novamente com a nova senha.
            </div>
          ) : null}

          <Field label="Nova senha inicial" htmlFor="team-reset-password" required>
            <PasswordField
              id="team-reset-password"
              value={resetPassword}
              onChange={setResetPassword}
              autoComplete="new-password"
              disabled={resetMutation.isPending}
            />
          </Field>
          <div className="flex flex-wrap gap-2">
            <Button
              variant="soft"
              size="sm"
              icon={WandSparkles}
              disabled={resetMutation.isPending}
              onClick={() => setResetPassword(generateStrongPassword())}
            >
              Gerar senha forte
            </Button>
            <Button
              variant="secondary"
              size="sm"
              icon={Copy}
              disabled={resetMutation.isPending || !resetPassword}
              onClick={() => void copyText(resetPassword, 'Senha copiada para a área de transferência.')}
            >
              Copiar
            </Button>
          </div>
          <PasswordChecklist password={resetPassword} compact />
          <p className="text-xs leading-relaxed text-ink-400">
            O usuário será obrigado a criar uma nova senha no próximo acesso, e as sessões abertas com a senha antiga serão
            encerradas.
          </p>
          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>

      <CredentialModal
        key={credential ? `${credential.email}:${credential.password}` : 'closed'}
        credential={credential}
        onClose={closeCredential}
      />
    </div>
  );
}
