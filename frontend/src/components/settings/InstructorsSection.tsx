import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Pencil, Plus, UserRound } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { formatPhone } from '../../lib/format';
import type { Instructor } from '../../lib/types';
import { Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, Spinner, Switch } from '../ui';

interface InstructorFormState {
  name: string;
  phone: string;
  email: string;
  isActive: boolean;
}

const EMPTY_FORM: InstructorFormState = { name: '', phone: '', email: '', isActive: true };

export function InstructorsSection() {
  const queryClient = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<Instructor | null>(null);
  const [form, setForm] = useState<InstructorFormState>(EMPTY_FORM);
  const [formError, setFormError] = useState<string | null>(null);

  const query = useQuery({
    queryKey: ['instructors'],
    queryFn: () => api<Instructor[]>('/api/instructors'),
  });

  const mutation = useMutation({
    mutationFn: (payload: { name: string; phone: string | null; email: string | null; isActive: boolean }) =>
      editing
        ? api<Instructor>(`/api/instructors/${editing.id}`, { method: 'PUT', body: payload })
        : api<Instructor>('/api/instructors', { method: 'POST', body: payload }),
    onSuccess: () => {
      toast.success(editing ? 'Instrutor atualizado.' : 'Instrutor cadastrado.');
      void queryClient.invalidateQueries({ queryKey: ['instructors'] });
      setModalOpen(false);
    },
    onError: (error: Error) => setFormError(error.message),
  });

  // Load the form when the modal opens for a different instructor (adjust state during render).
  const formKey = modalOpen ? (editing?.id ?? 'new') : null;
  const [loadedFormKey, setLoadedFormKey] = useState<string | null>(null);
  if (formKey !== loadedFormKey) {
    setLoadedFormKey(formKey);
    if (formKey !== null) {
      setForm(
        editing
          ? { name: editing.name, phone: editing.phone ?? '', email: editing.email ?? '', isActive: editing.isActive }
          : EMPTY_FORM,
      );
      setFormError(null);
    }
  }

  const submit = () => {
    setFormError(null);
    if (form.name.trim().length < 3) {
      setFormError('Informe o nome do instrutor.');
      return;
    }
    if (form.email.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(form.email.trim())) {
      setFormError('Informe um e-mail válido ou deixe em branco.');
      return;
    }
    mutation.mutate({
      name: form.name.trim(),
      phone: form.phone.trim() || null,
      email: form.email.trim() || null,
      isActive: form.isActive,
    });
  };

  const list = query.data ?? [];

  return (
    <Card>
      <CardHeader
        title="Instrutores"
        description="Professores e mestres responsáveis pelas turmas. Não possuem acesso ao sistema."
        icon={UserRound}
        action={
          <Button
            size="sm"
            icon={Plus}
            onClick={() => {
              setEditing(null);
              setModalOpen(true);
            }}
          >
            Novo instrutor
          </Button>
        }
      />
      {query.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-12 text-sm text-ink-400">
          <Spinner /> Carregando instrutores…
        </div>
      ) : query.isError ? (
        <div className="p-5">
          <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />
        </div>
      ) : list.length === 0 ? (
        <EmptyState
          icon={UserRound}
          title="Nenhum instrutor cadastrado"
          description="Cadastre os instrutores para vinculá-los às turmas da academia."
          action={
            <Button
              icon={Plus}
              onClick={() => {
                setEditing(null);
                setModalOpen(true);
              }}
            >
              Novo instrutor
            </Button>
          }
        />
      ) : (
        <ul className="divide-y divide-cream-200">
          {list.map((instructor) => (
            <li key={instructor.id} className="flex items-center gap-3 px-5 py-3.5">
              <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-cream-100 font-display text-base font-bold text-ink-600">
                {instructor.name.trim().charAt(0).toUpperCase()}
              </span>
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-semibold text-ink-900">{instructor.name}</p>
                <p className="truncate text-xs text-ink-400">
                  {[instructor.phone ? formatPhone(instructor.phone) : null, instructor.email].filter(Boolean).join(' · ') || 'Sem contato informado'}
                </p>
              </div>
              <Badge tone={instructor.isActive ? 'success' : 'neutral'} dot>
                {instructor.isActive ? 'Ativo' : 'Inativo'}
              </Badge>
              <button
                type="button"
                aria-label={`Editar instrutor ${instructor.name}`}
                title="Editar"
                onClick={() => {
                  setEditing(instructor);
                  setModalOpen(true);
                }}
                className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
              >
                <Pencil className="h-4 w-4" />
              </button>
            </li>
          ))}
        </ul>
      )}

      <Modal
        open={modalOpen}
        onOpenChange={(value) => {
          if (!mutation.isPending) setModalOpen(value);
        }}
        title={editing ? 'Editar instrutor' : 'Novo instrutor'}
        description="Instrutores são vinculados às turmas e aparecem na agenda do dashboard."
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={mutation.isPending}>
              Cancelar
            </Button>
            <Button onClick={submit} loading={mutation.isPending}>
              {editing ? 'Salvar alterações' : 'Cadastrar instrutor'}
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
          <Field label="Nome" htmlFor="instructor-name" required>
            <Input
              id="instructor-name"
              value={form.name}
              onChange={(event) => setForm((current) => ({ ...current, name: event.target.value }))}
              placeholder="Ex.: Mestre Rodrigo"
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Telefone" htmlFor="instructor-phone" optional>
            <Input
              id="instructor-phone"
              value={form.phone}
              onChange={(event) => setForm((current) => ({ ...current, phone: event.target.value }))}
              placeholder="(11) 98765-0000"
              inputMode="tel"
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="E-mail" htmlFor="instructor-email" optional>
            <Input
              id="instructor-email"
              type="email"
              value={form.email}
              onChange={(event) => setForm((current) => ({ ...current, email: event.target.value }))}
              placeholder="instrutor@academia.com"
              disabled={mutation.isPending}
            />
          </Field>
          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="instructor-active"
              checked={form.isActive}
              onCheckedChange={(checked) => setForm((current) => ({ ...current, isActive: checked }))}
              disabled={mutation.isPending}
              label="Instrutor ativo"
              description="Instrutores inativos não aparecem como opção em novas turmas."
            />
          </div>
          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>
    </Card>
  );
}
