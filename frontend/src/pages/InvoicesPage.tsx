import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AlertTriangle,
  CalendarPlus,
  CheckCircle2,
  CircleDollarSign,
  Clock,
  Eye,
  FilterX,
  MessageCircle,
  ReceiptText,
  Search,
  User,
  Wallet,
  X,
} from 'lucide-react';
import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { toast } from 'sonner';
import { GenerateInvoicesModal } from '../components/GenerateInvoicesModal';
import { InvoiceDetailModal } from '../components/InvoiceDetailModal';
import {
  Badge,
  Button,
  Card,
  EmptyState,
  ErrorState,
  Input,
  PageHeader,
  PageLoader,
  Pagination,
  Select,
} from '../components/ui';
import { api, toQuery } from '../lib/api';
import {
  formatCurrency,
  formatDate,
  formatPhone,
  formatReferenceMonth,
  initials,
} from '../lib/format';
import { useDebouncedValue } from '../lib/hooks';
import {
  invoiceStatusLabel,
  invoiceStatusTone,
  reminderStatusLabel,
  reminderStatusTone,
} from '../lib/status';
import type {
  InvoiceListItem,
  InvoiceSummary,
  MessageResponse,
  Paged,
  StudentDetail,
} from '../lib/types';

const PAGE_SIZE = 10;
const VALID_STATUSES = ['pending', 'overdue', 'paid', 'cancelled'];

type PaymentNotice = { tone: 'success' | 'warn'; title: string; text: string };

function noticeFromParam(param: string): PaymentNotice | null {
  switch (param) {
    case 'sucesso':
      return {
        tone: 'success',
        title: 'Pagamento concluído!',
        text: 'Assim que o Asaas confirmar o pagamento, a mensalidade será marcada como paga automaticamente. Use "Atualizar" nos detalhes para consultar o status.',
      };
    case 'cancelado':
      return {
        tone: 'warn',
        title: 'Pagamento cancelado',
        text: 'O checkout foi cancelado pelo aluno. O link de pagamento continua disponível até a data de expiração.',
      };
    case 'expirado':
      return {
        tone: 'warn',
        title: 'Link de pagamento expirado',
        text: 'Gere um novo link de pagamento nos detalhes da mensalidade e reenvie ao aluno.',
      };
    default:
      return null;
  }
}

export function InvoicesPage() {
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const invoiceParam = searchParams.get('invoice');
  const paymentParam = searchParams.get('pagamento');
  const studentIdParam = searchParams.get('studentId') ?? '';

  const [searchInput, setSearchInput] = useState('');
  const search = useDebouncedValue(searchInput.trim(), 350);
  const [status, setStatus] = useState(() => {
    const value = searchParams.get('status') ?? '';
    return VALID_STATUSES.includes(value) ? value : '';
  });
  const [month, setMonth] = useState('');
  const [page, setPage] = useState(1);
  const [generateOpen, setGenerateOpen] = useState(false);
  const [notice, setNotice] = useState<PaymentNotice | null>(() => (paymentParam ? noticeFromParam(paymentParam) : null));
  const [handledPaymentParam, setHandledPaymentParam] = useState<string | null>(null);

  // Return to page 1 whenever a filter changes (adjust state during render).
  const filterKey = `${search}|${status}|${month}|${studentIdParam}`;
  const [pageFilterKey, setPageFilterKey] = useState(filterKey);
  if (filterKey !== pageFilterKey) {
    setPageFilterKey(filterKey);
    if (page !== 1) setPage(1);
  }

  // Show the checkout-return notice whenever a new payment result arrives in the query string
  // (adjust state during render; the initial value is already handled by the useState initializer).
  if (paymentParam && paymentParam !== handledPaymentParam) {
    setHandledPaymentParam(paymentParam);
    setNotice(noticeFromParam(paymentParam));
  }

  // Payment return from Asaas hosted checkout: refresh data and clean the URL.
  useEffect(() => {
    if (!paymentParam) return;
    void queryClient.invalidateQueries({ queryKey: ['invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['invoice-summary'] });
    void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
    const next = new URLSearchParams(searchParams);
    next.delete('pagamento');
    setSearchParams(next, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [paymentParam]);

  const summaryQuery = useQuery({
    queryKey: ['invoice-summary'],
    queryFn: () => api<InvoiceSummary>('/api/invoices/summary'),
    enabled: !studentIdParam,
  });

  const studentQuery = useQuery({
    queryKey: ['student', studentIdParam],
    queryFn: () => api<StudentDetail>(`/api/students/${studentIdParam}`),
    enabled: Boolean(studentIdParam),
  });

  const invoicesQuery = useQuery({
    queryKey: ['invoices', { search, status, month, studentId: studentIdParam, page }],
    queryFn: () =>
      api<Paged<InvoiceListItem>>(
        `/api/invoices${toQuery({
          search: search || undefined,
          status: status || undefined,
          month: month || undefined,
          studentId: studentIdParam || undefined,
          page,
          pageSize: PAGE_SIZE,
        })}`,
      ),
    placeholderData: (previous) => previous,
  });

  const quickReminder = useMutation({
    mutationFn: (invoiceId: string) => api<MessageResponse>(`/api/invoices/${invoiceId}/whatsapp-reminder`, { method: 'POST' }),
    onSuccess: (result, invoiceId) => {
      toast.success(result.message || 'Lembrete colocado na fila de envio.');
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['invoice', invoiceId] });
      void queryClient.invalidateQueries({ queryKey: ['invoice-summary'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const openInvoice = (id: string) => {
    const next = new URLSearchParams(searchParams);
    next.set('invoice', id);
    setSearchParams(next);
  };

  const closeInvoice = (open: boolean) => {
    if (open) return;
    const next = new URLSearchParams(searchParams);
    next.delete('invoice');
    setSearchParams(next, { replace: true });
  };

  const clearStudentFilter = () => {
    const next = new URLSearchParams(searchParams);
    next.delete('studentId');
    setSearchParams(next, { replace: true });
  };

  const hasFilters = Boolean(search || status || month || studentIdParam);
  const clearFilters = () => {
    setSearchInput('');
    setStatus('');
    setMonth('');
    setPage(1);
    if (studentIdParam) clearStudentFilter();
  };

  const applySummaryFilter = (nextStatus: string) => {
    setStatus((current) => (current === nextStatus ? '' : nextStatus));
  };

  const data = invoicesQuery.data;
  const items = data?.items ?? [];
  const summary = summaryQuery.data;

  return (
    <div className="animate-fade-in">
      <PageHeader
        title="Mensalidades"
        subtitle="Gere cobranças mensais, registre pagamentos presenciais, compartilhe links Pix/cartão e acompanhe os lembretes de WhatsApp."
        eyebrow="Financeiro"
        actions={
          <Button icon={CalendarPlus} onClick={() => setGenerateOpen(true)}>
            Gerar mensalidades
          </Button>
        }
      />

      {notice ? (
        <div
          role="status"
          className={`mb-5 flex items-start gap-3 rounded-2xl border p-4 ${
            notice.tone === 'success' ? 'border-success-500/25 bg-success-50' : 'border-warn-600/25 bg-warn-50'
          }`}
        >
          <span
            className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-xl ${
              notice.tone === 'success' ? 'bg-success-100 text-success-700' : 'bg-warn-100 text-warn-700'
            }`}
          >
            {notice.tone === 'success' ? <CheckCircle2 className="h-5 w-5" /> : <AlertTriangle className="h-5 w-5" />}
          </span>
          <div className="min-w-0 flex-1">
            <p className={`text-sm font-semibold ${notice.tone === 'success' ? 'text-success-700' : 'text-warn-700'}`}>{notice.title}</p>
            <p className={`mt-0.5 text-[13px] leading-relaxed ${notice.tone === 'success' ? 'text-success-700/85' : 'text-warn-700/90'}`}>
              {notice.text}
            </p>
          </div>
          <button
            type="button"
            aria-label="Fechar aviso"
            onClick={() => setNotice(null)}
            className={`flex h-8 w-8 shrink-0 items-center justify-center rounded-lg transition-colors ${
              notice.tone === 'success' ? 'text-success-700 hover:bg-success-100' : 'text-warn-700 hover:bg-warn-100'
            }`}
          >
            <X className="h-4 w-4" />
          </button>
        </div>
      ) : null}

      {summary ? (
        <div className="mb-5 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <button type="button" onClick={() => applySummaryFilter('')} className="text-left">
            <Card className={`h-full p-5 transition-shadow hover:shadow-lift ${status === '' ? 'ring-2 ring-ink-900/10' : ''}`}>
              <div className="flex items-start justify-between gap-3">
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-ink-400">Em aberto</p>
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-cream-100 text-ink-600">
                  <ReceiptText className="h-[18px] w-[18px]" />
                </span>
              </div>
              <p className="mt-3 font-display text-[40px] font-bold leading-none text-ink-900">{summary.totalOpen}</p>
              <p className="mt-2 text-xs text-ink-400">mensalidades pendentes ou vencidas</p>
            </Card>
          </button>
          <button type="button" onClick={() => applySummaryFilter('overdue')} className="text-left">
            <Card
              className={`h-full p-5 transition-shadow hover:shadow-lift ${
                status === 'overdue' ? 'border-danger-500/50 ring-2 ring-danger-500/15' : 'border-danger-500/20'
              }`}
            >
              <div className="flex items-start justify-between gap-3">
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-danger-600">Vencidas</p>
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-danger-50 text-danger-600">
                  <AlertTriangle className="h-[18px] w-[18px]" />
                </span>
              </div>
              <p className="mt-3 font-display text-[40px] font-bold leading-none text-danger-700">{summary.overdueCount}</p>
              <p className="mt-2 text-xs text-ink-400">{formatCurrency(summary.overdueAmount)} em atraso</p>
            </Card>
          </button>
          <button type="button" onClick={() => applySummaryFilter('pending')} className="text-left">
            <Card
              className={`h-full p-5 transition-shadow hover:shadow-lift ${
                status === 'pending' ? 'border-warn-600/50 ring-2 ring-warn-600/15' : ''
              }`}
            >
              <div className="flex items-start justify-between gap-3">
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-ink-400">A vencer</p>
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-warn-50 text-warn-600">
                  <Clock className="h-[18px] w-[18px]" />
                </span>
              </div>
              <p className="mt-3 font-display text-[40px] font-bold leading-none text-ink-900">{summary.pendingCount}</p>
              <p className="mt-2 text-xs text-ink-400">{formatCurrency(summary.pendingAmount)} a receber</p>
            </Card>
          </button>
          <button type="button" onClick={() => applySummaryFilter('paid')} className="text-left">
            <Card
              className={`h-full p-5 transition-shadow hover:shadow-lift ${
                status === 'paid' ? 'border-success-500/50 ring-2 ring-success-500/15' : ''
              }`}
            >
              <div className="flex items-start justify-between gap-3">
                <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-ink-400">Recebidas no mês</p>
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-success-50 text-success-700">
                  <CircleDollarSign className="h-[18px] w-[18px]" />
                </span>
              </div>
              <p className="mt-3 font-display text-[40px] font-bold leading-none text-success-700">{summary.paidThisMonthCount}</p>
              <p className="mt-2 text-xs text-ink-400">{formatCurrency(summary.paidThisMonthAmount)} confirmados</p>
            </Card>
          </button>
        </div>
      ) : null}

      {studentIdParam ? (
        <div className="mb-4 flex items-center gap-2">
          <span className="inline-flex items-center gap-2 rounded-full border border-ink-800 bg-ink-900 py-1 pl-3 pr-1.5 text-xs font-semibold text-cream-50">
            <User className="h-3.5 w-3.5 text-flame-400" />
            {studentQuery.data ? `Aluno: ${studentQuery.data.fullName}` : 'Filtrando por aluno'}
            <button
              type="button"
              onClick={clearStudentFilter}
              aria-label="Remover filtro de aluno"
              className="flex h-5 w-5 items-center justify-center rounded-full text-cream-300 transition-colors hover:bg-white/15 hover:text-white"
            >
              <X className="h-3 w-3" />
            </button>
          </span>
        </div>
      ) : null}

      <Card className="mb-5 p-4">
        <div className="grid gap-3 md:grid-cols-[1fr_200px_200px_auto] md:items-end">
          <div>
            <label htmlFor="invoices-search" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Buscar aluno
            </label>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-ink-400" />
              <Input
                id="invoices-search"
                value={searchInput}
                onChange={(event) => setSearchInput(event.target.value)}
                placeholder="Nome ou telefone do aluno…"
                className="pl-10"
              />
            </div>
          </div>
          <div>
            <label htmlFor="invoices-status" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Status
            </label>
            <Select id="invoices-status" value={status} onChange={(event) => setStatus(event.target.value)}>
              <option value="">Todos os status</option>
              <option value="overdue">Vencidas</option>
              <option value="pending">Pendentes (a vencer)</option>
              <option value="paid">Pagas</option>
              <option value="cancelled">Canceladas</option>
            </Select>
          </div>
          <div>
            <label htmlFor="invoices-month" className="mb-1.5 block text-[13px] font-semibold text-ink-700">
              Mês de referência
            </label>
            <Input id="invoices-month" type="month" value={month} onChange={(event) => setMonth(event.target.value)} />
          </div>
          <Button variant="ghost" icon={FilterX} onClick={clearFilters} disabled={!hasFilters}>
            Limpar
          </Button>
        </div>
      </Card>

      {invoicesQuery.isLoading ? (
        <PageLoader label="Carregando mensalidades…" />
      ) : invoicesQuery.isError ? (
        <ErrorState message={(invoicesQuery.error as Error).message} onRetry={() => void invoicesQuery.refetch()} />
      ) : items.length === 0 ? (
        <Card>
          <EmptyState
            icon={ReceiptText}
            title={hasFilters ? 'Nenhuma mensalidade encontrada' : 'Nenhuma mensalidade gerada'}
            description={
              hasFilters
                ? 'Ajuste os filtros ou limpe a seleção para visualizar outras mensalidades.'
                : 'Gere as mensalidades do mês para os alunos ativos com plano. Os valores e vencimentos seguem o plano de cada aluno.'
            }
            action={
              hasFilters ? (
                <Button variant="secondary" icon={FilterX} onClick={clearFilters}>
                  Limpar filtros
                </Button>
              ) : (
                <Button icon={CalendarPlus} onClick={() => setGenerateOpen(true)}>
                  Gerar mensalidades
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
                    <th className="px-4 py-3.5">Referência</th>
                    <th className="px-4 py-3.5">Vencimento</th>
                    <th className="px-4 py-3.5">Valor</th>
                    <th className="px-4 py-3.5">Status</th>
                    <th className="px-4 py-3.5">WhatsApp</th>
                    <th className="px-5 py-3.5 text-right">Ações</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-cream-200">
                  {items.map((invoice) => {
                    const payable = invoice.status === 'Pending' || invoice.status === 'Overdue';
                    const sending = quickReminder.isPending && quickReminder.variables === invoice.id;
                    return (
                      <tr key={invoice.id} className="transition-colors hover:bg-cream-50/70">
                        <td className="px-5 py-3.5">
                          <div className="flex items-center gap-3">
                            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-ink-900 text-[11px] font-bold text-cream-50">
                              {initials(invoice.studentName)}
                            </span>
                            <div className="min-w-0">
                              <button
                                type="button"
                                onClick={() => openInvoice(invoice.id)}
                                className="block max-w-[200px] truncate text-left font-semibold text-ink-900 hover:text-flame-700"
                              >
                                {invoice.studentName}
                              </button>
                              <p className="text-xs text-ink-400">{formatPhone(invoice.studentPhone)}</p>
                            </div>
                          </div>
                        </td>
                        <td className="whitespace-nowrap px-4 py-3.5">
                          <p className="text-[13px] font-semibold text-ink-800">{formatReferenceMonth(invoice.referenceMonth)}</p>
                          <p className="max-w-[160px] truncate text-[11.5px] text-ink-400">{invoice.planName}</p>
                        </td>
                        <td className="whitespace-nowrap px-4 py-3.5">
                          <p className="text-[13px] text-ink-700">{formatDate(invoice.dueDate)}</p>
                          {invoice.status === 'Overdue' ? (
                            <p className="text-[11px] font-semibold text-danger-600">
                              {invoice.daysOverdue} {invoice.daysOverdue === 1 ? 'dia' : 'dias'} em atraso
                            </p>
                          ) : invoice.status === 'Paid' && invoice.paidAt ? (
                            <p className="text-[11px] text-success-700">pago em {formatDate(invoice.paidAt)}</p>
                          ) : null}
                        </td>
                        <td className="whitespace-nowrap px-4 py-3.5 text-[13px] font-bold text-ink-900">{formatCurrency(invoice.amount)}</td>
                        <td className="px-4 py-3.5">
                          <Badge tone={invoiceStatusTone(invoice.status)} dot>
                            {invoiceStatusLabel(invoice.status)}
                          </Badge>
                        </td>
                        <td className="px-4 py-3.5">
                          {invoice.lastReminderStatus ? (
                            <div className="flex flex-col gap-1">
                              <Badge tone={reminderStatusTone(invoice.lastReminderStatus)}>{reminderStatusLabel(invoice.lastReminderStatus)}</Badge>
                              <span className="text-[11px] text-ink-400">{invoice.remindersCount} lembrete(s)</span>
                            </div>
                          ) : (
                            <span className="text-xs text-ink-400">Nenhum</span>
                          )}
                        </td>
                        <td className="px-5 py-3.5">
                          <div className="flex items-center justify-end gap-1.5">
                            {payable ? (
                              <button
                                type="button"
                                disabled={!invoice.whatsAppOptIn || sending}
                                onClick={() => quickReminder.mutate(invoice.id)}
                                title={invoice.whatsAppOptIn ? 'Enviar lembrete pelo WhatsApp' : 'Aluno sem opt-in para WhatsApp'}
                                aria-label={`Enviar lembrete para ${invoice.studentName}`}
                                className="flex h-8 w-8 items-center justify-center rounded-lg text-success-700 transition-colors hover:bg-success-50 disabled:cursor-not-allowed disabled:text-ink-300 disabled:hover:bg-transparent"
                              >
                                <MessageCircle className={`h-4 w-4 ${sending ? 'animate-pulse' : ''}`} />
                              </button>
                            ) : null}
                            <Button variant="secondary" size="sm" icon={Eye} onClick={() => openInvoice(invoice.id)}>
                              Detalhes
                            </Button>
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
            {items.map((invoice) => {
              const payable = invoice.status === 'Pending' || invoice.status === 'Overdue';
              const sending = quickReminder.isPending && quickReminder.variables === invoice.id;
              return (
                <Card key={invoice.id} className="p-4">
                  <div className="flex items-start gap-3">
                    <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-ink-900 text-[11px] font-bold text-cream-50">
                      {initials(invoice.studentName)}
                    </span>
                    <div className="min-w-0 flex-1">
                      <p className="truncate font-semibold text-ink-900">{invoice.studentName}</p>
                      <p className="mt-0.5 text-xs text-ink-400">
                        {formatReferenceMonth(invoice.referenceMonth)} · vencimento {formatDate(invoice.dueDate)}
                      </p>
                      {invoice.status === 'Overdue' ? (
                        <p className="mt-0.5 text-[11px] font-semibold text-danger-600">
                          {invoice.daysOverdue} {invoice.daysOverdue === 1 ? 'dia' : 'dias'} em atraso
                        </p>
                      ) : null}
                    </div>
                    <div className="shrink-0 text-right">
                      <p className="font-display text-xl font-bold leading-none text-ink-900">{formatCurrency(invoice.amount)}</p>
                      <div className="mt-1.5">
                        <Badge tone={invoiceStatusTone(invoice.status)} dot>
                          {invoiceStatusLabel(invoice.status)}
                        </Badge>
                      </div>
                    </div>
                  </div>
                  <div className="mt-3 flex items-center justify-between gap-2 rounded-xl bg-cream-50 px-3 py-2 text-xs text-ink-500">
                    <span className="truncate">{invoice.planName}</span>
                    {invoice.lastReminderStatus ? (
                      <Badge tone={reminderStatusTone(invoice.lastReminderStatus)}>{reminderStatusLabel(invoice.lastReminderStatus)}</Badge>
                    ) : (
                      <span className="text-ink-400">Sem lembretes</span>
                    )}
                  </div>
                  <div className="mt-3 flex items-center gap-2">
                    <Button variant="dark" size="sm" icon={Eye} className="flex-1" onClick={() => openInvoice(invoice.id)}>
                      Detalhes
                    </Button>
                    {payable ? (
                      <Button
                        variant="secondary"
                        size="sm"
                        icon={MessageCircle}
                        disabled={!invoice.whatsAppOptIn || sending}
                        loading={sending}
                        onClick={() => quickReminder.mutate(invoice.id)}
                      >
                        Cobrar
                      </Button>
                    ) : null}
                  </div>
                </Card>
              );
            })}
            <Card>
              <Pagination page={data!.page} pageSize={data!.pageSize} total={data!.total} onPageChange={setPage} />
            </Card>
          </div>
        </>
      )}

      <p className="mt-5 flex items-center gap-1.5 text-[11px] text-ink-400">
        <Wallet className="h-3.5 w-3.5" />
        Pagamentos presenciais disponíveis: dinheiro, transferência, cartão na recepção ou outro. Pix e cartão online usam o checkout Asaas.
      </p>

      <GenerateInvoicesModal open={generateOpen} onOpenChange={setGenerateOpen} />
      <InvoiceDetailModal open={invoiceParam !== null} onOpenChange={closeInvoice} invoiceId={invoiceParam} />
    </div>
  );
}
