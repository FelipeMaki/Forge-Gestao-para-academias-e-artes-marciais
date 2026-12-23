import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Eye, FilterX, MessageCircle, Pencil, Power, Search, UserCheck, UserPlus, Users } from 'lucide-react';
import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { toast } from 'sonner';
import { StudentFormModal } from '../components/StudentFormModal';
import {
  Badge,
  Button,
  Card,
  ConfirmDialog,
  EmptyState,
  ErrorState,
  Input,
  PageLoader,
  PageHeader,
  Pagination,
  Select,
} from '../components/ui';
import { api, toQuery } from '../lib/api';
import { formatCurrency, formatPhone, initials } from '../lib/format';
import { useDebouncedValue } from '../lib/hooks';
import { studentStatusLabel, studentStatusTone } from '../lib/status';
import type { Modality, Paged, StudentListItem, StudentStatus, WhatsAppChargeResponse } from '../lib/types';

const PAGE_SIZE = 10;

export function StudentsPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const [searchInput, setSearchInput] = useState('');
  const search = useDebouncedValue(searchInput.trim(), 350);
  const [status, setStatus] = useState(() => {
    const value = searchParams.get('status') ?? '';
    return ['active', 'inactive'].includes(value) ? value : '';
  });
  const [modalityId, setModalityId] = useState(() => searchParams.get('modalityId') ?? '');
  const [page, setPage] = useState(1);

  const [formOpen, setFormOpen] = useState(() => searchParams.get('novo') === '1');
  const [formStudentId, setFormStudentId] = useState<string | null>(null);
  const [presetStatus, setPresetStatus] = useState<StudentStatus | undefined>(undefined);
  const [deactivateTarget, setDeactivateTarget] = useState<StudentListItem | null>(null);

  // Return to page 1 whenever a filter changes (adjust state during render).
  const filterKey = `${search}|${status}|${modalityId}`;
  const [pageFilterKey, setPageFilterKey] = useState(filterKey);
  if (filterKey !== pageFilterKey) {
    setPageFilterKey(filterKey);
    if (page !== 1) setPage(1);
  }

  const modalitiesQuery = useQuery({
    queryKey: ['modalities'],
    queryFn: () => api<Modality[]>('/api/modalities'),
    staleTime: 60_000,
  });

  const studentsQuery = useQuery({
    queryKey: ['students', { search, status, modalityId, page }],
    queryFn: () =>
      api<Paged<StudentListItem>>(
        `/api/students${toQuery({
          search: search || undefined,
          status: status || undefined,
          modalityId: modalityId || undefined,
          page,
          pageSize: PAGE_SIZE,
        })}`,
      ),
    placeholderData: (previous) => previous,
  });

  const chargeMutation = useMutation({
    mutationFn: (studentId: string) =>
      api<WhatsAppChargeResponse>(`/api/students/${studentId}/whatsapp-charge`, { method: 'POST' }),
    onSuccess: (result, studentId) => {
      if (result.status === 'Failed' || result.status === 'Cancelled') {
        toast.error(result.message || result.errorMessage || 'Não foi possível enviar a cobrança pelo WhatsApp.');
      } else {
        toast.success(result.message || 'Cobrança enviada pelo WhatsApp.');
      }
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['invoice-summary'] });
      void queryClient.invalidateQueries({ queryKey: ['invoice', result.invoiceId] });
      void queryClient.invalidateQueries({ queryKey: ['student-invoices', studentId] });
      void queryClient.invalidateQueries({ queryKey: ['student', studentId] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const deactivateMutation = useMutation({
    mutationFn: (id: string) => api<void>(`/api/students/${id}`, { method: 'DELETE' }),
    onSuccess: (_data, id) => {
      toast.success('Aluno inativado. Plano, matrículas e lembretes pendentes foram cancelados.');
      void queryClient.invalidateQueries({ queryKey: ['students'] });
      void queryClient.invalidateQueries({ queryKey: ['student', id] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['classes'] });
      setDeactivateTarget(null);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const openForm = (id: string | null, preset?: StudentStatus) => {
    setFormStudentId(id);
    setPresetStatus(preset);
    setFormOpen(true);
  };

  const closeForm = (open: boolean) => {
    setFormOpen(open);
    if (!open) {
      if (searchParams.has('novo')) {
        const next = new URLSearchParams(searchParams);
        next.delete('novo');
        setSearchParams(next, { replace: true });
      }
      setPresetStatus(undefined);
    }
  };

  const hasFilters = Boolean(search || status || modalityId);
  const clearFilters = () => {
    setSearchInput('');
    setStatus('');
    setModalityId('');
    setPage(1);
  };

  const data = studentsQuery.data;
  const items = data?.items ?? [];

  return (
    <div className="animate-fade-in">
      <PageHeader
        title="Alunos"
        subtitle="Cadastro completo de alunos, planos, modalidades e consentimento para lembretes."
        eyebrow="Gestão de pessoas"
        actions={
          <Button icon={UserPlus} onClick={() => openForm(null)}>
            Novo aluno
          </Button>
        }
      />

      <Card className="mb-5 p-4">
        <div className="grid gap-3 md:grid-cols-[1fr_180px_220px_auto] md:items-end">
          <div>
            <label htmlFor="students-search" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Buscar
            </label>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-400" />
              <Input
                id="students-search"
                value={searchInput}
                onChange={(event) => setSearchInput(event.target.value)}
                placeholder="Nome, e-mail ou telefone…"
                className="pl-10"
              />
            </div>
          </div>
          <div>
            <label htmlFor="students-status" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Status
            </label>
            <Select id="students-status" value={status} onChange={(event) => setStatus(event.target.value)}>
              <option value="">Todos</option>
              <option value="active">Ativos</option>
              <option value="inactive">Inativos</option>
            </Select>
          </div>
          <div>
            <label htmlFor="students-modality" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Modalidade
            </label>
            <Select id="students-modality" value={modalityId} onChange={(event) => setModalityId(event.target.value)}>
              <option value="">Todas</option>
              {(modalitiesQuery.data ?? []).map((modality) => (
                <option key={modality.id} value={modality.id}>
                  {modality.name}
                </option>
              ))}
            </Select>
          </div>
          <Button variant="ghost" icon={FilterX} onClick={clearFilters} disabled={!hasFilters} className="md:mb-0">
            Limpar
          </Button>
        </div>
      </Card>

      {studentsQuery.isLoading ? (
        <PageLoader label="Carregando alunos…" />
      ) : studentsQuery.isError ? (
        <ErrorState message={(studentsQuery.error as Error).message} onRetry={() => void studentsQuery.refetch()} />
      ) : items.length === 0 ? (
        <Card>
          <EmptyState
            icon={Users}
            title={hasFilters ? 'Nenhum aluno encontrado' : 'Cadastre o primeiro aluno'}
            description={
              hasFilters
                ? 'Tente ajustar a busca ou limpar os filtros para ver mais resultados.'
                : 'Comece cadastrando os alunos da academia para acompanhar planos, turmas e mensalidades.'
            }
            action={
              hasFilters ? (
                <Button variant="secondary" icon={FilterX} onClick={clearFilters}>
                  Limpar filtros
                </Button>
              ) : (
                <Button icon={UserPlus} onClick={() => openForm(null)}>
                  Novo aluno
                </Button>
              )
            }
          />
        </Card>
      ) : (
        <>
          {/* Tabela (desktop) */}
          <Card className="hidden overflow-hidden lg:block">
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead>
                  <tr className="border-b border-cream-200 bg-cream-50/80 text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">
                    <th className="px-5 py-3.5">Aluno</th>
                    <th className="px-4 py-3.5">Contato</th>
                    <th className="px-4 py-3.5">Modalidades</th>
                    <th className="px-4 py-3.5">Plano</th>
                    <th className="px-4 py-3.5">Status</th>
                    <th className="px-5 py-3.5 text-right">Ações</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-cream-200">
                  {items.map((student) => {
                    const charging = chargeMutation.isPending && chargeMutation.variables === student.id;
                    const chargeDisabled = student.status !== 'Active' || !student.whatsAppOptIn || chargeMutation.isPending;
                    const chargeHint =
                      student.status !== 'Active'
                        ? 'Aluno inativo'
                        : !student.whatsAppOptIn
                          ? 'Aluno sem opt-in no WhatsApp'
                          : 'Cobrar no WhatsApp';
                    return (
                    <tr key={student.id} className="group transition-colors hover:bg-cream-50/70">
                      <td className="px-5 py-3.5">
                        <div className="flex items-center gap-3">
                          <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-ink-900 text-xs font-bold text-cream-50">
                            {initials(student.fullName)}
                          </span>
                          <div className="min-w-0">
                            <Link
                              to={`/alunos/${student.id}`}
                              className="block truncate font-semibold text-ink-900 hover:text-flame-700"
                            >
                              {student.fullName}
                            </Link>
                            <p className="truncate text-xs text-ink-400">{student.email ?? 'Sem e-mail'}</p>
                          </div>
                        </div>
                      </td>
                      <td className="whitespace-nowrap px-4 py-3.5">
                        <span className="text-[13px] font-medium text-ink-700">{formatPhone(student.phone)}</span>
                        <div className="mt-0.5">
                          {student.whatsAppOptIn ? (
                            <span className="text-[11px] font-medium text-success-700">WhatsApp autorizado</span>
                          ) : (
                            <span className="text-[11px] font-medium text-ink-400">Sem opt-in</span>
                          )}
                        </div>
                      </td>
                      <td className="px-4 py-3.5">
                        {student.modalities.length === 0 ? (
                          <span className="text-xs text-ink-400">—</span>
                        ) : (
                          <div className="flex max-w-[220px] flex-wrap gap-1.5">
                            {student.modalities.slice(0, 2).map((modality) => (
                              <span
                                key={modality.modalityId}
                                className="inline-flex items-center gap-1.5 rounded-full border border-cream-200 bg-cream-50 px-2 py-0.5 text-[11.5px] font-medium text-ink-700"
                              >
                                <span className="h-2 w-2 rounded-full" style={{ backgroundColor: modality.color }} />
                                {modality.name}
                              </span>
                            ))}
                            {student.modalities.length > 2 ? (
                              <span className="inline-flex items-center rounded-full bg-cream-100 px-2 py-0.5 text-[11.5px] font-semibold text-ink-500">
                                +{student.modalities.length - 2}
                              </span>
                            ) : null}
                          </div>
                        )}
                      </td>
                      <td className="px-4 py-3.5">
                        {student.plan ? (
                          <div>
                            <p className="text-[13px] font-semibold text-ink-800">{student.plan.planName}</p>
                            <p className="text-[11.5px] text-ink-400">
                              {formatCurrency(student.plan.monthlyPrice)} · vence dia {student.plan.dueDay}
                            </p>
                          </div>
                        ) : (
                          <span className="text-xs text-ink-400">Sem plano</span>
                        )}
                      </td>
                      <td className="px-4 py-3.5">
                        <Badge tone={studentStatusTone(student.status)} dot>
                          {studentStatusLabel(student.status)}
                        </Badge>
                      </td>
                      <td className="px-5 py-3.5">
                        <div className="flex items-center justify-end gap-1.5">
                          <button
                            type="button"
                            title="Ver detalhes"
                            aria-label={`Ver detalhes de ${student.fullName}`}
                            onClick={() => navigate(`/alunos/${student.id}`)}
                            className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
                          >
                            <Eye className="h-4 w-4" />
                          </button>
                          <button
                            type="button"
                            title="Editar aluno"
                            aria-label={`Editar ${student.fullName}`}
                            onClick={() => openForm(student.id)}
                            className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-ink-900/5 hover:text-ink-900"
                          >
                            <Pencil className="h-4 w-4" />
                          </button>
                          <button
                            type="button"
                            title={chargeHint}
                            aria-label={`Cobrar ${student.fullName} no WhatsApp`}
                            disabled={chargeDisabled}
                            onClick={() => chargeMutation.mutate(student.id)}
                            className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-success-50 hover:text-success-700 disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:bg-transparent disabled:hover:text-ink-400"
                          >
                            {charging ? <span className="h-4 w-4 animate-spin rounded-full border-2 border-current border-t-transparent" /> : <MessageCircle className="h-4 w-4" />}
                          </button>
                          {student.status === 'Active' ? (
                            <button
                              type="button"
                              title="Inativar aluno"
                              aria-label={`Inativar ${student.fullName}`}
                              onClick={() => setDeactivateTarget(student)}
                              className="flex h-8 w-8 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-danger-50 hover:text-danger-600"
                            >
                              <Power className="h-4 w-4" />
                            </button>
                          ) : (
                            <button
                              type="button"
                              title="Reativar aluno"
                              aria-label={`Reativar ${student.fullName}`}
                              onClick={() => openForm(student.id, 'Active')}
                              className="flex h-8 w-8 items-center justify-center rounded-lg text-success-600 transition-colors hover:bg-success-50"
                            >
                              <UserCheck className="h-4 w-4" />
                            </button>
                          )}
                        </div>
                      </td>
                    </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            <Pagination page={data!.page} pageSize={data!.pageSize} total={data!.total} onPageChange={setPage} />
          </Card>

          {/* Cards (mobile/tablet) */}
          <div className="space-y-3 lg:hidden">
            {items.map((student) => {
              const charging = chargeMutation.isPending && chargeMutation.variables === student.id;
              const chargeDisabled = student.status !== 'Active' || !student.whatsAppOptIn || chargeMutation.isPending;
              return (
              <Card key={student.id} className="p-4">
                <div className="flex items-start gap-3">
                  <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-ink-900 text-xs font-bold text-cream-50">
                    {initials(student.fullName)}
                  </span>
                  <div className="min-w-0 flex-1">
                    <Link to={`/alunos/${student.id}`} className="block truncate font-semibold text-ink-900 hover:text-flame-700">
                      {student.fullName}
                    </Link>
                    <p className="mt-0.5 text-xs text-ink-400">
                      {formatPhone(student.phone)} · {student.email ?? 'Sem e-mail'}
                    </p>
                  </div>
                  <Badge tone={studentStatusTone(student.status)} dot>
                    {studentStatusLabel(student.status)}
                  </Badge>
                </div>

                <div className="mt-3 flex flex-wrap items-center gap-1.5">
                  {student.modalities.length === 0 ? (
                    <span className="text-xs text-ink-400">Sem modalidades</span>
                  ) : (
                    student.modalities.map((modality) => (
                      <span
                        key={modality.modalityId}
                        className="inline-flex items-center gap-1.5 rounded-full border border-cream-200 bg-cream-50 px-2 py-0.5 text-[11.5px] font-medium text-ink-700"
                      >
                        <span className="h-2 w-2 rounded-full" style={{ backgroundColor: modality.color }} />
                        {modality.name}
                      </span>
                    ))
                  )}
                </div>

                <div className="mt-3 flex items-center justify-between gap-2 rounded-xl bg-cream-50 px-3 py-2 text-xs">
                  {student.plan ? (
                    <>
                      <span className="font-semibold text-ink-800">{student.plan.planName}</span>
                      <span className="text-ink-500">
                        {formatCurrency(student.plan.monthlyPrice)} · dia {student.plan.dueDay}
                      </span>
                    </>
                  ) : (
                    <span className="text-ink-400">Sem plano ativo</span>
                  )}
                </div>

                <div className="mt-3 flex items-center gap-2">
                  <Button variant="secondary" size="sm" icon={Eye} className="flex-1" onClick={() => navigate(`/alunos/${student.id}`)}>
                    Detalhes
                  </Button>
                  <Button variant="secondary" size="sm" icon={Pencil} className="flex-1" onClick={() => openForm(student.id)}>
                    Editar
                  </Button>
                  {student.status === 'Active' ? (
                    <Button variant="dangerOutline" size="sm" icon={Power} onClick={() => setDeactivateTarget(student)} aria-label={`Inativar ${student.fullName}`} />
                  ) : (
                    <Button
                      variant="secondary"
                      size="sm"
                      icon={UserCheck}
                      onClick={() => openForm(student.id, 'Active')}
                      aria-label={`Reativar ${student.fullName}`}
                    />
                  )}
                </div>
                <Button
                  variant="dark"
                  size="sm"
                  icon={MessageCircle}
                  className="mt-2 w-full"
                  disabled={chargeDisabled}
                  loading={charging}
                  title={
                    student.status !== 'Active'
                      ? 'Aluno inativo'
                      : !student.whatsAppOptIn
                        ? 'Aluno sem opt-in no WhatsApp'
                        : 'Enviar cobrança da mensalidade pendente pelo WhatsApp'
                  }
                  aria-label={`Cobrar ${student.fullName} no WhatsApp`}
                  onClick={() => chargeMutation.mutate(student.id)}
                >
                  Cobrar no WhatsApp
                </Button>
              </Card>
              );
            })}
            <Card>
              <Pagination page={data!.page} pageSize={data!.pageSize} total={data!.total} onPageChange={setPage} />
            </Card>
          </div>
        </>
      )}

      <StudentFormModal open={formOpen} onOpenChange={closeForm} studentId={formStudentId} presetStatus={presetStatus} />

      <ConfirmDialog
        open={deactivateTarget !== null}
        onOpenChange={(open) => {
          if (!open && !deactivateMutation.isPending) setDeactivateTarget(null);
        }}
        title="Inativar aluno"
        description={
          deactivateTarget
            ? `Inativar ${deactivateTarget.fullName}? O plano ativo, as matrículas em turmas e os lembretes de WhatsApp pendentes serão cancelados. O histórico financeiro é preservado.`
            : ''
        }
        confirmLabel="Inativar aluno"
        loading={deactivateMutation.isPending}
        onConfirm={() => {
          if (deactivateTarget) deactivateMutation.mutate(deactivateTarget.id);
        }}
      />
    </div>
  );
}
