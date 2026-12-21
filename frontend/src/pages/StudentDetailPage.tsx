import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ArrowLeft,
  Cake,
  CalendarDays,
  CreditCard,
  GraduationCap,
  Mail,
  MapPin,
  MessageCircle,
  Pencil,
  Phone,
  Power,
  ReceiptText,
  ShieldCheck,
  UserCheck,
  Users,
} from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { toast } from 'sonner';
import { StudentFormModal } from '../components/StudentFormModal';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  ConfirmDialog,
  EmptyState,
  ErrorState,
  PageLoader,
} from '../components/ui';
import { api, toQuery } from '../lib/api';
import {
  formatCurrency,
  formatDate,
  formatDateTime,
  formatPhone,
  formatReferenceMonth,
  initials,
} from '../lib/format';
import { invoiceStatusLabel, invoiceStatusTone, studentStatusLabel, studentStatusTone } from '../lib/status';
import type { InvoiceListItem, Paged, StudentDetail } from '../lib/types';

function InfoRow({ icon: Icon, label, children }: { icon: typeof Phone; label: string; children: ReactNode }) {
  return (
    <div className="flex items-start gap-3 px-5 py-3.5">
      <span className="mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-cream-100 text-ink-500">
        <Icon className="h-4 w-4" />
      </span>
      <div className="min-w-0">
        <p className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">{label}</p>
        <div className="mt-0.5 text-sm font-medium text-ink-800">{children}</div>
      </div>
    </div>
  );
}

export function StudentDetailPage() {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [editOpen, setEditOpen] = useState(false);
  const [presetStatus, setPresetStatus] = useState<'Active' | undefined>(undefined);
  const [deactivateOpen, setDeactivateOpen] = useState(false);

  const studentQuery = useQuery({
    queryKey: ['student', id],
    queryFn: () => api<StudentDetail>(`/api/students/${id}`),
    enabled: Boolean(id),
  });

  const invoicesQuery = useQuery({
    queryKey: ['student-invoices', id],
    queryFn: () => api<Paged<InvoiceListItem>>(`/api/invoices${toQuery({ studentId: id, page: 1, pageSize: 5 })}`),
    enabled: Boolean(id),
  });

  const deactivateMutation = useMutation({
    mutationFn: () => api<void>(`/api/students/${id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.success('Aluno inativado. Plano, matrículas e lembretes pendentes foram cancelados.');
      void queryClient.invalidateQueries({ queryKey: ['student', id] });
      void queryClient.invalidateQueries({ queryKey: ['students'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['classes'] });
      setDeactivateOpen(false);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  if (studentQuery.isLoading) return <PageLoader label="Carregando aluno…" />;
  if (studentQuery.isError) {
    return (
      <div className="mx-auto max-w-xl">
        <ErrorState message={(studentQuery.error as Error).message} onRetry={() => void studentQuery.refetch()} />
        <div className="mt-4 text-center">
          <Button variant="secondary" icon={ArrowLeft} onClick={() => navigate('/alunos')}>
            Voltar para alunos
          </Button>
        </div>
      </div>
    );
  }

  const student = studentQuery.data;
  if (!student) return null;
  const invoices = invoicesQuery.data?.items ?? [];

  const openEdit = (preset?: 'Active') => {
    setPresetStatus(preset);
    setEditOpen(true);
  };

  return (
    <div className="animate-fade-in">
      <Link
        to="/alunos"
        className="mb-5 inline-flex items-center gap-1.5 text-[13px] font-semibold text-ink-500 transition-colors hover:text-flame-700"
      >
        <ArrowLeft className="h-4 w-4" /> Voltar para alunos
      </Link>

      <div className="mb-6 flex flex-col gap-5 sm:flex-row sm:items-start sm:justify-between">
        <div className="flex items-start gap-4">
          <span className="flex h-16 w-16 shrink-0 items-center justify-center rounded-2xl bg-ink-900 font-display text-2xl font-bold text-cream-50">
            {initials(student.fullName)}
          </span>
          <div className="min-w-0">
            <p className="text-[11px] font-bold uppercase tracking-[0.22em] text-flame-600">Ficha do aluno</p>
            <h1 className="mt-1 font-display text-4xl font-bold uppercase leading-none tracking-[0.01em] text-ink-900 sm:text-[40px]">
              {student.fullName}
            </h1>
            <div className="mt-2.5 flex flex-wrap items-center gap-2">
              <Badge tone={studentStatusTone(student.status)} dot>
                {studentStatusLabel(student.status)}
              </Badge>
              {student.whatsAppOptIn ? (
                <Badge tone="success">WhatsApp autorizado</Badge>
              ) : (
                <Badge tone="neutral">Sem opt-in no WhatsApp</Badge>
              )}
              <span className="text-xs text-ink-400">Aluno desde {formatDate(student.createdAt)}</span>
            </div>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button variant="secondary" icon={Pencil} onClick={() => openEdit()}>
            Editar
          </Button>
          {student.status === 'Active' ? (
            <Button variant="dangerOutline" icon={Power} onClick={() => setDeactivateOpen(true)}>
              Inativar
            </Button>
          ) : (
            <Button variant="secondary" icon={UserCheck} onClick={() => openEdit('Active')}>
              Reativar aluno
            </Button>
          )}
          <Link to={`/mensalidades${toQuery({ studentId: student.id })}`}>
            <Button variant="dark" icon={ReceiptText}>
              Mensalidades
            </Button>
          </Link>
        </div>
      </div>

      <div className="grid gap-6 xl:grid-cols-[1.55fr_1fr]">
        <div className="space-y-6">
          <Card>
            <CardHeader title="Dados cadastrais" icon={Users} description="Informações de contato e observações importantes." />
            <div className="grid divide-y divide-cream-200 sm:grid-cols-2 sm:divide-y-0">
              <div className="divide-y divide-cream-200 sm:border-r sm:border-cream-200">
                <InfoRow icon={Phone} label="Telefone / WhatsApp">
                  {formatPhone(student.phone)}
                </InfoRow>
                <InfoRow icon={Mail} label="E-mail">
                  {student.email ?? <span className="text-ink-400">Não informado</span>}
                </InfoRow>
                <InfoRow icon={Cake} label="Data de nascimento">
                  {student.birthDate ? formatDate(student.birthDate) : <span className="text-ink-400">Não informada</span>}
                </InfoRow>
                <InfoRow icon={MapPin} label="Endereço">
                  {student.address ?? <span className="text-ink-400">Não informado</span>}
                </InfoRow>
              </div>
              <div className="divide-y divide-cream-200">
                <InfoRow icon={Users} label="Responsável">
                  {student.guardianName ? (
                    <>
                      {student.guardianName}
                      {student.guardianPhone ? (
                        <span className="block text-xs font-normal text-ink-400">{formatPhone(student.guardianPhone)}</span>
                      ) : null}
                    </>
                  ) : (
                    <span className="text-ink-400">Não informado</span>
                  )}
                </InfoRow>
                <InfoRow icon={MessageCircle} label="Observações">
                  {student.notes ? (
                    <span className="whitespace-pre-line text-[13px] font-normal leading-relaxed text-ink-600">{student.notes}</span>
                  ) : (
                    <span className="text-ink-400">Nenhuma observação</span>
                  )}
                </InfoRow>
                <InfoRow icon={CalendarDays} label="Última atualização">
                  {formatDateTime(student.updatedAt)}
                </InfoRow>
              </div>
            </div>
          </Card>

          <Card>
            <CardHeader
              title="Mensalidades recentes"
              icon={ReceiptText}
              description="Últimas cobranças geradas para este aluno."
              action={
                <Link
                  to={`/mensalidades${toQuery({ studentId: student.id })}`}
                  className="text-xs font-semibold text-flame-700 hover:text-flame-800"
                >
                  Ver todas →
                </Link>
              }
            />
            {invoicesQuery.isLoading ? (
              <div className="px-5 py-8 text-center text-sm text-ink-400">Carregando mensalidades…</div>
            ) : invoices.length === 0 ? (
              <EmptyState
                icon={ReceiptText}
                title="Nenhuma mensalidade"
                description="As mensalidades aparecem aqui após a geração mensal ou cobranças individuais."
              />
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead>
                    <tr className="border-b border-cream-200 bg-cream-50/70 text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">
                      <th className="px-5 py-2.5">Referência</th>
                      <th className="px-4 py-2.5">Vencimento</th>
                      <th className="px-4 py-2.5">Valor</th>
                      <th className="px-4 py-2.5">Status</th>
                      <th className="px-5 py-2.5 text-right">Ação</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-cream-200">
                    {invoices.map((invoice) => (
                      <tr key={invoice.id} className="hover:bg-cream-50/70">
                        <td className="px-5 py-3 font-semibold text-ink-800">{formatReferenceMonth(invoice.referenceMonth)}</td>
                        <td className="px-4 py-3 text-[13px] text-ink-600">{formatDate(invoice.dueDate)}</td>
                        <td className="px-4 py-3 text-[13px] font-semibold text-ink-900">{formatCurrency(invoice.amount)}</td>
                        <td className="px-4 py-3">
                          <Badge tone={invoiceStatusTone(invoice.status)} dot>
                            {invoiceStatusLabel(invoice.status)}
                          </Badge>
                        </td>
                        <td className="px-5 py-3 text-right">
                          <Link
                            to={`/mensalidades${toQuery({ invoice: invoice.id })}`}
                            className="text-xs font-semibold text-flame-700 hover:text-flame-800"
                          >
                            Abrir
                          </Link>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>

          <Card>
            <CardHeader title="Turmas matriculadas" icon={CalendarDays} description="Turmas ativas das quais o aluno participa." />
            {student.classes.length === 0 ? (
              <EmptyState
                icon={CalendarDays}
                title="Nenhuma turma ativa"
                description="Matricule o aluno em turmas pela página de Turmas."
                action={
                  <Link to="/turmas">
                    <Button variant="secondary" size="sm">
                      Ir para Turmas
                    </Button>
                  </Link>
                }
              />
            ) : (
              <ul className="divide-y divide-cream-200">
                {student.classes.map((item) => (
                  <li key={item.classGroupId} className="flex items-center gap-3 px-5 py-3.5">
                    <span className="h-9 w-1.5 shrink-0 rounded-full" style={{ backgroundColor: item.color }} />
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-sm font-semibold text-ink-900">{item.className}</p>
                      <p className="text-xs text-ink-400">
                        {item.modalityName} · matriculado em {formatDate(item.enrolledAt)}
                      </p>
                    </div>
                    <Link
                      to="/turmas"
                      className="shrink-0 text-xs font-semibold text-flame-700 hover:text-flame-800"
                    >
                      Ver turma
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>

        <div className="space-y-6">
          <Card className="overflow-hidden">
            <div className="relative bg-ink-900 bg-grid-dark px-5 py-5 text-cream-50">
              <div aria-hidden className="pointer-events-none absolute -right-8 -top-12 h-36 w-36 rounded-full bg-flame-500/25 blur-2xl" />
              <div className="relative flex items-center justify-between gap-3">
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-cream-400">Plano atual</p>
                <CreditCard className="h-5 w-5 text-flame-400" />
              </div>
              {student.subscription ? (
                <>
                  <p className="relative mt-2 font-display text-3xl font-bold leading-tight tracking-wide">{student.subscription.planName}</p>
                  <p className="relative mt-1 font-display text-4xl font-bold leading-none text-cream-50">
                    {formatCurrency(student.subscription.monthlyPrice)}
                    <span className="ml-1 font-sans text-xs font-medium text-cream-400">/mês</span>
                  </p>
                </>
              ) : (
                <p className="relative mt-2 text-sm text-cream-300">Nenhum plano ativo vinculado a este aluno.</p>
              )}
            </div>
            {student.subscription ? (
              <dl className="grid grid-cols-2 gap-px bg-cream-200 text-sm">
                <div className="bg-white px-5 py-3.5">
                  <dt className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">Vencimento</dt>
                  <dd className="mt-0.5 font-semibold text-ink-900">Todo dia {student.subscription.dueDay}</dd>
                </div>
                <div className="bg-white px-5 py-3.5">
                  <dt className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">Início</dt>
                  <dd className="mt-0.5 font-semibold text-ink-900">{formatDate(student.subscription.startDate)}</dd>
                </div>
              </dl>
            ) : null}
          </Card>

          <Card>
            <CardHeader title="Modalidades" icon={GraduationCap} description="Faixas e graduações registradas." />
            {student.modalities.length === 0 ? (
              <EmptyState icon={GraduationCap} title="Sem modalidades" description="Edite o aluno para vincular modalidades." />
            ) : (
              <ul className="divide-y divide-cream-200">
                {student.modalities.map((modality) => (
                  <li key={modality.modalityId} className="flex items-start gap-3 px-5 py-3.5">
                    <span className="mt-1 h-3 w-3 shrink-0 rounded-full ring-4 ring-cream-100" style={{ backgroundColor: modality.color }} />
                    <div className="min-w-0 flex-1">
                      <p className="text-sm font-semibold text-ink-900">{modality.name}</p>
                      <p className="mt-0.5 text-xs text-ink-500">
                        {modality.graduation ? (
                          <span className="font-medium text-ink-700">{modality.graduation}</span>
                        ) : (
                          <span className="text-ink-400">Graduação não informada</span>
                        )}
                        {' · '}desde {formatDate(modality.startedAt)}
                      </p>
                      {modality.promotedAt ? (
                        <p className="mt-0.5 text-xs text-ink-400">Última promoção em {formatDate(modality.promotedAt)}</p>
                      ) : null}
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card>
            <CardHeader title="WhatsApp" icon={MessageCircle} description="Consentimento para lembretes de mensalidade." />
            <div className="space-y-3 px-5 py-4 text-sm">
              <div className="flex items-center justify-between gap-3">
                <span className="text-ink-500">Situação</span>
                {student.whatsAppOptIn ? (
                  <Badge tone="success" dot>
                    Autorizado
                  </Badge>
                ) : (
                  <Badge tone="neutral" dot>
                    Sem autorização
                  </Badge>
                )}
              </div>
              {student.whatsAppOptInAt ? (
                <div className="flex items-center justify-between gap-3">
                  <span className="text-ink-500">Autorizado em</span>
                  <span className="text-[13px] font-medium text-ink-800">{formatDateTime(student.whatsAppOptInAt)}</span>
                </div>
              ) : null}
              {student.whatsAppOptOutAt ? (
                <div className="flex items-center justify-between gap-3">
                  <span className="text-ink-500">Descadastrado em</span>
                  <span className="text-[13px] font-medium text-ink-800">{formatDateTime(student.whatsAppOptOutAt)}</span>
                </div>
              ) : null}
              <p className="flex items-start gap-2 rounded-xl bg-cream-50 px-3 py-2.5 text-xs leading-relaxed text-ink-500">
                <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-ink-400" />
                Somente alunos ativos e com autorização recebem lembretes. Respostas como SAIR, PARAR ou CANCELAR removem a
                autorização automaticamente.
              </p>
            </div>
          </Card>
        </div>
      </div>

      <StudentFormModal
        open={editOpen}
        onOpenChange={(open) => {
          setEditOpen(open);
          if (!open) setPresetStatus(undefined);
        }}
        studentId={student.id}
        presetStatus={presetStatus}
      />

      <ConfirmDialog
        open={deactivateOpen}
        onOpenChange={(open) => {
          if (!deactivateMutation.isPending) setDeactivateOpen(open);
        }}
        title="Inativar aluno"
        description={`Inativar ${student.fullName}? O plano ativo, as matrículas em turmas e os lembretes de WhatsApp pendentes serão cancelados. O histórico financeiro é preservado.`}
        confirmLabel="Inativar aluno"
        loading={deactivateMutation.isPending}
        onConfirm={() => deactivateMutation.mutate()}
      />
    </div>
  );
}
