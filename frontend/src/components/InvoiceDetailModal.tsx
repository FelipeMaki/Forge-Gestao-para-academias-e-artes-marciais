import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AlertTriangle,
  Ban,
  CheckCircle2,
  Copy,
  MessageCircle,
  QrCode,
  ReceiptText,
  RefreshCw,
  RotateCcw,
  Send,
  Wallet,
} from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { toast } from 'sonner';
import { useAuth } from '../auth/useAuth';
import { api } from '../lib/api';
import { copyToClipboard } from '../lib/clipboard';
import {
  formatCurrency,
  formatDate,
  formatDateTime,
  formatPhone,
  formatReferenceMonth,
  todayInputDate,
  TRIGGER_LABELS,
} from '../lib/format';
import {
  invoiceStatusLabel,
  invoiceStatusTone,
  MANUAL_PAYMENT_METHODS,
  paymentMethodLabel,
  PAYMENT_STATUS_LABELS,
  paymentStatusTone,
  reminderStatusLabel,
  reminderStatusTone,
} from '../lib/status';
import type { ConfirmedPaymentInfo, InvoiceDetail, MessageResponse, PaymentItem, PaymentMethod } from '../lib/types';
import { Badge, Button, ConfirmDialog, ErrorState, Field, Input, Modal, Select, Spinner } from './ui';

interface InvoiceDetailModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  invoiceId: string | null;
}

export function InvoiceDetailModal({ open, onOpenChange, invoiceId }: InvoiceDetailModalProps) {
  if (!open || !invoiceId) return null;
  // Mounting a fresh content instance per invoice resets all local form state on close/reopen.
  return <InvoiceDetailModalContent key={invoiceId} invoiceId={invoiceId} onOpenChange={onOpenChange} />;
}

function InvoiceDetailModalContent({ invoiceId, onOpenChange }: { invoiceId: string; onOpenChange: (open: boolean) => void }) {
  const { session } = useAuth();
  const isAdmin = session?.user?.role === 'Admin';
  const queryClient = useQueryClient();

  const [payFormOpen, setPayFormOpen] = useState(false);
  const [method, setMethod] = useState<PaymentMethod | ''>('');
  const [methodError, setMethodError] = useState<string | null>(null);
  const [paidDate, setPaidDate] = useState(todayInputDate());
  const [payNotes, setPayNotes] = useState('');
  const [cancelOpen, setCancelOpen] = useState(false);
  const [undoTarget, setUndoTarget] = useState<PaymentItem | ConfirmedPaymentInfo | null>(null);

  const detailQuery = useQuery({
    queryKey: ['invoice', invoiceId],
    queryFn: () => api<InvoiceDetail>(`/api/invoices/${invoiceId}`),
    enabled: true,
  });

  const invalidateAll = (id: string) => {
    void queryClient.invalidateQueries({ queryKey: ['invoice', id] });
    void queryClient.invalidateQueries({ queryKey: ['invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['invoice-summary'] });
    void queryClient.invalidateQueries({ queryKey: ['student-invoices'] });
    void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
  };

  const payMutation = useMutation({
    mutationFn: (paymentMethod: PaymentMethod) =>
      api<InvoiceDetail>(`/api/invoices/${invoiceId}/pay`, {
        method: 'POST',
        body: { method: paymentMethod, paidDate: paidDate || null, notes: payNotes.trim() || null },
      }),
    onSuccess: () => {
      toast.success('Pagamento registrado e mensalidade quitada.');
      setPayFormOpen(false);
      setMethod('');
      setMethodError(null);
      setPayNotes('');
      if (invoiceId) invalidateAll(invoiceId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const reminderMutation = useMutation({
    mutationFn: () => api<MessageResponse>(`/api/invoices/${invoiceId}/whatsapp-reminder`, { method: 'POST' }),
    onSuccess: (result) => {
      toast.success(result.message || 'Lembrete colocado na fila de envio.');
      if (invoiceId) invalidateAll(invoiceId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const cancelMutation = useMutation({
    mutationFn: () => api<InvoiceDetail>(`/api/invoices/${invoiceId}/cancel`, { method: 'POST' }),
    onSuccess: () => {
      toast.success('Mensalidade cancelada.');
      setCancelOpen(false);
      if (invoiceId) invalidateAll(invoiceId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const undoMutation = useMutation({
    mutationFn: (paymentId: string) => api<InvoiceDetail>(`/api/payments/${paymentId}/undo`, { method: 'POST' }),
    onSuccess: () => {
      toast.success('Pagamento desfeito. A mensalidade voltou a ficar pendente.');
      setUndoTarget(null);
      if (invoiceId) invalidateAll(invoiceId);
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const copyText = async (value: string, successMessage: string) => {
    const ok = await copyToClipboard(value);
    if (ok) toast.success(successMessage);
    else toast.error('Não foi possível copiar. Selecione o texto e copie manualmente.');
  };

  const detail = detailQuery.data;
  const isPayable = detail ? detail.status === 'Pending' || detail.status === 'Overdue' : false;

  return (
    <Modal
      open
      onOpenChange={(value) => {
        if (!payMutation.isPending && !cancelMutation.isPending && !undoMutation.isPending) onOpenChange(value);
      }}
      title={detail ? `Mensalidade de ${detail.studentName}` : 'Mensalidade'}
      description={detail ? `${formatReferenceMonth(detail.referenceMonth)} · ${detail.planName}` : 'Detalhes, pagamentos e lembretes enviados'}
      size="xl"
      footer={
        <>
          <Button variant="secondary" icon={RefreshCw} onClick={() => void detailQuery.refetch()} loading={detailQuery.isFetching && !detailQuery.isLoading}>
            Atualizar
          </Button>
          <Button variant="dark" onClick={() => onOpenChange(false)}>
            Fechar
          </Button>
        </>
      }
    >
      {detailQuery.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-20 text-sm text-ink-400">
          <Spinner /> Carregando mensalidade…
        </div>
      ) : detailQuery.isError ? (
        <ErrorState message={(detailQuery.error as Error).message} onRetry={() => void detailQuery.refetch()} />
      ) : detail ? (
        <div className="space-y-6">
          {/* Resumo */}
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <div className="rounded-2xl border border-cream-200 bg-cream-50/70 p-4">
              <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">Valor</p>
              <p className="mt-1 font-display text-3xl font-bold leading-none text-ink-900">{formatCurrency(detail.amount)}</p>
              <p className="mt-1.5 text-xs text-ink-400">{detail.planName}</p>
            </div>
            <div className="rounded-2xl border border-cream-200 bg-cream-50/70 p-4">
              <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">Vencimento</p>
              <p className="mt-1 font-display text-3xl font-bold leading-none text-ink-900">{formatDate(detail.dueDate)}</p>
              {detail.status === 'Overdue' ? (
                <p className="mt-1.5 text-xs font-semibold text-danger-600">
                  {detail.daysOverdue} {detail.daysOverdue === 1 ? 'dia' : 'dias'} em atraso
                </p>
              ) : (
                <p className="mt-1.5 text-xs text-ink-400">Referência {formatReferenceMonth(detail.referenceMonth)}</p>
              )}
            </div>
            <div className="rounded-2xl border border-cream-200 bg-cream-50/70 p-4">
              <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">Status</p>
              <div className="mt-2">
                <Badge tone={invoiceStatusTone(detail.status)} dot className="px-3 py-1 text-[13px]">
                  {invoiceStatusLabel(detail.status)}
                </Badge>
              </div>
              <p className="mt-2 text-xs text-ink-400">
                {detail.status === 'Paid' && detail.paidAt
                  ? `Pago em ${formatDateTime(detail.paidAt)}${detail.paymentMethod ? ` · ${paymentMethodLabel(detail.paymentMethod)}` : ''}`
                  : detail.status === 'Cancelled'
                    ? 'Cobrança cancelada'
                    : 'Aguardando pagamento'}
              </p>
            </div>
            <div className="rounded-2xl border border-cream-200 bg-cream-50/70 p-4">
              <p className="text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">Aluno</p>
              <Link
                to={`/alunos/${detail.studentId}`}
                onClick={() => onOpenChange(false)}
                className="mt-1 block truncate text-sm font-semibold text-ink-900 hover:text-flame-700"
              >
                {detail.studentName}
              </Link>
              <p className="mt-0.5 text-xs text-ink-400">{formatPhone(detail.studentPhone)}</p>
              <p className={`mt-1 text-[11px] font-semibold ${detail.whatsAppOptIn ? 'text-success-700' : 'text-ink-400'}`}>
                {detail.whatsAppOptIn ? 'WhatsApp autorizado' : 'Sem opt-in no WhatsApp'}
              </p>
            </div>
          </div>

          {detail.notes ? (
            <p className="rounded-xl border border-cream-200 bg-white px-4 py-3 text-[13px] leading-relaxed text-ink-600">
              <span className="font-semibold text-ink-800">Observação: </span>
              {detail.notes}
            </p>
          ) : null}

          {/* Ações para mensalidades em aberto */}
          {isPayable ? (
            <div className="grid gap-4 lg:grid-cols-3">
              {/* Pix */}
              <section className="rounded-2xl border border-cream-200 bg-white p-4">
                <div className="flex items-center gap-2">
                  <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-flame-50 text-flame-600">
                    <QrCode className="h-4 w-4" />
                  </span>
                  <h3 className="font-display text-lg font-semibold tracking-wide text-ink-900">Pagamento via Pix</h3>
                </div>
                <p className="mt-2 text-xs leading-relaxed text-ink-400">
                  Mostre o QR Code ou copie o código Pix para o aluno pagar. O valor da mensalidade já está incluído.
                </p>

                {detail.pix ? (
                  <div className="mt-3 space-y-2.5 rounded-xl border border-flame-500/20 bg-flame-50/60 p-3">
                    <img
                      src={detail.pix.qrCodeDataUrl}
                      alt={`QR Code Pix da mensalidade de ${detail.studentName}`}
                      className="mx-auto h-44 w-44 rounded-lg bg-white p-1.5"
                    />
                    <div className="flex items-center gap-1.5">
                      <input
                        readOnly
                        value={detail.pix.payload}
                        aria-label="Pix copia e cola"
                        onFocus={(event) => event.currentTarget.select()}
                        className="h-9 min-w-0 flex-1 rounded-lg border border-cream-300 bg-white px-2.5 font-mono text-[11px] text-ink-700"
                      />
                      <button
                        type="button"
                        onClick={() => void copyText(detail.pix!.payload, 'Pix copia e cola copiado para a área de transferência.')}
                        title="Copiar Pix copia e cola"
                        aria-label="Copiar Pix copia e cola"
                        className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-cream-300 bg-white text-ink-500 transition-colors hover:bg-cream-50 hover:text-ink-900"
                      >
                        <Copy className="h-4 w-4" />
                      </button>
                    </div>
                  </div>
                ) : (
                  <p className="mt-3 rounded-xl border border-warn-600/20 bg-warn-50 px-3 py-2.5 text-xs leading-relaxed text-warn-700">
                    {detail.pixConfigured ? (
                      'Não foi possível gerar o QR Code Pix para esta mensalidade.'
                    ) : isAdmin ? (
                      <>
                        A chave Pix da academia ainda não foi configurada.{' '}
                        <Link to="/configuracoes?secao=cobranca" onClick={() => onOpenChange(false)} className="font-semibold underline underline-offset-2">
                          Configurar em Cobrança
                        </Link>
                        .
                      </>
                    ) : (
                      'A chave Pix da academia ainda não foi configurada. Peça ao administrador para cadastrá-la em Configurações → Cobrança.'
                    )}
                  </p>
                )}
              </section>

              {/* Pagamento presencial */}
              <section className="rounded-2xl border border-cream-200 bg-white p-4">
                <div className="flex items-center gap-2">
                  <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-success-50 text-success-700">
                    <Wallet className="h-4 w-4" />
                  </span>
                  <h3 className="font-display text-lg font-semibold tracking-wide text-ink-900">Registrar pagamento</h3>
                </div>
                <p className="mt-2 text-xs leading-relaxed text-ink-400">
                  Registre o recebimento em dinheiro, Pix, cartão ou transferência. A mensalidade é quitada na hora.
                </p>

                {!payFormOpen ? (
                  <Button
                    variant="dark"
                    size="sm"
                    icon={Wallet}
                    className="mt-3 w-full"
                    onClick={() => {
                      setPayFormOpen(true);
                      setMethodError(null);
                    }}
                  >
                    Registrar pagamento
                  </Button>
                ) : (
                  <form
                    className="mt-3 space-y-3"
                    onSubmit={(event) => {
                      event.preventDefault();
                      if (!method) {
                        setMethodError('Selecione a forma de pagamento.');
                        return;
                      }
                      payMutation.mutate(method);
                    }}
                  >
                    <Field label="Forma de pagamento" htmlFor="pay-method" required error={methodError}>
                      <Select
                        id="pay-method"
                        value={method}
                        onChange={(event) => {
                          setMethod(event.target.value as PaymentMethod | '');
                          setMethodError(null);
                        }}
                        disabled={payMutation.isPending}
                        aria-invalid={methodError ? true : undefined}
                      >
                        <option value="" disabled>
                          Selecione…
                        </option>
                        {MANUAL_PAYMENT_METHODS.map((option) => (
                          <option key={option.value} value={option.value}>
                            {option.label}
                          </option>
                        ))}
                      </Select>
                    </Field>
                    <Field label="Data do pagamento" htmlFor="pay-date" required>
                      <Input
                        id="pay-date"
                        type="date"
                        value={paidDate}
                        max={todayInputDate()}
                        onChange={(event) => setPaidDate(event.target.value)}
                        disabled={payMutation.isPending}
                      />
                    </Field>
                    <Field label="Observação" htmlFor="pay-notes" optional>
                      <Input
                        id="pay-notes"
                        value={payNotes}
                        onChange={(event) => setPayNotes(event.target.value)}
                        placeholder="Ex.: pagamento parcial acordado…"
                        disabled={payMutation.isPending}
                      />
                    </Field>
                    <div className="flex gap-2">
                      <Button
                        type="button"
                        variant="secondary"
                        size="sm"
                        className="flex-1"
                        onClick={() => {
                          setPayFormOpen(false);
                          setMethodError(null);
                        }}
                        disabled={payMutation.isPending}
                      >
                        Cancelar
                      </Button>
                      <Button type="submit" size="sm" className="flex-1" loading={payMutation.isPending}>
                        Confirmar pagamento
                      </Button>
                    </div>
                  </form>
                )}
              </section>

              {/* WhatsApp */}
              <section className="rounded-2xl border border-cream-200 bg-white p-4">
                <div className="flex items-center gap-2">
                  <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-success-50 text-success-700">
                    <MessageCircle className="h-4 w-4" />
                  </span>
                  <h3 className="font-display text-lg font-semibold tracking-wide text-ink-900">Lembrete no WhatsApp</h3>
                </div>
                <p className="mt-2 text-xs leading-relaxed text-ink-400">
                  Envia o template oficial com o QR Code Pix no cabeçalho e o nome do aluno, mês de referência, vencimento e valor.
                </p>
                <div className="mt-3 space-y-1.5 rounded-xl bg-cream-50 px-3 py-2.5 text-xs text-ink-500">
                  <p className="flex items-center justify-between gap-2">
                    <span>Lembretes enviados</span>
                    <strong className="font-semibold text-ink-800">{detail.remindersCount}</strong>
                  </p>
                  <p className="flex items-center justify-between gap-2">
                    <span>Último status</span>
                    {detail.lastReminderStatus ? (
                      <Badge tone={reminderStatusTone(detail.lastReminderStatus)}>{reminderStatusLabel(detail.lastReminderStatus)}</Badge>
                    ) : (
                      <span className="text-ink-400">Nenhum</span>
                    )}
                  </p>
                </div>
                {!detail.whatsAppOptIn ? (
                  <p className="mt-3 flex items-start gap-2 rounded-xl border border-warn-600/20 bg-warn-50 px-3 py-2 text-xs leading-relaxed text-warn-700">
                    <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                    O aluno não autorizou o recebimento de mensagens pelo WhatsApp. Edite o cadastro para registrar o opt-in.
                  </p>
                ) : null}
                {detail.whatsAppOptIn && !detail.pixConfigured ? (
                  <p className="mt-3 flex items-start gap-2 rounded-xl border border-warn-600/20 bg-warn-50 px-3 py-2 text-xs leading-relaxed text-warn-700">
                    <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                    Configure a chave Pix em Configurações → Cobrança para enviar cobranças com o QR Code.
                  </p>
                ) : null}
                <Button
                  variant="secondary"
                  size="sm"
                  icon={Send}
                  className="mt-3 w-full"
                  disabled={!detail.whatsAppOptIn || reminderMutation.isPending}
                  loading={reminderMutation.isPending}
                  onClick={() => reminderMutation.mutate()}
                >
                  Enviar lembrete agora
                </Button>
              </section>
            </div>
          ) : null}

          {detail.status === 'Paid' ? (
            <div className="flex flex-col gap-3 rounded-2xl border border-success-500/25 bg-success-50 p-4 sm:flex-row sm:items-center sm:justify-between">
              <div className="flex items-start gap-3">
                <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-success-100 text-success-700">
                  <CheckCircle2 className="h-5 w-5" />
                </span>
                <div>
                  <p className="font-semibold text-success-700">Mensalidade paga</p>
                  <p className="mt-0.5 text-xs leading-relaxed text-success-700/80">
                    {detail.confirmedPayment
                      ? `${paymentMethodLabel(detail.confirmedPayment.method)} · ${formatDateTime(detail.confirmedPayment.paidAt)} · ${formatCurrency(detail.confirmedPayment.amount)}`
                      : detail.paidAt
                        ? formatDateTime(detail.paidAt)
                        : 'Pagamento confirmado.'}
                  </p>
                </div>
              </div>
              {isAdmin && detail.confirmedPayment ? (
                <Button variant="dangerOutline" size="sm" icon={RotateCcw} onClick={() => setUndoTarget(detail.confirmedPayment)}>
                  Desfazer pagamento
                </Button>
              ) : null}
            </div>
          ) : null}

          {detail.status === 'Cancelled' ? (
            <div className="flex items-start gap-3 rounded-2xl border border-cream-300 bg-cream-100 p-4">
              <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-white text-ink-500">
                <Ban className="h-5 w-5" />
              </span>
              <div>
                <p className="font-semibold text-ink-800">Mensalidade cancelada</p>
                <p className="mt-0.5 text-xs leading-relaxed text-ink-500">
                  Esta cobrança foi cancelada e não recebe novos pagamentos nem lembretes. O histórico permanece registrado.
                </p>
              </div>
            </div>
          ) : null}

          {isPayable && isAdmin ? (
            <div className="flex flex-col gap-3 rounded-2xl border border-danger-500/20 bg-danger-50/50 p-4 sm:flex-row sm:items-center sm:justify-between">
              <div>
                <p className="text-sm font-semibold text-ink-800">Cancelar mensalidade</p>
                <p className="mt-0.5 text-xs leading-relaxed text-ink-500">
                  Use em caso de erro de cobrança ou acordo administrativo. A ação cancela os lembretes na fila.
                </p>
              </div>
              <Button variant="dangerOutline" size="sm" icon={Ban} onClick={() => setCancelOpen(true)}>
                Cancelar mensalidade
              </Button>
            </div>
          ) : null}

          {/* Histórico de pagamentos */}
          <section>
            <h3 className="mb-3 flex items-center gap-2 text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">
              <ReceiptText className="h-3.5 w-3.5" /> Pagamentos ({detail.payments.length})
            </h3>
            {detail.payments.length === 0 ? (
              <p className="rounded-2xl border border-dashed border-cream-300 px-4 py-5 text-center text-xs text-ink-400">
                Nenhum pagamento registrado para esta mensalidade.
              </p>
            ) : (
              <ul className="divide-y divide-cream-200 rounded-2xl border border-cream-200">
                {detail.payments.map((payment) => (
                  <li key={payment.id} className="px-4 py-3">
                    <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
                      <div className="min-w-0">
                        <div className="flex flex-wrap items-center gap-2">
                          <p className="text-sm font-semibold text-ink-900">{formatCurrency(payment.amount)}</p>
                          <Badge tone={paymentStatusTone(payment.status)}>{PAYMENT_STATUS_LABELS[payment.status] ?? payment.status}</Badge>
                          <span className="text-xs text-ink-500">{paymentMethodLabel(payment.method)}</span>
                        </div>
                        <p className="mt-1 text-[11.5px] text-ink-400">
                          Criado em {formatDateTime(payment.createdAt)}
                          {payment.paidAt ? ` · pago em ${formatDateTime(payment.paidAt)}` : ''}
                        </p>
                        {payment.notes ? <p className="mt-1 text-xs text-ink-500">{payment.notes}</p> : null}
                      </div>
                      <div className="flex shrink-0 flex-wrap items-center gap-1.5">
                        {payment.status === 'Confirmed' && isAdmin ? (
                          <Button variant="dangerOutline" size="sm" icon={RotateCcw} onClick={() => setUndoTarget(payment)}>
                            Desfazer
                          </Button>
                        ) : null}
                      </div>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </section>

          {/* Histórico de WhatsApp */}
          <section>
            <h3 className="mb-3 flex items-center gap-2 text-[11px] font-bold uppercase tracking-[0.18em] text-flame-600">
              <MessageCircle className="h-3.5 w-3.5" /> Lembretes de WhatsApp ({detail.whatsAppMessages.length})
            </h3>
            {detail.whatsAppMessages.length === 0 ? (
              <p className="rounded-2xl border border-dashed border-cream-300 px-4 py-5 text-center text-xs text-ink-400">
                Nenhum lembrete enviado para esta mensalidade. Lembretes automáticos são criados conforme os dias de atraso configurados.
              </p>
            ) : (
              <ul className="divide-y divide-cream-200 rounded-2xl border border-cream-200">
                {detail.whatsAppMessages.map((message) => (
                  <li key={message.id} className="px-4 py-3">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="flex flex-wrap items-center gap-2">
                        <Badge tone={reminderStatusTone(message.status)} dot>
                          {reminderStatusLabel(message.status)}
                        </Badge>
                        <Badge tone="neutral">{TRIGGER_LABELS[message.trigger] ?? message.trigger}</Badge>
                        <span className="text-xs text-ink-500">{formatPhone(message.phone)}</span>
                      </div>
                      <span className="text-[11.5px] text-ink-400">criado em {formatDateTime(message.createdAt)}</span>
                    </div>
                    <p className="mt-1.5 text-[11.5px] leading-relaxed text-ink-400">
                      {[
                        message.sentAt ? `Enviado ${formatDateTime(message.sentAt)}` : null,
                        message.deliveredAt ? `Entregue ${formatDateTime(message.deliveredAt)}` : null,
                        message.readAt ? `Lido ${formatDateTime(message.readAt)}` : null,
                        message.failedAt ? `Falhou ${formatDateTime(message.failedAt)}` : null,
                        message.attemptCount > 0 ? `Tentativas: ${message.attemptCount}` : null,
                      ]
                        .filter(Boolean)
                        .join(' · ') || 'Aguardando processamento na fila.'}
                    </p>
                    {message.errorMessage ? (
                      <p className="mt-1.5 rounded-lg bg-danger-50 px-2.5 py-1.5 text-xs leading-relaxed text-danger-700">{message.errorMessage}</p>
                    ) : null}
                    {message.providerMessageId ? (
                      <p className="mt-1 text-[11px] text-ink-400">ID Meta: {message.providerMessageId}</p>
                    ) : null}
                  </li>
                ))}
              </ul>
            )}
          </section>

          {!isAdmin && isPayable ? (
            <p className="text-[11px] leading-relaxed text-ink-400">
              Cancelamento de mensalidade e desfazer pagamentos são ações exclusivas do perfil Administrador.
            </p>
          ) : null}
        </div>
      ) : null}

      <ConfirmDialog
        open={cancelOpen}
        onOpenChange={(value) => {
          if (!cancelMutation.isPending) setCancelOpen(value);
        }}
        title="Cancelar mensalidade"
        description={
          detail
            ? `Cancelar a mensalidade de ${detail.studentName} referente a ${formatReferenceMonth(detail.referenceMonth)}? Lembretes na fila serão cancelados. Esta ação não pode ser desfeita.`
            : ''
        }
        confirmLabel="Cancelar mensalidade"
        cancelLabel="Manter mensalidade"
        loading={cancelMutation.isPending}
        onConfirm={() => cancelMutation.mutate()}
      />

      <ConfirmDialog
        open={undoTarget !== null}
        onOpenChange={(value) => {
          if (!undoMutation.isPending) setUndoTarget(value ? undoTarget : null);
        }}
        title="Desfazer pagamento"
        description={
          undoTarget
            ? `Desfazer ${formatCurrency(undoTarget.amount)} referente ao pagamento de ${detail?.studentName ?? 'aluno'}? A mensalidade voltará a ficar pendente e o pagamento será marcado como desfeito.`
            : ''
        }
        confirmLabel="Desfazer pagamento"
        cancelLabel="Manter pagamento"
        tone="danger"
        loading={undoMutation.isPending}
        onConfirm={() => {
          if (undoTarget) undoMutation.mutate(undoTarget.id);
        }}
      />
    </Modal>
  );
}
