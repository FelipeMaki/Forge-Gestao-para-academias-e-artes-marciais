import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Check } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { ApiError, api } from '../lib/api';
import { cn, formatCurrency } from '../lib/format';
import type {
  Modality,
  Plan,
  StudentDetail,
  StudentPayload,
  StudentStatus,
} from '../lib/types';
import { Badge, Button, ErrorState, Field, Input, Modal, Select, Spinner, Switch, Textarea } from './ui';

interface StudentFormModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  studentId: string | null;
  presetStatus?: StudentStatus;
  onSaved?: (student: StudentDetail) => void;
}

export function StudentFormModal({ open, onOpenChange, studentId, presetStatus, onSaved }: StudentFormModalProps) {
  const queryClient = useQueryClient();
  const isEditing = studentId !== null;

  const modalitiesQuery = useQuery({
    queryKey: ['modalities'],
    queryFn: () => api<Modality[]>('/api/modalities'),
    enabled: open,
    staleTime: 60_000,
  });
  const plansQuery = useQuery({
    queryKey: ['plans'],
    queryFn: () => api<Plan[]>('/api/plans'),
    enabled: open,
    staleTime: 60_000,
  });
  const studentQuery = useQuery({
    queryKey: ['student', studentId],
    queryFn: () => api<StudentDetail>(`/api/students/${studentId}`),
    enabled: open && isEditing,
  });

  const [loadedKey, setLoadedKey] = useState<string | null>(null);
  const [fullName, setFullName] = useState('');
  const [phone, setPhone] = useState('');
  const [email, setEmail] = useState('');
  const [birthDate, setBirthDate] = useState('');
  const [status, setStatus] = useState<StudentStatus>('Active');
  const [whatsAppOptIn, setWhatsAppOptIn] = useState(true);
  const [planId, setPlanId] = useState('');
  const [dueDay, setDueDay] = useState('');
  const [planStartDate, setPlanStartDate] = useState('');
  const [address, setAddress] = useState('');
  const [guardianName, setGuardianName] = useState('');
  const [guardianPhone, setGuardianPhone] = useState('');
  const [notes, setNotes] = useState('');
  const [selectedModalities, setSelectedModalities] = useState<Record<string, string>>({});
  const [formError, setFormError] = useState<string | null>(null);

  const originalStatus = studentQuery.data?.status ?? 'Active';

  // Hydrate the form once the modal is open and, when editing, the student has loaded
  // (adjust state during render; the loaded key prevents clobbering user edits).
  const hydrationKey = open ? (isEditing ? (studentQuery.data ? `edit:${studentId}` : null) : 'new') : null;
  if (hydrationKey !== loadedKey) {
    setLoadedKey(hydrationKey);
    if (hydrationKey !== null) {
      if (isEditing) {
        const data = studentQuery.data;
        if (data) {
          setFullName(data.fullName);
          setPhone(data.phone);
          setEmail(data.email ?? '');
          setBirthDate(data.birthDate ?? '');
          setStatus(presetStatus ?? data.status);
          setWhatsAppOptIn(data.whatsAppOptIn);
          setPlanId(data.subscription?.planId ?? '');
          setDueDay(data.subscription ? String(data.subscription.dueDay) : '');
          setPlanStartDate(data.subscription?.startDate ?? '');
          setAddress(data.address ?? '');
          setGuardianName(data.guardianName ?? '');
          setGuardianPhone(data.guardianPhone ?? '');
          setNotes(data.notes ?? '');
          setSelectedModalities(Object.fromEntries(data.modalities.map((item) => [item.modalityId, item.graduation ?? ''])));
        }
      } else {
        setFullName('');
        setPhone('');
        setEmail('');
        setBirthDate('');
        setStatus(presetStatus ?? 'Active');
        setWhatsAppOptIn(true);
        setPlanId('');
        setDueDay('');
        setPlanStartDate('');
        setAddress('');
        setGuardianName('');
        setGuardianPhone('');
        setNotes('');
        setSelectedModalities({});
      }
      setFormError(null);
    }
  }

  const mutation = useMutation({
    mutationFn: (payload: StudentPayload) =>
      isEditing
        ? api<StudentDetail>(`/api/students/${studentId}`, { method: 'PUT', body: payload })
        : api<StudentDetail>('/api/students', { method: 'POST', body: payload }),
    onSuccess: (student) => {
      toast.success(isEditing ? 'Aluno atualizado com sucesso.' : 'Aluno cadastrado com sucesso.');
      void queryClient.invalidateQueries({ queryKey: ['students'] });
      void queryClient.invalidateQueries({ queryKey: ['student', student.id] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['classes'] });
      onSaved?.(student);
      onOpenChange(false);
    },
    onError: (error) => {
      const detail = error instanceof ApiError && error.errors ? Object.values(error.errors).flat().join(' ') : '';
      const message = error instanceof Error ? error.message : 'Não foi possível salvar o aluno.';
      setFormError(detail ? `${message} ${detail}` : message);
    },
  });

  const modalities = modalitiesQuery.data ?? [];
  const plans = plansQuery.data ?? [];
  const planOptions = plans.filter((plan) => plan.isActive || plan.id === planId);
  const loadingStudent = isEditing && studentQuery.isLoading;

  const toggleModality = (modalityId: string) => {
    setSelectedModalities((current) => {
      if (modalityId in current) {
        const next = { ...current };
        delete next[modalityId];
        return next;
      }
      return { ...current, [modalityId]: '' };
    });
  };

  const submit = () => {
    setFormError(null);
    if (fullName.trim().length < 3) {
      setFormError('Informe o nome completo do aluno.');
      return;
    }
    if (phone.trim().length < 10) {
      setFormError('Informe um telefone brasileiro válido com DDD.');
      return;
    }
    if (email.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email.trim())) {
      setFormError('Informe um e-mail válido ou deixe em branco.');
      return;
    }
    let parsedDueDay: number | null = null;
    if (planId && dueDay.trim() !== '') {
      parsedDueDay = Number(dueDay);
      if (!Number.isInteger(parsedDueDay) || parsedDueDay < 1 || parsedDueDay > 31) {
        setFormError('O dia de vencimento deve ser um número entre 1 e 31.');
        return;
      }
    }

    const payload: StudentPayload = {
      fullName: fullName.trim(),
      birthDate: birthDate || null,
      phone: phone.trim(),
      email: email.trim() || null,
      address: address.trim() || null,
      guardianName: guardianName.trim() || null,
      guardianPhone: guardianPhone.trim() || null,
      notes: notes.trim() || null,
      whatsAppOptIn,
      status,
      planId: planId || null,
      dueDay: parsedDueDay,
      planStartDate: planId && planStartDate ? planStartDate : null,
      modalities: Object.entries(selectedModalities).map(([modalityId, graduation]) => ({
        modalityId,
        graduation: graduation.trim() || null,
      })),
    };

    mutation.mutate(payload);
  };

  const willDeactivate = isEditing && originalStatus === 'Active' && status === 'Inactive';

  return (
    <Modal
      open={open}
      onOpenChange={(value) => {
        if (!mutation.isPending) onOpenChange(value);
      }}
      title={isEditing ? 'Editar aluno' : 'Novo aluno'}
      description={
        isEditing
          ? 'Atualize os dados cadastrais, o plano e as modalidades do aluno.'
          : 'Preencha os dados para cadastrar um novo aluno na academia.'
      }
      size="lg"
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={mutation.isPending}>
            Cancelar
          </Button>
          <Button onClick={submit} loading={mutation.isPending} disabled={loadingStudent}>
            {isEditing ? 'Salvar alterações' : 'Cadastrar aluno'}
          </Button>
        </>
      }
    >
      {loadingStudent ? (
        <div className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
          <Spinner /> Carregando dados do aluno…
        </div>
      ) : isEditing && studentQuery.isError ? (
        <ErrorState message={(studentQuery.error as Error).message} onRetry={() => void studentQuery.refetch()} />
      ) : (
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

          <section className="space-y-4">
            <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Dados pessoais</h3>
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Nome completo" htmlFor="student-name" required className="sm:col-span-2">
                <Input
                  id="student-name"
                  value={fullName}
                  onChange={(event) => setFullName(event.target.value)}
                  placeholder="Ex.: Ana Clara Souza"
                  autoComplete="off"
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="Telefone / WhatsApp" htmlFor="student-phone" required hint="Informe DDD + número. Ex.: (11) 98765-0101">
                <Input
                  id="student-phone"
                  value={phone}
                  onChange={(event) => setPhone(event.target.value)}
                  placeholder="(11) 98765-0101"
                  inputMode="tel"
                  autoComplete="off"
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="E-mail" htmlFor="student-email" optional>
                <Input
                  id="student-email"
                  type="email"
                  value={email}
                  onChange={(event) => setEmail(event.target.value)}
                  placeholder="aluno@email.com"
                  autoComplete="off"
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="Data de nascimento" htmlFor="student-birth" optional>
                <Input
                  id="student-birth"
                  type="date"
                  value={birthDate}
                  onChange={(event) => setBirthDate(event.target.value)}
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="Status" htmlFor="student-status" required>
                <Select id="student-status" value={status} onChange={(event) => setStatus(event.target.value as StudentStatus)} disabled={mutation.isPending}>
                  <option value="Active">Ativo</option>
                  <option value="Inactive">Inativo</option>
                </Select>
              </Field>
              <Field label="Endereço" htmlFor="student-address" optional className="sm:col-span-2">
                <Input
                  id="student-address"
                  value={address}
                  onChange={(event) => setAddress(event.target.value)}
                  placeholder="Rua, número, bairro, cidade"
                  autoComplete="off"
                  disabled={mutation.isPending}
                />
              </Field>
            </div>

            {willDeactivate ? (
              <div className="flex items-start gap-2.5 rounded-xl border border-warn-600/20 bg-warn-50 px-3.5 py-2.5 text-xs leading-relaxed text-warn-700">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                Ao inativar o aluno, o plano ativo, as matrículas em turmas e os lembretes pendentes serão cancelados automaticamente.
              </div>
            ) : null}

            {isEditing && originalStatus === 'Inactive' && status === 'Active' ? (
              <div className="rounded-xl border border-success-500/20 bg-success-50 px-3.5 py-2.5 text-xs leading-relaxed text-success-700">
                O aluno voltará a ficar ativo. As matrículas em turmas precisam ser refeitas manualmente, se necessário.
              </div>
            ) : null}
          </section>

          <section className="space-y-4 border-t border-cream-200 pt-5">
            <div>
              <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Plano e mensalidade</h3>
              <p className="mt-1 text-xs leading-relaxed text-ink-400">
                O plano define o valor e o dia de vencimento usados na geração das mensalidades.
              </p>
            </div>
            <div className="grid gap-4 sm:grid-cols-3">
              <Field label="Plano" htmlFor="student-plan" className="sm:col-span-3 sm:max-w-md">
                <Select id="student-plan" value={planId} onChange={(event) => setPlanId(event.target.value)} disabled={mutation.isPending}>
                  <option value="">Sem plano</option>
                  {planOptions.map((plan) => (
                    <option key={plan.id} value={plan.id}>
                      {plan.name} — {formatCurrency(plan.monthlyPrice)}/mês{plan.isActive ? '' : ' (inativo)'}
                    </option>
                  ))}
                </Select>
              </Field>
              {planId ? (
                <>
                  <Field label="Dia de vencimento" htmlFor="student-due-day" hint="Deixe em branco para usar o padrão da academia.">
                    <Input
                      id="student-due-day"
                      type="number"
                      min={1}
                      max={31}
                      value={dueDay}
                      onChange={(event) => setDueDay(event.target.value)}
                      placeholder="Padrão da academia"
                      disabled={mutation.isPending}
                    />
                  </Field>
                  <Field label="Início do plano" htmlFor="student-plan-start" optional>
                    <Input
                      id="student-plan-start"
                      type="date"
                      value={planStartDate}
                      onChange={(event) => setPlanStartDate(event.target.value)}
                      disabled={mutation.isPending}
                    />
                  </Field>
                </>
              ) : (
                <p className="text-xs leading-relaxed text-ink-400 sm:col-span-3">
                  Sem plano, o aluno não entra na geração automática de mensalidades.
                </p>
              )}
            </div>
          </section>

          <section className="space-y-3 border-t border-cream-200 pt-5">
            <div>
              <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Modalidades</h3>
              <p className="mt-1 text-xs leading-relaxed text-ink-400">
                Selecione as modalidades praticadas e, se quiser, registre a graduação atual.
              </p>
            </div>
            {modalitiesQuery.isLoading ? (
              <div className="flex items-center gap-2 py-3 text-sm text-ink-400">
                <Spinner className="h-4 w-4" /> Carregando modalidades…
              </div>
            ) : modalities.length === 0 ? (
              <p className="rounded-xl border border-dashed border-cream-300 px-4 py-3 text-xs text-ink-400">
                Nenhuma modalidade cadastrada. Um administrador pode criar modalidades em Configurações.
              </p>
            ) : (
              <div className="grid gap-2.5 sm:grid-cols-2">
                {modalities.map((modality) => {
                  const selected = modality.id in selectedModalities;
                  return (
                    <div
                      key={modality.id}
                      className={cn(
                        'rounded-xl border p-3 transition-colors',
                        selected ? 'border-flame-500/50 bg-flame-50/60' : 'border-cream-200 bg-white hover:border-cream-300',
                      )}
                    >
                      <button
                        type="button"
                        onClick={() => toggleModality(modality.id)}
                        aria-pressed={selected}
                        className="flex w-full items-center justify-between gap-2 text-left"
                      >
                        <span className="flex min-w-0 items-center gap-2 text-sm font-semibold text-ink-800">
                          <span className="h-2.5 w-2.5 shrink-0 rounded-full" style={{ backgroundColor: modality.color }} />
                          <span className="truncate">{modality.name}</span>
                          {!modality.isActive ? <Badge tone="neutral">Inativa</Badge> : null}
                        </span>
                        <span
                          className={cn(
                            'flex h-5 w-5 shrink-0 items-center justify-center rounded-md border transition-colors',
                            selected ? 'border-flame-600 bg-flame-600 text-white' : 'border-cream-300 bg-white text-transparent',
                          )}
                        >
                          <Check className="h-3.5 w-3.5" strokeWidth={3} />
                        </span>
                      </button>
                      {selected ? (
                        <Input
                          className="mt-2.5 h-9 text-[13px]"
                          value={selectedModalities[modality.id] ?? ''}
                          onChange={(event) => setSelectedModalities((current) => ({ ...current, [modality.id]: event.target.value }))}
                          placeholder="Graduação / faixa (ex.: Faixa Azul)"
                          aria-label={`Graduação em ${modality.name}`}
                          disabled={mutation.isPending}
                        />
                      ) : null}
                    </div>
                  );
                })}
              </div>
            )}
          </section>

          <section className="space-y-4 border-t border-cream-200 pt-5">
            <h3 className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">Comunicação e observações</h3>
            <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
              <Switch
                id="student-whatsapp"
                checked={whatsAppOptIn}
                onCheckedChange={setWhatsAppOptIn}
                disabled={mutation.isPending}
                label="Aceita receber lembretes de mensalidade pelo WhatsApp"
                description="O aluno pode cancelar o recebimento a qualquer momento respondendo SAIR ou PARAR à mensagem."
              />
            </div>
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Responsável (menor de idade)" htmlFor="student-guardian" optional>
                <Input
                  id="student-guardian"
                  value={guardianName}
                  onChange={(event) => setGuardianName(event.target.value)}
                  placeholder="Nome do responsável"
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="Telefone do responsável" htmlFor="student-guardian-phone" optional>
                <Input
                  id="student-guardian-phone"
                  value={guardianPhone}
                  onChange={(event) => setGuardianPhone(event.target.value)}
                  placeholder="(11) 98765-0101"
                  inputMode="tel"
                  disabled={mutation.isPending}
                />
              </Field>
              <Field label="Observações" htmlFor="student-notes" optional className="sm:col-span-2">
                <Textarea
                  id="student-notes"
                  value={notes}
                  onChange={(event) => setNotes(event.target.value)}
                  placeholder="Lesões, restrições, objetivos, informações importantes…"
                  disabled={mutation.isPending}
                />
              </Field>
            </div>
          </section>

          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      )}
    </Modal>
  );
}
