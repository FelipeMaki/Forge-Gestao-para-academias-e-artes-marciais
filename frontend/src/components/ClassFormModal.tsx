import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../lib/api';
import { DAY_OPTIONS, dayOfWeekIndex } from '../lib/format';
import type { ClassListItem, ClassPayload, Instructor, Modality } from '../lib/types';
import { Button, Field, Input, Modal, Select, Switch, Textarea } from './ui';

interface ScheduleRow {
  dayOfWeek: number;
  startTime: string;
  endTime: string;
}

interface ClassFormModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  classItem: ClassListItem | null;
}

const DEFAULT_SCHEDULE: ScheduleRow = { dayOfWeek: 1, startTime: '18:00', endTime: '19:00' };

export function ClassFormModal({ open, onOpenChange, classItem }: ClassFormModalProps) {
  const queryClient = useQueryClient();
  const isEditing = classItem !== null;

  const modalitiesQuery = useQuery({
    queryKey: ['modalities'],
    queryFn: () => api<Modality[]>('/api/modalities'),
    enabled: open,
    staleTime: 60_000,
  });
  const instructorsQuery = useQuery({
    queryKey: ['instructors'],
    queryFn: () => api<Instructor[]>('/api/instructors'),
    enabled: open,
    staleTime: 60_000,
  });

  const [loadedKey, setLoadedKey] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [modalityId, setModalityId] = useState('');
  const [instructorId, setInstructorId] = useState('');
  const [capacity, setCapacity] = useState('12');
  const [room, setRoom] = useState('');
  const [notes, setNotes] = useState('');
  const [isActive, setIsActive] = useState(true);
  const [schedules, setSchedules] = useState<ScheduleRow[]>([{ ...DEFAULT_SCHEDULE }]);
  const [formError, setFormError] = useState<string | null>(null);

  // Hydrate the form when the modal opens for a different class (adjust state during render).
  const formKey = open ? (classItem?.id ?? 'new') : null;
  if (formKey !== loadedKey) {
    setLoadedKey(formKey);
    if (formKey !== null) {
      if (classItem) {
        setName(classItem.name);
        setModalityId(classItem.modalityId);
        setInstructorId(classItem.instructorId ?? '');
        setCapacity(String(classItem.capacity));
        setRoom(classItem.room ?? '');
        setNotes(classItem.notes ?? '');
        setIsActive(classItem.isActive);
        setSchedules(
          classItem.schedules.length > 0
            ? classItem.schedules.map((schedule) => ({
                dayOfWeek: dayOfWeekIndex(schedule.dayOfWeek),
                startTime: schedule.startTime.slice(0, 5),
                endTime: schedule.endTime.slice(0, 5),
              }))
            : [{ ...DEFAULT_SCHEDULE }],
        );
      } else {
        setName('');
        setModalityId('');
        setInstructorId('');
        setCapacity('12');
        setRoom('');
        setNotes('');
        setIsActive(true);
        setSchedules([{ ...DEFAULT_SCHEDULE }]);
      }
      setFormError(null);
    }
  }

  const mutation = useMutation({
    mutationFn: (payload: ClassPayload) =>
      isEditing
        ? api<ClassListItem>(`/api/classes/${classItem.id}`, { method: 'PUT', body: payload })
        : api<ClassListItem>('/api/classes', { method: 'POST', body: payload }),
    onSuccess: (created) => {
      toast.success(isEditing ? 'Turma atualizada com sucesso.' : 'Turma criada com sucesso.');
      void queryClient.invalidateQueries({ queryKey: ['classes'] });
      void queryClient.invalidateQueries({ queryKey: ['class', created.id] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['student'] });
      onOpenChange(false);
    },
    onError: (error: Error) => setFormError(error.message),
  });

  const modalities = (modalitiesQuery.data ?? []).filter((item) => item.isActive || item.id === modalityId);
  const instructors = (instructorsQuery.data ?? []).filter((item) => item.isActive || item.id === instructorId);

  const updateSchedule = (index: number, patch: Partial<ScheduleRow>) => {
    setSchedules((current) => current.map((row, i) => (i === index ? { ...row, ...patch } : row)));
  };

  const submit = () => {
    setFormError(null);
    if (name.trim().length < 3) {
      setFormError('Informe um nome de turma entre 3 e 120 caracteres.');
      return;
    }
    if (!modalityId) {
      setFormError('Selecione a modalidade da turma.');
      return;
    }
    const parsedCapacity = Number(capacity);
    if (!Number.isInteger(parsedCapacity) || parsedCapacity < 1 || parsedCapacity > 200) {
      setFormError('A capacidade deve estar entre 1 e 200 alunos.');
      return;
    }
    if (schedules.length === 0) {
      setFormError('Informe pelo menos um dia e horário para a turma.');
      return;
    }
    const seen = new Set<string>();
    for (const schedule of schedules) {
      if (!schedule.startTime || !schedule.endTime) {
        setFormError('Preencha o horário inicial e final de todos os dias.');
        return;
      }
      if (schedule.startTime >= schedule.endTime) {
        setFormError('O horário final deve ser depois do horário inicial.');
        return;
      }
      const dedupeKey = `${schedule.dayOfWeek}-${schedule.startTime}`;
      if (seen.has(dedupeKey)) {
        setFormError('Há horários duplicados na mesma turma.');
        return;
      }
      seen.add(dedupeKey);
    }

    const payload: ClassPayload = {
      name: name.trim(),
      modalityId,
      instructorId: instructorId || null,
      capacity: parsedCapacity,
      room: room.trim() || null,
      notes: notes.trim() || null,
      isActive,
      schedules: schedules.map((schedule) => ({
        dayOfWeek: schedule.dayOfWeek,
        startTime: schedule.startTime,
        endTime: schedule.endTime,
      })),
    };
    mutation.mutate(payload);
  };

  const enrolledCount = classItem?.enrolledCount ?? 0;

  return (
    <Modal
      open={open}
      onOpenChange={(value) => {
        if (!mutation.isPending) onOpenChange(value);
      }}
      title={isEditing ? 'Editar turma' : 'Nova turma'}
      description={
        isEditing
          ? 'Atualize dados, capacidade e horários da turma. As matrículas ativas são preservadas.'
          : 'Defina os dados da turma e os dias e horários das aulas.'
      }
      size="lg"
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={mutation.isPending}>
            Cancelar
          </Button>
          <Button onClick={submit} loading={mutation.isPending}>
            {isEditing ? 'Salvar alterações' : 'Criar turma'}
          </Button>
        </>
      }
    >
      <form
        className="space-y-6"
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

        <section className="grid gap-4 sm:grid-cols-2">
          <Field label="Nome da turma" htmlFor="class-name" required className="sm:col-span-2">
            <Input
              id="class-name"
              value={name}
              onChange={(event) => setName(event.target.value)}
              placeholder="Ex.: Muay Thai Iniciante"
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Modalidade" htmlFor="class-modality" required>
            <Select id="class-modality" value={modalityId} onChange={(event) => setModalityId(event.target.value)} disabled={mutation.isPending}>
              <option value="">Selecione…</option>
              {modalities.map((modality) => (
                <option key={modality.id} value={modality.id}>
                  {modality.name}
                  {modality.isActive ? '' : ' (inativa)'}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Instrutor" htmlFor="class-instructor" optional>
            <Select id="class-instructor" value={instructorId} onChange={(event) => setInstructorId(event.target.value)} disabled={mutation.isPending}>
              <option value="">Sem instrutor definido</option>
              {instructors.map((instructor) => (
                <option key={instructor.id} value={instructor.id}>
                  {instructor.name}
                  {instructor.isActive ? '' : ' (inativo)'}
                </option>
              ))}
            </Select>
          </Field>
          <Field
            label="Capacidade (vagas)"
            htmlFor="class-capacity"
            required
            hint={isEditing && enrolledCount > 0 ? `${enrolledCount} aluno(s) já matriculado(s).` : 'Entre 1 e 200 vagas.'}
          >
            <Input
              id="class-capacity"
              type="number"
              min={1}
              max={200}
              value={capacity}
              onChange={(event) => setCapacity(event.target.value)}
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Sala / local" htmlFor="class-room" optional>
            <Input
              id="class-room"
              value={room}
              onChange={(event) => setRoom(event.target.value)}
              placeholder="Ex.: Tatame 1, Sala de musculação"
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Observações" htmlFor="class-notes" optional className="sm:col-span-2">
            <Textarea
              id="class-notes"
              value={notes}
              onChange={(event) => setNotes(event.target.value)}
              placeholder="Informações sobre a turma, materiais necessários, etc."
              className="min-h-20"
              disabled={mutation.isPending}
            />
          </Field>
          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3 sm:col-span-2">
            <Switch
              id="class-active"
              checked={isActive}
              onCheckedChange={setIsActive}
              disabled={mutation.isPending}
              label="Turma ativa"
              description="Turmas inativas não aparecem no dashboard e não aceitam novas matrículas."
            />
          </div>
        </section>

        <section className="space-y-3 border-t border-cream-200 pt-5">
          <div className="flex items-start justify-between gap-3">
            <div>
              <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Dias e horários</h3>
              <p className="mt-1 text-xs leading-relaxed text-ink-400">Informe até 14 horários por turma.</p>
            </div>
            <Button
              variant="soft"
              size="sm"
              icon={Plus}
              disabled={schedules.length >= 14 || mutation.isPending}
              onClick={() => setSchedules((current) => [...current, { ...DEFAULT_SCHEDULE }])}
            >
              Adicionar horário
            </Button>
          </div>

          <div className="space-y-2.5">
            {schedules.map((schedule, index) => (
              <div key={index} className="grid grid-cols-2 items-end gap-2.5 rounded-xl border border-cream-200 bg-cream-50/60 p-3 sm:grid-cols-[1.5fr_1fr_1fr_auto]">
                <div className="col-span-2 sm:col-span-1">
                  <label htmlFor={`schedule-day-${index}`} className="mb-1 block text-[11px] font-semibold text-ink-500">
                    Dia da semana
                  </label>
                  <Select
                    id={`schedule-day-${index}`}
                    value={schedule.dayOfWeek}
                    onChange={(event) => updateSchedule(index, { dayOfWeek: Number(event.target.value) })}
                    disabled={mutation.isPending}
                  >
                    {DAY_OPTIONS.map((day) => (
                      <option key={day.value} value={day.value}>
                        {day.label}
                      </option>
                    ))}
                  </Select>
                </div>
                <div>
                  <label htmlFor={`schedule-start-${index}`} className="mb-1 block text-[11px] font-semibold text-ink-500">
                    Início
                  </label>
                  <Input
                    id={`schedule-start-${index}`}
                    type="time"
                    value={schedule.startTime}
                    onChange={(event) => updateSchedule(index, { startTime: event.target.value })}
                    disabled={mutation.isPending}
                  />
                </div>
                <div>
                  <label htmlFor={`schedule-end-${index}`} className="mb-1 block text-[11px] font-semibold text-ink-500">
                    Fim
                  </label>
                  <Input
                    id={`schedule-end-${index}`}
                    type="time"
                    value={schedule.endTime}
                    onChange={(event) => updateSchedule(index, { endTime: event.target.value })}
                    disabled={mutation.isPending}
                  />
                </div>
                <button
                  type="button"
                  aria-label="Remover horário"
                  title="Remover horário"
                  disabled={schedules.length <= 1 || mutation.isPending}
                  onClick={() => setSchedules((current) => current.filter((_, i) => i !== index))}
                  className="flex h-10 w-10 items-center justify-center rounded-xl border border-cream-300 bg-white text-ink-400 transition-colors hover:border-danger-500/30 hover:bg-danger-50 hover:text-danger-600 disabled:cursor-not-allowed disabled:opacity-40"
                >
                  <Trash2 className="h-4 w-4" />
                </button>
              </div>
            ))}
          </div>
        </section>

        <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
      </form>
    </Modal>
  );
}
