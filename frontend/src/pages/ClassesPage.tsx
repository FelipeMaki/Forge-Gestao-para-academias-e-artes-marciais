import { useQuery } from '@tanstack/react-query';
import { CalendarDays, Clock, FilterX, MapPin, Pencil, Plus, Search, Users } from 'lucide-react';
import { useState } from 'react';
import { ClassDetailModal } from '../components/ClassDetailModal';
import { ClassFormModal } from '../components/ClassFormModal';
import {
  Badge,
  Button,
  Card,
  EmptyState,
  ErrorState,
  Input,
  PageHeader,
  PageLoader,
  Select,
} from '../components/ui';
import { api, toQuery } from '../lib/api';
import { formatPercent, formatSchedule } from '../lib/format';
import { useDebouncedValue } from '../lib/hooks';
import type { ClassDetail, ClassListItem, Modality } from '../lib/types';

export function ClassesPage() {
  const [searchInput, setSearchInput] = useState('');
  const search = useDebouncedValue(searchInput.trim(), 350);
  const [modalityId, setModalityId] = useState('');
  const [status, setStatus] = useState('');

  const [formOpen, setFormOpen] = useState(false);
  const [editingClass, setEditingClass] = useState<ClassListItem | null>(null);
  const [detailOpen, setDetailOpen] = useState(false);
  const [detailClassId, setDetailClassId] = useState<string | null>(null);

  const modalitiesQuery = useQuery({
    queryKey: ['modalities'],
    queryFn: () => api<Modality[]>('/api/modalities'),
    staleTime: 60_000,
  });

  const classesQuery = useQuery({
    queryKey: ['classes', { search, modalityId, status }],
    queryFn: () =>
      api<ClassListItem[]>(
        `/api/classes${toQuery({
          search: search || undefined,
          modalityId: modalityId || undefined,
          status: status || undefined,
        })}`,
      ),
  });

  const hasFilters = Boolean(search || modalityId || status);
  const clearFilters = () => {
    setSearchInput('');
    setModalityId('');
    setStatus('');
  };

  const openNew = () => {
    setEditingClass(null);
    setFormOpen(true);
  };

  const openEdit = (item: ClassListItem) => {
    setEditingClass(item);
    setFormOpen(true);
  };

  const openDetail = (id: string) => {
    setDetailClassId(id);
    setDetailOpen(true);
  };

  const handleEditFromDetail = (detail: ClassDetail) => {
    setDetailOpen(false);
    openEdit(detail);
  };

  const classes = classesQuery.data ?? [];

  return (
    <div className="animate-fade-in">
      <PageHeader
        title="Turmas"
        subtitle="Organize as aulas por modalidade, dias, horários e vagas. Matricule ou remova alunos em poucos cliques."
        eyebrow="Aulas e horários"
        actions={
          <Button icon={Plus} onClick={openNew}>
            Nova turma
          </Button>
        }
      />

      <Card className="mb-5 p-4">
        <div className="grid gap-3 md:grid-cols-[1fr_220px_180px_auto] md:items-end">
          <div>
            <label htmlFor="classes-search" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Buscar
            </label>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-400" />
              <Input
                id="classes-search"
                value={searchInput}
                onChange={(event) => setSearchInput(event.target.value)}
                placeholder="Nome da turma ou modalidade…"
                className="pl-10"
              />
            </div>
          </div>
          <div>
            <label htmlFor="classes-modality" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Modalidade
            </label>
            <Select id="classes-modality" value={modalityId} onChange={(event) => setModalityId(event.target.value)}>
              <option value="">Todas</option>
              {(modalitiesQuery.data ?? []).map((modality) => (
                <option key={modality.id} value={modality.id}>
                  {modality.name}
                </option>
              ))}
            </Select>
          </div>
          <div>
            <label htmlFor="classes-status" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Status
            </label>
            <Select id="classes-status" value={status} onChange={(event) => setStatus(event.target.value)}>
              <option value="">Todas</option>
              <option value="active">Ativas</option>
              <option value="inactive">Inativas</option>
            </Select>
          </div>
          <Button variant="ghost" icon={FilterX} onClick={clearFilters} disabled={!hasFilters}>
            Limpar
          </Button>
        </div>
      </Card>

      {classesQuery.isLoading ? (
        <PageLoader label="Carregando turmas…" />
      ) : classesQuery.isError ? (
        <ErrorState message={(classesQuery.error as Error).message} onRetry={() => void classesQuery.refetch()} />
      ) : classes.length === 0 ? (
        <Card>
          <EmptyState
            icon={CalendarDays}
            title={hasFilters ? 'Nenhuma turma encontrada' : 'Crie a primeira turma'}
            description={
              hasFilters
                ? 'Ajuste a busca ou os filtros para encontrar a turma desejada.'
                : 'Monte o quadro de aulas da academia com dias, horários, instrutor e capacidade de vagas.'
            }
            action={
              hasFilters ? (
                <Button variant="secondary" icon={FilterX} onClick={clearFilters}>
                  Limpar filtros
                </Button>
              ) : (
                <Button icon={Plus} onClick={openNew}>
                  Nova turma
                </Button>
              )
            }
          />
        </Card>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {classes.map((item) => {
            const full = item.enrolledCount >= item.capacity;
            const occupancy = Math.min(100, Math.round((item.enrolledCount / Math.max(1, item.capacity)) * 100));
            return (
              <Card key={item.id} className="flex flex-col overflow-hidden transition-shadow hover:shadow-lift">
                <div className="h-1.5 w-full" style={{ backgroundColor: item.modalityColor }} />
                <div className="flex flex-1 flex-col p-5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">{item.modalityName}</p>
                      <h2 className="mt-0.5 truncate font-display text-2xl font-semibold leading-tight tracking-wide text-ink-900">
                        {item.name}
                      </h2>
                    </div>
                    <Badge tone={item.isActive ? 'success' : 'neutral'} dot>
                      {item.isActive ? 'Ativa' : 'Inativa'}
                    </Badge>
                  </div>

                  <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-1.5 text-xs text-ink-500">
                    <span className="inline-flex items-center gap-1.5">
                      <Users className="h-3.5 w-3.5 text-ink-400" />
                      {item.instructorName ? `Prof. ${item.instructorName}` : 'Sem instrutor'}
                    </span>
                    {item.room ? (
                      <span className="inline-flex items-center gap-1.5">
                        <MapPin className="h-3.5 w-3.5 text-ink-400" />
                        {item.room}
                      </span>
                    ) : null}
                  </div>

                  <div className="mt-4 flex flex-wrap gap-1.5">
                    {item.schedules.map((schedule, index) => (
                      <span
                        key={schedule.id ?? index}
                        className="inline-flex items-center gap-1.5 rounded-lg border border-cream-200 bg-cream-50 px-2 py-1 text-[11.5px] font-semibold text-ink-700"
                      >
                        <Clock className="h-3 w-3 text-ink-400" />
                        {formatSchedule(schedule)}
                      </span>
                    ))}
                  </div>

                  <div className="mt-5">
                    <div className="flex items-center justify-between text-xs font-semibold text-ink-500">
                      <span>
                        {item.enrolledCount} de {item.capacity} vagas ocupadas
                      </span>
                      <span className={full ? 'text-danger-600' : 'text-ink-400'}>{full ? 'Lotada' : formatPercent(item.enrolledCount, item.capacity)}</span>
                    </div>
                    <div className="mt-1.5 h-2 overflow-hidden rounded-full bg-cream-200">
                      <div
                        className={`h-full rounded-full transition-all ${full ? 'bg-danger-500' : 'bg-flame-500'}`}
                        style={{ width: `${occupancy}%` }}
                      />
                    </div>
                  </div>

                  <div className="mt-5 flex items-center gap-2 border-t border-cream-200 pt-4">
                    <Button variant="dark" size="sm" className="flex-1" icon={Users} onClick={() => openDetail(item.id)}>
                      Ver turma e alunos
                    </Button>
                    <Button variant="secondary" size="sm" icon={Pencil} onClick={() => openEdit(item)} aria-label={`Editar turma ${item.name}`}>
                      Editar
                    </Button>
                  </div>
                </div>
              </Card>
            );
          })}
        </div>
      )}

      <ClassFormModal
        open={formOpen}
        onOpenChange={(open) => {
          setFormOpen(open);
          if (!open) setEditingClass(null);
        }}
        classItem={editingClass}
      />

      <ClassDetailModal
        open={detailOpen}
        onOpenChange={(open) => {
          setDetailOpen(open);
          if (!open) setDetailClassId(null);
        }}
        classId={detailClassId}
        onEdit={handleEditFromDetail}
      />
    </div>
  );
}
