import type { BadgeTone } from '../components/ui';
import { INVOICE_STATUS_LABELS, PAYMENT_METHOD_LABELS, REMINDER_STATUS_LABELS } from './format';
import type { InvoiceStatus, PaymentMethod, PaymentStatus, StudentStatus, WhatsAppMessageStatus } from './types';

export function invoiceStatusLabel(status: InvoiceStatus): string {
  return INVOICE_STATUS_LABELS[status] ?? status;
}

export function invoiceStatusTone(status: InvoiceStatus): BadgeTone {
  switch (status) {
    case 'Paid':
      return 'success';
    case 'Overdue':
      return 'danger';
    case 'Cancelled':
      return 'neutral';
    default:
      return 'warn';
  }
}

export function studentStatusTone(status: StudentStatus): BadgeTone {
  return status === 'Active' ? 'success' : 'neutral';
}

export function studentStatusLabel(status: StudentStatus): string {
  return status === 'Active' ? 'Ativo' : 'Inativo';
}

export const PAYMENT_STATUS_LABELS: Record<PaymentStatus, string> = {
  Pending: 'Aguardando',
  Confirmed: 'Confirmado',
  Refunded: 'Desfeito',
  Failed: 'Falhou',
  Cancelled: 'Cancelado',
};

export function paymentStatusTone(status: PaymentStatus): BadgeTone {
  switch (status) {
    case 'Confirmed':
      return 'success';
    case 'Pending':
      return 'warn';
    case 'Failed':
      return 'danger';
    case 'Refunded':
      return 'violet';
    default:
      return 'neutral';
  }
}

export function paymentMethodLabel(method: PaymentMethod | null | undefined): string {
  if (!method) return '—';
  return PAYMENT_METHOD_LABELS[method] ?? method;
}

export function reminderStatusLabel(status: WhatsAppMessageStatus | null | undefined): string {
  if (!status) return '—';
  return REMINDER_STATUS_LABELS[status] ?? status;
}

export function reminderStatusTone(status: WhatsAppMessageStatus | null | undefined): BadgeTone {
  switch (status) {
    case 'Read':
    case 'Delivered':
      return 'success';
    case 'Sent':
    case 'Queued':
      return 'info';
    case 'Failed':
      return 'danger';
    default:
      return 'neutral';
  }
}

/** Payment methods accepted when the front desk registers a payment for an invoice. */
export const MANUAL_PAYMENT_METHODS: { value: PaymentMethod; label: string }[] = [
  { value: 'Cash', label: 'Dinheiro' },
  { value: 'Pix', label: 'Pix' },
  { value: 'CreditCard', label: 'Cartão de crédito' },
  { value: 'DebitCard', label: 'Cartão de débito' },
  { value: 'BankTransfer', label: 'Transferência' },
  { value: 'Other', label: 'Outro' },
];
