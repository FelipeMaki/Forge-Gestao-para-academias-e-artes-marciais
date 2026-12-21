import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarDays, Clock, MapPin, Pencil, Search, UserMinus, UserPlus, Users } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api, toQuery } from '../lib/api';
import { formatDate, formatPercent, formatPhone, formatSchedule, initials } from '../lib/format';
import { useDebouncedValue } from '../lib/hooks';
import { studentStatusLabel, studentStatusTone } from '../lib/status';
import type { ClassDetail, Paged, StudentListItem } from '../lib/types';
import { Badge, Button, ConfirmDialog, EmptyState, ErrorState, Input, Modal, Spinner } from './ui';

interface ClassDetailModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  classId: string | null;
  onEdit: (detail: ClassDetail) => void;
}

export function ClassDetailModal({ open, onOpenChange, classId, onEdit }: ClassDetailModalProps) {
  const queryClient = useQueryClient();
  const [searchInput, setSearchInput] = useState('');
  const search = useDebouncedValue(searchInput.trim(), 350);
  const [removeTarget, setRemoveTarget] = useState<{ studentId: string; fullName: string } | null>(null);

  // Clear the search and pending removal when the modal closes (adjust state during render).
  const [wasOpen, setWasOpen] = useState(open);
  if (open !== wasOpen) {
    setWasOpen(open);
    if (!open) {
      setSearchInput('');
      setRemoveTarget(null);
    }
  }

  const detailQuery = useQuery({
    queryKey: ['class', classId],
    queryFn: () => api<ClassDetail>(`/api/classes/${classId}`),
    enabled: open && Boolean(classId),
  });

  const candidatesQuery = useQuery({
    queryKey: ['students', 'enroll-options', search],
    queryFn: () =>
      api<Paged<StudentListItem>>(`/api/students${toQuery({ status: 'active', search: search || undefined, page: 1, pageSize: 30 })}`),
    enabled: open,
  });

  const invalidate = (id: string) => {
    void queryClient.invalidateQueries({ queryKey: ['class', id] });
    void queryClient.invalidateQueries({ queryKey: ['classes'] });
    void queryClient.invalidateQueries({ queryKey: ['students'] });
    void queryClient.invalidateQueries({ queryKey: ['student'] });
    void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
  };

  const enrollMutation = useMutation({
    mutationFn: (studentId: string) => api<{ message: string }>(`/api/classes/${classId}/enrollments`, { method: 'POST', body: { studentId } }),
    onSuccess: (result) => {
      toast.success(result.message || 'Aluno matriculado na turma.');
      setSearchInput('');
      if (classId) invalidate(classId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const unenrollMutation = useMutation({
    mutationFn: (studentId: string) => api<void>(`/api/classes/${classId}/enrollments/${studentId}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.success('Matrícula removida da turma.');
      setRemoveTarget(null);
      if (classId) invalidate(classId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const detail = detailQuery.data;
  const enrolledIds = new Set((detail?.students ?? []).map((student) => student.studentId));
  const candidates = (candidatesQuery.data?.items ?? []).filter((student) => !enrolledIds.has(student.id));
  const isFull = detail ? detail.enrolledCount >= detail.capacity : false;

  return (
    <Modal
      open={open}
      onOpenChange={(value) => {
        if (!enrollMutation.isPending && !unenrollMutation.isPending) onOpenChange(value);
      }}
      title={detail?.name ?? 'Turma'}
      description={detail ? `${detail.modalityName}${detail.instructorName ? ` · Prof. ${detail.instructorName}` : ''}` : 'Detalhes e matrículas da turma'}
      size="lg"
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)}>
            Fechar
          </Button>
          {detail ? (
            <Button icon={Pencil} onClick={() => onEdit(detail)}>
              Editar turma
            </Button>
          ) : null}
        </>
      }
    >
      {detailQuery.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
          <Spinner /> Carregando turma…
        </div>
      ) : detailQuery.isError ? (
        <ErrorState message={(detailQuery.error as Error).message} onRetry={() => void detailQuery.refetch()} />
      ) : detail ? (
        <div className="space-y-6">
          <div className="flex flex-wrap items-center gap-2">
            <span className="inline-flex items-center gap-1.5 rounded-full border border-cream-200 bg-cream-50 px-2.5 py-1 text-xs font-semibold text-ink-700">
              <span className="h-2.5 w-2.5 rounded-full" style={{ backgroundColor: detail.modalityColor }} />
              {detail.modalityName}
            </span>
            <Badge tone={detail.isActive ? 'success' : 'neutral'} dot>
              {detail.isActive ? 'Turma ativa' : 'Turma inativa'}
            </Badge>
            {detail.room ? (
              <span className="inline-flex items-center gap-1.5 text-xs font-medium text-ink-500">
                <MapPin className="h-3.5 w-3.5" /> {detail.room}
              </span>
            ) : null}
          </div>

          <div className="grid gap-4 sm:grid-cols-2">
            <div className="rounded-2xl border border-cream-200 bg-cream-50/60 p-4">
              <p className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">
                <CalendarDays className="h-3.5 w-3.5" /> Horários
              </p>
              <div className="mt-2.5 flex flex-wrap gap-1.5">
                {detail.schedules.map((schedule, index) => (
                  <span key={schedule.id ?? index} className="rounded-lg border border-cream-200 bg-white px-2.5 py-1 text-xs font-semibold text-ink-700">
                    {formatSchedule(schedule)}
                  </span>
                ))}
              </div>
            </div>
            <div className="rounded-2xl border border-cream-200 bg-cream-50/60 p-4">
              <div className="flex items-center justify-between gap-2">
                <p className="flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">
                  <Users className="h-3.5 w-3.5" /> Ocupação
                </p>
                <span className="font-display text-2xl font-bold leading-none text-ink-900">
                  {detail.enrolledCount}
                  <span className="text-base font-semibold text-ink-400">/{detail.capacity}</span>
                </span>
              </div>
              <div className="mt-3 h-2 overflow-hidden rounded-full bg-cream-200">
                <div
                  className={`h-full rounded-full transition-all ${isFull ? 'bg-danger-500' : 'bg-flame-500'}`}
                  style={{ width: `${Math.min(100, Math.round((detail.enrolledCount / Math.max(1, detail.capacity)) * 100))}%` }}
                />
              </div>
              <p className="mt-2 text-[11.5px] font-medium text-ink-400">
                {isFull ? 'Turma lotada' : `${detail.capacity - detail.enrolledCount} vaga(s) disponível(is)`} · {formatPercent(detail.enrolledCount, detail.capacity)} ocupada
              </p>
            </div>
          </div>

          {detail.notes ? (
            <p className="rounded-xl border border-cream-200 bg-white px-4 py-3 text-[13px] leading-relaxed text-ink-600">{detail.notes}</p>
          ) : null}

          <section>
            <h3 className="mb-3 text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">
              Alunos matriculados ({detail.students.length})
            </h3>
            {detail.students.length === 0 ? (
              <EmptyState
                icon={Users}
                title="Nenhum aluno matriculado"
                description="Use o campo abaixo para matricular alunos ativos nesta turma."
                className="rounded-2xl border border-dashed border-cream-300 py-8"
              />
            ) : (
              <ul className="divide-y divide-cream-200 rounded-2xl border border-cream-200">
                {detail.students.map((student) => (
                  <li key={student.studentId} className="flex items-center gap-3 px-4 py-3">
                    <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-ink-900 text-[11px] font-bold text-cream-50">
                      {initials(student.fullName)}
                    </span>
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-sm font-semibold text-ink-900">{student.fullName}</p>
                      <p className="text-xs text-ink-400">
                        {formatPhone(student.phone)} · matriculado em {formatDate(student.enrolledAt)}
                      </p>
                    </div>
                    <Badge tone={studentStatusTone(student.status)} className="hidden sm:inline-flex">
                      {studentStatusLabel(student.status)}
                    </Badge>
                    <button
                      type="button"
                      title="Remover matrícula"
                      aria-label={`Remover ${student.fullName} da turma`}
                      onClick={() => setRemoveTarget({ studentId: student.studentId, fullName: student.fullName })}
                      className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg text-ink-400 transition-colors hover:bg-danger-50 hover:text-danger-600"
                    >
                      <UserMinus className="h-4 w-4" />
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </section>

          <section className="rounded-2xl border border-cream-200 bg-cream-50/60 p-4">
            <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Matricular aluno</h3>
            {!detail.isActive ? (
              <p className="mt-2 text-xs leading-relaxed text-ink-500">
                Esta turma está inativa. Reative-a pela edição da turma para permitir novas matrículas.
              </p>
            ) : isFull ? (
              <p className="mt-2 text-xs leading-relaxed text-ink-500">
                A turma está lotada ({detail.capacity} vagas). Aumente a capacidade pela edição da turma para matricular mais alunos.
              </p>
            ) : (
              <>
                <div className="relative mt-3">
                  <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-400" />
                  <Input
                    value={searchInput}
                    onChange={(event) => setSearchInput(event.target.value)}
                    placeholder="Buscar aluno ativo por nome, e-mail ou telefone…"
                    className="pl-10"
                    aria-label="Buscar aluno para matricular"
                  />
                </div>
                <div className="mt-3">
                  {candidatesQuery.isLoading ? (
                    <div className="flex items-center gap-2 py-2 text-xs text-ink-400">
                      <Spinner className="h-4 w-4" /> Buscando alunos…
                    </div>
                  ) : candidates.length === 0 ? (
                    <p className="py-1 text-xs text-ink-400">
                      {search ? 'Nenhum aluno ativo encontrado para a busca.' : 'Todos os alunos ativos já estão matriculados ou não há alunos ativos.'}
                    </p>
                  ) : (
                    <ul className="max-h-52 space-y-1.5 overflow-y-auto pr-1 scrollbar-thin">
                      {candidates.slice(0, 8).map((student) => (
                        <li key={student.id} className="flex items-center gap-3 rounded-xl border border-cream-200 bg-white px-3 py-2">
                          <div className="min-w-0 flex-1">
                            <p className="truncate text-[13px] font-semibold text-ink-900">{student.fullName}</p>
                            <p className="text-[11.5px] text-ink-400">{formatPhone(student.phone)}</p>
                          </div>
                          <Button
                            size="sm"
                            variant="soft"
                            icon={UserPlus}
                            loading={enrollMutation.isPending && enrollMutation.variables === student.id}
                            disabled={enrollMutation.isPending}
                            onClick={() => enrollMutation.mutate(student.id)}
                          >
                            Matricular
                          </Button>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </>
            )}
          </section>

          <p className="flex items-center gap-1.5 text-[11px] text-ink-400">
            <Clock className="h-3.5 w-3.5" /> Alunos inativos não podem ser matriculados em turmas.
          </p>
        </div>
      ) : null}

      <ConfirmDialog
        open={removeTarget !== null}
        onOpenChange={(value) => {
          if (!value && !unenrollMutation.isPending) setRemoveTarget(null);
        }}
        title="Remover matrícula"
        description={
          removeTarget
            ? `Remover ${removeTarget.fullName} da turma? O aluno deixa de ocupar uma vaga, mas continua cadastrado na academia.`
            : ''
        }
        confirmLabel="Remover matrícula"
        loading={unenrollMutation.isPending}
        onConfirm={() => {
          if (removeTarget) unenrollMutation.mutate(removeTarget.studentId);
        }}
      />
    </Modal>
  );
}
