import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Dumbbell, Pencil, Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { MODALITY_TYPE_LABELS } from '../../lib/format';
import type { Modality, ModalityType } from '../../lib/types';
import { Badge, Button, Card, CardHeader, ConfirmDialog, EmptyState, ErrorState, Field, Input, Modal, Select, Spinner, Switch } from '../ui';

interface ModalityFormState {
  name: string;
  type: ModalityType;
  color: string;
  sortOrder: string;
  isActive: boolean;
}

const EMPTY_FORM: ModalityFormState = { name: '', type: 'Strength', color: '#F25A1C', sortOrder: '0', isActive: true };

export function ModalitiesSection() {
  const queryClient = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<Modality | null>(null);
  const [form, setForm] = useState<ModalityFormState>(EMPTY_FORM);
  const [formError, setFormError] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<Modality | null>(null);

  const query = useQuery({
    queryKey: ['modalities'],
    queryFn: () => api<Modality[]>('/api/modalities'),
  });

  const mutation = useMutation({
    mutationFn: (payload: { name: string; type: ModalityType; color: string; sortOrder: number; isActive: boolean }) =>
      editing
        ? api<Modality>(`/api/modalities/${editing.id}`, { method: 'PUT', body: payload })
        : api<Modality>('/api/modalities', { method: 'POST', body: payload }),
    onSuccess: () => {
      toast.success(editing ? 'Modalidade atualizada.' : 'Modalidade criada.');
      void queryClient.invalidateQueries({ queryKey: ['modalities'] });
      setModalOpen(false);
    },
    onError: (error: Error) => setFormError(error.message),
  });

  const deleteMutation = useMutation({
    mutationFn: (modality: Modality) => api<void>(`/api/modalities/${modality.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.success('Modalidade excluída.');
      void queryClient.invalidateQueries({ queryKey: ['modalities'] });
      setDeleting(null);
    },
    onError: (error: Error) => {
      toast.error(error.message);
      setDeleting(null);
    },
  });

  // Load the form when the modal opens for a different modality (adjust state during render).
  const formKey = modalOpen ? (editing?.id ?? 'new') : null;
  const [loadedFormKey, setLoadedFormKey] = useState<string | null>(null);
  if (formKey !== loadedFormKey) {
    setLoadedFormKey(formKey);
    if (formKey !== null) {
      setForm(
        editing
          ? {
              name: editing.name,
              type: editing.type,
              color: editing.color,
              sortOrder: String(editing.sortOrder),
              isActive: editing.isActive,
            }
          : EMPTY_FORM,
      );
      setFormError(null);
    }
  }

  const submit = () => {
    setFormError(null);
    if (form.name.trim().length < 2) {
      setFormError('Informe um nome de modalidade entre 2 e 80 caracteres.');
      return;
    }
    if (!/^#[0-9A-Fa-f]{6}$/.test(form.color)) {
      setFormError('Informe uma cor hexadecimal válida, como #F25A1C.');
      return;
    }
    const sortOrder = Number(form.sortOrder);
    if (!Number.isInteger(sortOrder) || sortOrder < 0 || sortOrder > 999) {
      setFormError('A ordem deve estar entre 0 e 999.');
      return;
    }
    mutation.mutate({ name: form.name.trim(), type: form.type, color: form.color.toUpperCase(), sortOrder, isActive: form.isActive });
  };

  const list = query.data ?? [];

  return (
    <Card>
      <CardHeader
        title="Modalidades"
        description="Musculação, artes marciais e demais atividades oferecidas pela academia."
        icon={Dumbbell}
        action={
          <Button
            size="sm"
            icon={Plus}
            onClick={() => {
              setEditing(null);
              setModalOpen(true);
            }}
          >
            Nova modalidade
          </Button>
        }
      />
      {query.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-12 text-sm text-ink-400">
          <Spinner /> Carregando modalidades…
        </div>
      ) : query.isError ? (
        <div className="p-5">
          <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />
        </div>
      ) : list.length === 0 ? (
        <EmptyState
          icon={Dumbbell}
          title="Nenhuma modalidade cadastrada"
          description="Cadastre as modalidades para vinculá-las a alunos, turmas e planos."
          action={
            <Button
              icon={Plus}
              onClick={() => {
                setEditing(null);
                setModalOpen(true);
              }}
            >
              Nova modalidade
            </Button>
          }
        />
      ) : (
        <ul className="divide-y divide-cream-200">
          {list.map((modality) => (
            <li key={modality.id} className="flex items-center gap-3 px-5 py-3.5">
              <span className="h-9 w-2 shrink-0 rounded-full" style={{ backgroundColor: modality.color }} />
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-semibold text-ink-900">{modality.name}</p>
                <p className="text-xs text-ink-400">
                  {MODALITY_TYPE_LABELS[modality.type] ?? modality.type} · ordem {modality.sortOrder} · {modality.color}
                </p>
              </div>
              <Badge tone={modality.isActive ? 'success' : 'neutral'} dot>
                {modality.isActive ? 'Ativa' : 'Inativa'}
              </Badge>
              <button
                type="button"
                aria-label={`Editar modalidade ${modality.name}`}
                title="Editar"
                onClick={() => {
                  setEditing(modality);
                  setModalOpen(true);
                }}
                className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
              >
                <Pencil className="h-4 w-4" />
              </button>
              <button
                type="button"
                aria-label={`Excluir modalidade ${modality.name}`}
                title="Excluir"
                onClick={() => setDeleting(modality)}
                className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-danger-50 hover:text-danger-600"
              >
                <Trash2 className="h-4 w-4" />
              </button>
            </li>
          ))}
        </ul>
      )}

      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(value) => {
          if (!value && !deleteMutation.isPending) setDeleting(null);
        }}
        title="Excluir modalidade"
        description={
          deleting
            ? `Excluir permanentemente a modalidade "${deleting.name}"? A exclusão só é permitida se não houver alunos ou turmas vinculados; caso contrário, desative-a.`
            : ''
        }
        confirmLabel="Excluir modalidade"
        loading={deleteMutation.isPending}
        onConfirm={() => {
          if (deleting) deleteMutation.mutate(deleting);
        }}
      />

      <Modal
        open={modalOpen}
        onOpenChange={(value) => {
          if (!mutation.isPending) setModalOpen(value);
        }}
        title={editing ? 'Editar modalidade' : 'Nova modalidade'}
        description="A cor é usada para identificar a modalidade em turmas, alunos e agenda."
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={mutation.isPending}>
              Cancelar
            </Button>
            <Button onClick={submit} loading={mutation.isPending}>
              {editing ? 'Salvar alterações' : 'Criar modalidade'}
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
          <Field label="Nome" htmlFor="modality-name" required>
            <Input
              id="modality-name"
              value={form.name}
              onChange={(event) => setForm((current) => ({ ...current, name: event.target.value }))}
              placeholder="Ex.: Jiu-Jitsu, Musculação"
              disabled={mutation.isPending}
            />
          </Field>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Tipo" htmlFor="modality-type" required>
              <Select
                id="modality-type"
                value={form.type}
                onChange={(event) => setForm((current) => ({ ...current, type: event.target.value as ModalityType }))}
                disabled={mutation.isPending}
              >
                <option value="Strength">Musculação</option>
                <option value="MartialArt">Arte marcial</option>
              </Select>
            </Field>
            <Field label="Ordem de exibição" htmlFor="modality-order" required>
              <Input
                id="modality-order"
                type="number"
                min={0}
                max={999}
                value={form.sortOrder}
                onChange={(event) => setForm((current) => ({ ...current, sortOrder: event.target.value }))}
                disabled={mutation.isPending}
              />
            </Field>
          </div>
          <Field label="Cor" htmlFor="modality-color" required hint="Formato hexadecimal, ex.: #F25A1C.">
            <div className="flex items-center gap-2">
              <input
                type="color"
                aria-label="Selecionar cor"
                value={/^#[0-9A-Fa-f]{6}$/.test(form.color) ? form.color : '#F25A1C'}
                onChange={(event) => setForm((current) => ({ ...current, color: event.target.value.toUpperCase() }))}
                className="h-10 w-12 shrink-0 cursor-pointer rounded-xl border border-cream-300 bg-white p-1"
                disabled={mutation.isPending}
              />
              <Input
                id="modality-color"
                value={form.color}
                onChange={(event) => setForm((current) => ({ ...current, color: event.target.value }))}
                maxLength={7}
                disabled={mutation.isPending}
              />
            </div>
          </Field>
          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="modality-active"
              checked={form.isActive}
              onCheckedChange={(checked) => setForm((current) => ({ ...current, isActive: checked }))}
              disabled={mutation.isPending}
              label="Modalidade ativa"
              description="Modalidades inativas continuam visíveis em cadastros antigos, mas não devem ser usadas em novas turmas."
            />
          </div>
          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>
    </Card>
  );
}
