import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Pencil, Plus, Tags, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { formatCurrency, parseCurrencyInput } from '../../lib/format';
import type { Plan } from '../../lib/types';
import { Badge, Button, Card, CardHeader, ConfirmDialog, EmptyState, ErrorState, Field, Input, Modal, Spinner, Switch, Textarea } from '../ui';

interface PlanFormState {
  name: string;
  description: string;
  price: string;
  isActive: boolean;
}

const EMPTY_FORM: PlanFormState = { name: '', description: '', price: '', isActive: true };

export function PlansSection() {
  const queryClient = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<Plan | null>(null);
  const [form, setForm] = useState<PlanFormState>(EMPTY_FORM);
  const [formError, setFormError] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<Plan | null>(null);

  const query = useQuery({
    queryKey: ['plans'],
    queryFn: () => api<Plan[]>('/api/plans'),
  });

  const mutation = useMutation({
    mutationFn: (payload: { name: string; description: string | null; monthlyPrice: number; isActive: boolean }) =>
      editing
        ? api<Plan>(`/api/plans/${editing.id}`, { method: 'PUT', body: payload })
        : api<Plan>('/api/plans', { method: 'POST', body: payload }),
    onSuccess: () => {
      toast.success(editing ? 'Plano atualizado.' : 'Plano criado.');
      void queryClient.invalidateQueries({ queryKey: ['plans'] });
      setModalOpen(false);
    },
    onError: (error: Error) => setFormError(error.message),
  });

  const deleteMutation = useMutation({
    mutationFn: (plan: Plan) => api<void>(`/api/plans/${plan.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.success('Plano excluído.');
      void queryClient.invalidateQueries({ queryKey: ['plans'] });
      setDeleting(null);
    },
    onError: (error: Error) => {
      toast.error(error.message);
      setDeleting(null);
    },
  });

  // Load the form when the modal opens for a different plan (adjust state during render).
  const formKey = modalOpen ? (editing?.id ?? 'new') : null;
  const [loadedFormKey, setLoadedFormKey] = useState<string | null>(null);
  if (formKey !== loadedFormKey) {
    setLoadedFormKey(formKey);
    if (formKey !== null) {
      setForm(
        editing
          ? {
              name: editing.name,
              description: editing.description ?? '',
              price: editing.monthlyPrice.toFixed(2).replace('.', ','),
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
      setFormError('Informe um nome de plano entre 2 e 120 caracteres.');
      return;
    }
    const monthlyPrice = parseCurrencyInput(form.price);
    if (monthlyPrice <= 0 || monthlyPrice > 50000) {
      setFormError('Informe um valor mensal maior que zero.');
      return;
    }
    if (Math.round(monthlyPrice * 100) !== monthlyPrice * 100) {
      setFormError('O valor mensal deve ter no máximo duas casas decimais.');
      return;
    }
    mutation.mutate({
      name: form.name.trim(),
      description: form.description.trim() || null,
      monthlyPrice: Math.round(monthlyPrice * 100) / 100,
      isActive: form.isActive,
    });
  };

  const list = query.data ?? [];

  return (
    <Card>
      <CardHeader
        title="Planos"
        description="Valores mensais e condições oferecidos aos alunos. O plano define o valor e o vencimento das mensalidades."
        icon={Tags}
        action={
          <Button
            size="sm"
            icon={Plus}
            onClick={() => {
              setEditing(null);
              setModalOpen(true);
            }}
          >
            Novo plano
          </Button>
        }
      />
      {query.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-12 text-sm text-ink-400">
          <Spinner /> Carregando planos…
        </div>
      ) : query.isError ? (
        <div className="p-5">
          <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />
        </div>
      ) : list.length === 0 ? (
        <EmptyState
          icon={Tags}
          title="Nenhum plano cadastrado"
          description="Crie os planos mensais para vincular aos alunos e gerar mensalidades."
          action={
            <Button
              icon={Plus}
              onClick={() => {
                setEditing(null);
                setModalOpen(true);
              }}
            >
              Novo plano
            </Button>
          }
        />
      ) : (
        <ul className="divide-y divide-cream-200">
          {list.map((plan) => (
            <li key={plan.id} className="flex items-center gap-4 px-5 py-4">
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                  <p className="text-sm font-semibold text-ink-900">{plan.name}</p>
                  <Badge tone={plan.isActive ? 'success' : 'neutral'} dot>
                    {plan.isActive ? 'Ativo' : 'Inativo'}
                  </Badge>
                </div>
                {plan.description ? <p className="mt-0.5 text-xs leading-relaxed text-ink-400">{plan.description}</p> : null}
              </div>
              <div className="shrink-0 text-right">
                <p className="font-display text-2xl font-bold leading-none text-ink-900">{formatCurrency(plan.monthlyPrice)}</p>
                <p className="text-[11px] text-ink-400">por mês</p>
              </div>
              <button
                type="button"
                aria-label={`Editar plano ${plan.name}`}
                title="Editar"
                onClick={() => {
                  setEditing(plan);
                  setModalOpen(true);
                }}
                className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
              >
                <Pencil className="h-4 w-4" />
              </button>
              <button
                type="button"
                aria-label={`Excluir plano ${plan.name}`}
                title="Excluir"
                onClick={() => setDeleting(plan)}
                className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-danger-50 hover:text-danger-600"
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
        title="Excluir plano"
        description={
          deleting
            ? `Excluir permanentemente o plano "${deleting.name}"? A exclusão só é permitida se não houver alunos ou mensalidades vinculados; caso contrário, desative-o.`
            : ''
        }
        confirmLabel="Excluir plano"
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
        title={editing ? 'Editar plano' : 'Novo plano'}
        description="Alterações de valor valem para novas mensalidades; mensalidades já geradas não mudam."
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={mutation.isPending}>
              Cancelar
            </Button>
            <Button onClick={submit} loading={mutation.isPending}>
              {editing ? 'Salvar alterações' : 'Criar plano'}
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
          <Field label="Nome do plano" htmlFor="plan-name" required>
            <Input
              id="plan-name"
              value={form.name}
              onChange={(event) => setForm((current) => ({ ...current, name: event.target.value }))}
              placeholder="Ex.: Mensal Musculação, Plano Anual"
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Valor mensal" htmlFor="plan-price" required hint="Use vírgula para centavos. Ex.: 129,90">
            <div className="relative">
              <span className="pointer-events-none absolute left-3.5 top-1/2 -translate-y-1/2 text-sm font-semibold text-ink-400">R$</span>
              <Input
                id="plan-price"
                value={form.price}
                onChange={(event) => setForm((current) => ({ ...current, price: event.target.value }))}
                placeholder="0,00"
                inputMode="decimal"
                className="pl-10"
                disabled={mutation.isPending}
              />
            </div>
          </Field>
          <Field label="Descrição" htmlFor="plan-description" optional>
            <Textarea
              id="plan-description"
              value={form.description}
              onChange={(event) => setForm((current) => ({ ...current, description: event.target.value }))}
              placeholder="Ex.: Acesso livre à musculação e avaliação física mensal."
              className="min-h-20"
              disabled={mutation.isPending}
            />
          </Field>
          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="plan-active"
              checked={form.isActive}
              onCheckedChange={(checked) => setForm((current) => ({ ...current, isActive: checked }))}
              disabled={mutation.isPending}
              label="Plano ativo"
              description="Planos inativos não podem ser escolhidos em novos cadastros."
            />
          </div>
          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      </Modal>
    </Card>
  );
}
