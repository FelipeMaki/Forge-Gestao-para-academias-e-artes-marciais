import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { toast } from 'sonner';
import { useAuth } from '../auth/useAuth';
import { ApiError, api } from '../lib/api';
import { evaluatePassword } from '../lib/password';
import { PasswordChecklist, PasswordField } from './PasswordField';
import { Button, Field, Modal } from './ui';

export function ChangePasswordDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
  const { refresh } = useAuth();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [formError, setFormError] = useState<string | null>(null);
  const evaluation = evaluatePassword(next);

  // Reset the form when the dialog transitions from closed to open (adjust state during render).
  const [wasOpen, setWasOpen] = useState(open);
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      setCurrent('');
      setNext('');
      setConfirm('');
      setFormError(null);
    }
  }

  const mutation = useMutation({
    mutationFn: () =>
      api<{ message: string }>('/api/auth/change-password', {
        method: 'POST',
        body: { currentPassword: current, newPassword: next },
        skipUnauthorizedEvent: true,
      }),
    onSuccess: async () => {
      toast.success('Senha alterada com sucesso.');
      await refresh();
      onOpenChange(false);
    },
    onError: (error) => {
      const detail = error instanceof ApiError && error.errors ? Object.values(error.errors).flat().join(' ') : '';
      const message = error instanceof Error ? error.message : 'Não foi possível alterar a senha.';
      setFormError(detail ? `${message} ${detail}` : message);
    },
  });

  const submit = () => {
    setFormError(null);
    if (!current) {
      setFormError('Informe sua senha atual.');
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

  return (
    <Modal
      open={open}
      onOpenChange={(value) => {
        if (!mutation.isPending) onOpenChange(value);
      }}
      title="Alterar minha senha"
      description="Defina uma nova senha de acesso para a sua conta."
      size="sm"
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={mutation.isPending}>
            Cancelar
          </Button>
          <Button onClick={submit} loading={mutation.isPending}>
            Salvar nova senha
          </Button>
        </>
      }
    >
      <form
        className="space-y-4"
        onSubmit={(event) => {
          event.preventDefault();
          submit();
        }}
      >
        {formError ? (
          <div role="alert" className="rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-2.5 text-[13px] font-medium leading-relaxed text-danger-700">
            {formError}
          </div>
        ) : null}
        <Field label="Senha atual" htmlFor="cp-current" required>
          <PasswordField id="cp-current" value={current} onChange={setCurrent} autoComplete="current-password" disabled={mutation.isPending} />
        </Field>
        <Field label="Nova senha" htmlFor="cp-new" required>
          <PasswordField id="cp-new" value={next} onChange={setNext} autoComplete="new-password" disabled={mutation.isPending} />
        </Field>
        <PasswordChecklist password={next} compact />
        <Field label="Confirmar nova senha" htmlFor="cp-confirm" required>
          <PasswordField
            id="cp-confirm"
            value={confirm}
            onChange={setConfirm}
            autoComplete="new-password"
            disabled={mutation.isPending}
            invalid={confirm.length > 0 && confirm !== next}
            onEnter={submit}
          />
        </Field>
        <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
      </form>
    </Modal>
  );
}
