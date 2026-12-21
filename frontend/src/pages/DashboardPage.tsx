import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AlertTriangle,
  ArrowRight,
  CalendarDays,
  CheckCircle2,
  CircleDollarSign,
  Clock,
  MessageCircle,
  MessageSquareText,
  Plus,
  ReceiptText,
  TrendingUp,
  UserPlus,
  Users,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { toast } from 'sonner';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { useAuth } from '../auth/useAuth';
import { Badge, Button, Card, CardHeader, EmptyState, ErrorState, PageLoader, PageHeader } from '../components/ui';
import { api } from '../lib/api';
import {
  firstName,
  formatCompactCurrency,
  formatCurrency,
  formatDate,
  formatDateTime,
  formatPercent,
  formatReferenceMonth,
  ROLE_LABELS,
} from '../lib/format';
import { paymentMethodLabel } from '../lib/status';
import type { DashboardData, MessageResponse } from '../lib/types';

function greeting(): string {
  const hour = new Date().getHours();
  if (hour < 12) return 'Bom dia';
  if (hour < 18) return 'Boa tarde';
  return 'Boa noite';
}

function RevenueTooltip({ active, payload, label }: { active?: boolean; payload?: { value?: number }[]; label?: string }) {
  if (!active || !payload?.length) return null;
  return (
    <div className="rounded-xl border border-cream-200 bg-white px-3.5 py-2.5 shadow-lift">
      <p className="text-[11px] font-semibold uppercase tracking-wider text-ink-400">{formatReferenceMonth(String(label))}</p>
      <p className="mt-0.5 font-display text-xl font-bold text-ink-900">{formatCurrency(Number(payload[0]?.value ?? 0))}</p>
    </div>
  );
}

function KpiCard({
  label,
  value,
  hint,
  icon: Icon,
  tone = 'light',
  to,
}: {
  label: string;
  value: string;
  hint: string;
  icon: typeof Users;
  tone?: 'light' | 'dark' | 'danger';
  to?: string;
}) {
  const content = (
    <Card
      className={
        tone === 'dark'
          ? 'relative h-full overflow-hidden border-ink-900 bg-ink-900 bg-grid-dark text-cream-50'
          : tone === 'danger'
            ? 'h-full border-danger-500/20'
            : 'h-full transition-shadow hover:shadow-lift'
      }
    >
      {tone === 'dark' ? (
        <div aria-hidden className="pointer-events-none absolute -right-10 -top-16 h-44 w-44 rounded-full bg-flame-500/25 blur-2xl" />
      ) : null}
      <div className="relative p-5">
        <div className="flex items-start justify-between gap-3">
          <p className={`text-[11px] font-bold uppercase tracking-[0.18em] ${tone === 'dark' ? 'text-cream-400' : 'text-ink-400'}`}>{label}</p>
          <span
            className={`flex h-9 w-9 items-center justify-center rounded-xl ${
              tone === 'dark'
                ? 'bg-flame-500/20 text-flame-400'
                : tone === 'danger'
                  ? 'bg-danger-50 text-danger-600'
                  : 'bg-cream-100 text-ink-600'
            }`}
          >
            <Icon className="h-[18px] w-[18px]" />
          </span>
        </div>
        <p
          className={`mt-3 font-display text-[44px] font-bold leading-none tracking-tight ${
            tone === 'dark' ? 'text-cream-50' : tone === 'danger' ? 'text-danger-700' : 'text-ink-900'
          }`}
        >
          {value}
        </p>
        <p className={`mt-2 text-xs leading-relaxed ${tone === 'dark' ? 'text-cream-400' : 'text-ink-400'}`}>{hint}</p>
      </div>
    </Card>
  );

  if (to) {
    return (
      <Link to={to} className="block h-full rounded-2xl focus-visible:outline-none">
        {content}
      </Link>
    );
  }
  return content;
}

export function DashboardPage() {
  const { session } = useAuth();
  const queryClient = useQueryClient();
  const user = session?.user;
  const gymName = session?.gymName || 'Forge';

  const dashboard = useQuery({
    queryKey: ['dashboard'],
    queryFn: () => api<DashboardData>('/api/dashboard'),
  });

  const quickReminder = useMutation({
    mutationFn: (invoiceId: string) => api<MessageResponse>(`/api/invoices/${invoiceId}/whatsapp-reminder`, { method: 'POST' }),
    onSuccess: (result) => {
      toast.success(result.message || 'Lembrete colocado na fila de envio.');
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
    },
    onError: (error: Error) => toast.error(error.message),
  });

  if (dashboard.isLoading) return <PageLoader label="Carregando o dashboard…" />;
  if (dashboard.isError) {
    return <ErrorState message={(dashboard.error as Error).message} onRetry={() => void dashboard.refetch()} />;
  }
  const data = dashboard.data;
  if (!data) return null;

  const deliveryRate = data.whatsApp.remindersThisMonth ? formatPercent(data.whatsApp.deliveredThisMonth, data.whatsApp.remindersThisMonth) : '—';
  const maxEnrolled = Math.max(1, ...data.todaysClasses.map((item) => item.capacity));

  return (
    <div className="animate-fade-in">
      <PageHeader
        eyebrow={`${greeting()}, ${user ? firstName(user.fullName) : ''} · ${ROLE_LABELS[user?.role ?? 'Reception'] ?? ''}`}
        title="Dashboard"
        subtitle={`Visão geral de ${gymName} em ${formatDate(data.today, { weekday: 'long', day: '2-digit', month: 'long', year: 'numeric' })}.`}
        actions={
          <>
            <Link to="/mensalidades?status=overdue">
              <Button variant="secondary" icon={ReceiptText}>
                Mensalidades
              </Button>
            </Link>
            <Link to="/alunos?novo=1">
              <Button icon={UserPlus}>Novo aluno</Button>
            </Link>
          </>
        }
      />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <KpiCard
          label="Alunos ativos"
          value={String(data.activeStudents)}
          hint="Alunos com matrícula ativa na academia"
          icon={Users}
          to="/alunos?status=active"
        />
        <KpiCard
          label="Turmas ativas"
          value={String(data.activeClasses)}
          hint="Turmas em operação nesta semana"
          icon={CalendarDays}
          to="/turmas"
        />
        <KpiCard
          label="Recebido no mês"
          value={formatCurrency(data.receivedThisMonth)}
          hint="Pagamentos confirmados no mês atual"
          icon={CircleDollarSign}
          tone="dark"
          to="/mensalidades?status=paid"
        />
        <KpiCard
          label="Mensalidades vencidas"
          value={String(data.overdueCount)}
          hint={data.overdueCount > 0 ? `${formatCurrency(data.overdueAmount)} em atraso` : 'Nenhuma cobrança em atraso'}
          icon={AlertTriangle}
          tone={data.overdueCount > 0 ? 'danger' : 'light'}
          to="/mensalidades?status=overdue"
        />
      </div>

      <div className="mt-6 grid gap-6 xl:grid-cols-[1.55fr_1fr]">
        <div className="space-y-6">
          <Card>
            <CardHeader
              title="Recebimentos dos últimos 6 meses"
              description="Valores confirmados por mês de pagamento (presencial e online)."
              icon={TrendingUp}
              action={
                <span className="hidden items-center gap-1.5 text-xs font-medium text-ink-400 sm:inline-flex">
                  <span className="h-2.5 w-2.5 rounded-sm bg-flame-500" />
                  Recebido
                </span>
              }
            />
            <div className="h-[280px] px-2 py-5 sm:px-4">
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={data.monthlyRevenue} margin={{ top: 8, right: 12, left: 0, bottom: 0 }} barCategoryGap="28%">
                  <CartesianGrid vertical={false} stroke="#ece8df" strokeDasharray="4 4" />
                  <XAxis
                    dataKey="month"
                    tickFormatter={(value: string) => formatReferenceMonth(value)}
                    axisLine={false}
                    tickLine={false}
                    tick={{ fill: '#6b7280', fontSize: 12, fontWeight: 500 }}
                    dy={8}
                  />
                  <YAxis
                    tickFormatter={(value: number) => formatCompactCurrency(value)}
                    axisLine={false}
                    tickLine={false}
                    tick={{ fill: '#9ca3af', fontSize: 11 }}
                    width={72}
                  />
                  <Tooltip cursor={{ fill: 'rgba(242, 90, 28, 0.06)' }} content={<RevenueTooltip />} />
                  <Bar dataKey="received" fill="#f25a1c" radius={[7, 7, 0, 0]} maxBarSize={52} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </Card>

          <Card>
            <CardHeader
              title="Turmas de hoje"
              description="Aulas programadas para o dia de hoje e ocupação das vagas."
              icon={Clock}
              action={
                <Link to="/turmas" className="inline-flex items-center gap-1 text-xs font-semibold text-flame-700 hover:text-flame-800">
                  Ver turmas <ArrowRight className="h-3.5 w-3.5" />
                </Link>
              }
            />
            {data.todaysClasses.length === 0 ? (
              <EmptyState
                icon={CalendarDays}
                title="Nenhuma turma hoje"
                description="Não há aulas programadas para hoje. Aproveite para revisar o planejamento da semana."
              />
            ) : (
              <ul className="divide-y divide-cream-200">
                {data.todaysClasses.map((item) => (
                  <li key={`${item.classId}-${item.startTime}`} className="flex flex-col gap-3 px-5 py-4 sm:flex-row sm:items-center">
                    <div className="flex w-24 shrink-0 flex-col">
                      <span className="font-display text-2xl font-bold leading-none text-ink-900">{item.startTime}</span>
                      <span className="mt-1 text-[11px] font-medium text-ink-400">até {item.endTime}</span>
                    </div>
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="h-2.5 w-2.5 rounded-full" style={{ backgroundColor: item.color }} />
                        <p className="font-semibold text-ink-900">{item.name}</p>
                        <Badge tone="neutral">{item.modalityName}</Badge>
                      </div>
                      <p className="mt-1 text-xs text-ink-400">
                        {[item.instructorName ? `Prof. ${item.instructorName}` : null, item.room ? `Sala ${item.room}` : null].filter(Boolean).join(' · ') || 'Sem instrutor definido'}
                      </p>
                    </div>
                    <div className="w-full sm:w-40">
                      <div className="flex items-center justify-between text-[11.5px] font-semibold text-ink-500">
                        <span>
                          {item.enrolledCount}/{item.capacity} vagas
                        </span>
                        <span className="text-ink-400">{formatPercent(item.enrolledCount, item.capacity)}</span>
                      </div>
                      <div className="mt-1.5 h-1.5 overflow-hidden rounded-full bg-cream-200">
                        <div
                          className="h-full rounded-full bg-flame-500 transition-all"
                          style={{ width: `${Math.min(100, Math.round((item.enrolledCount / maxEnrolled) * 100))}%` }}
                        />
                      </div>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>

        <div className="space-y-6">
          <Card>
            <CardHeader
              title="Mensalidades em atraso"
              description="Priorize os alunos com vencimento mais antigo."
              icon={AlertTriangle}
              action={
                <Link to="/mensalidades?status=overdue" className="inline-flex items-center gap-1 text-xs font-semibold text-flame-700 hover:text-flame-800">
                  Ver todas <ArrowRight className="h-3.5 w-3.5" />
                </Link>
              }
            />
            {data.overdueInvoices.length === 0 ? (
              <EmptyState
                icon={CheckCircle2}
                title="Tudo em dia"
                description="Nenhuma mensalidade vencida no momento. Continue acompanhando as próximas cobranças."
              />
            ) : (
              <ul className="divide-y divide-cream-200">
                {data.overdueInvoices.map((invoice) => (
                  <li key={invoice.id} className="flex items-center gap-3 px-5 py-3.5">
                    <div className="min-w-0 flex-1">
                      <Link
                        to={`/mensalidades?invoice=${invoice.id}`}
                        className="block truncate text-sm font-semibold text-ink-900 hover:text-flame-700"
                      >
                        {invoice.studentName}
                      </Link>
                      <p className="mt-0.5 text-xs text-ink-400">
                        {formatReferenceMonth(invoice.referenceMonth)} · venceu em {formatDate(invoice.dueDate)} ·{' '}
                        <span className="font-semibold text-danger-600">{invoice.daysOverdue} {invoice.daysOverdue === 1 ? 'dia' : 'dias'} em atraso</span>
                      </p>
                    </div>
                    <div className="shrink-0 text-right">
                      <p className="text-sm font-bold text-ink-900">{formatCurrency(invoice.amount)}</p>
                    </div>
                    <button
                      type="button"
                      disabled={!invoice.whatsAppOptIn || quickReminder.isPending}
                      onClick={() => quickReminder.mutate(invoice.id)}
                      title={invoice.whatsAppOptIn ? 'Enviar lembrete pelo WhatsApp' : 'Aluno sem opt-in para WhatsApp'}
                      aria-label={`Cobrar ${invoice.studentName} pelo WhatsApp`}
                      className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-success-500/25 bg-success-50 text-success-700 transition-colors hover:bg-success-100 disabled:cursor-not-allowed disabled:border-cream-200 disabled:bg-cream-100 disabled:text-ink-300"
                    >
                      <MessageCircle className="h-4 w-4" />
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card>
            <CardHeader title="Últimos pagamentos" description="Confirmações mais recentes, presenciais e online." icon={CircleDollarSign} />
            {data.recentPayments.length === 0 ? (
              <EmptyState icon={CircleDollarSign} title="Nenhum pagamento ainda" description="Os pagamentos confirmados aparecerão aqui." />
            ) : (
              <ul className="divide-y divide-cream-200">
                {data.recentPayments.map((payment) => (
                  <li key={payment.id} className="flex items-center gap-3 px-5 py-3">
                    <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-success-50 text-success-700">
                      <CircleDollarSign className="h-4 w-4" />
                    </span>
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-sm font-semibold text-ink-900">{payment.studentName}</p>
                      <p className="text-xs text-ink-400">
                        {paymentMethodLabel(payment.method)} · {payment.source === 'Online' ? 'Online' : 'Presencial'} · {formatDateTime(payment.paidAt)}
                      </p>
                    </div>
                    <span className="shrink-0 text-sm font-bold text-success-700">+{formatCurrency(payment.amount)}</span>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card className="bg-ink-900 bg-grid-dark text-cream-50">
            <div className="flex items-start justify-between gap-3 px-5 pb-2 pt-5">
              <div>
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-cream-400">WhatsApp oficial</p>
                <h2 className="mt-1 font-display text-xl font-semibold tracking-wide text-cream-50">Lembretes do mês</h2>
              </div>
              <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-success-500/15 text-success-500">
                <MessageSquareText className="h-[18px] w-[18px]" />
              </span>
            </div>
            <div className="grid grid-cols-3 gap-3 px-5 pb-5 pt-3">
              <div>
                <p className="font-display text-3xl font-bold leading-none text-cream-50">{data.whatsApp.remindersThisMonth}</p>
                <p className="mt-1 text-[11px] leading-tight text-cream-400">enviados</p>
              </div>
              <div>
                <p className="font-display text-3xl font-bold leading-none text-cream-50">{data.whatsApp.deliveredThisMonth}</p>
                <p className="mt-1 text-[11px] leading-tight text-cream-400">entregues</p>
              </div>
              <div>
                <p className="font-display text-3xl font-bold leading-none text-flame-400">{deliveryRate}</p>
                <p className="mt-1 text-[11px] leading-tight text-cream-400">taxa de entrega</p>
              </div>
            </div>
            <div className="border-t border-white/[0.08] px-5 py-3.5 text-xs leading-relaxed text-cream-400">
              {user?.role === 'Admin' ? (
                <Link to="/configuracoes?secao=whatsapp" className="font-semibold text-flame-400 hover:text-flame-300">
                  Configurar integração do WhatsApp →
                </Link>
              ) : (
                'Lembretes automáticos enviados para mensalidades vencidas.'
              )}
            </div>
          </Card>
        </div>
      </div>

      {data.whatsApp.remindersThisMonth === 0 ? (
        <p className="mt-6 flex items-center gap-2 text-xs text-ink-400">
          <Plus className="h-3.5 w-3.5" />
          Dica: com a integração do WhatsApp configurada, os lembretes são enviados automaticamente conforme os dias de atraso definidos.
        </p>
      ) : null}
    </div>
  );
}
