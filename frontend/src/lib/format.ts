import { clsx, type ClassValue } from 'clsx';
import { twMerge } from 'tailwind-merge';

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}

const currencyFormatter = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const compactCurrencyFormatter = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL', maximumFractionDigits: 0 });

export function formatCurrency(value: number | null | undefined): string {
  return currencyFormatter.format(Number(value ?? 0));
}

export function formatCompactCurrency(value: number): string {
  return compactCurrencyFormatter.format(value);
}

export function parseCurrencyInput(value: string): number {
  const normalized = value.replace(/[^\d,.-]/g, '').replace(/\./g, '').replace(',', '.');
  const parsed = Number(normalized);
  return Number.isFinite(parsed) ? parsed : 0;
}

export function formatDate(value: string | null | undefined, options?: Intl.DateTimeFormatOptions): string {
  if (!value) return '—';
  const dateOnly = /^\d{4}-\d{2}-\d{2}$/.test(value);
  const date = dateOnly ? new Date(`${value}T12:00:00`) : new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('pt-BR', options ?? { day: '2-digit', month: '2-digit', year: 'numeric' }).format(date);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }).format(date);
}

export function formatReferenceMonth(referenceMonth: string | null | undefined): string {
  if (!referenceMonth) return '—';
  const [year, month] = referenceMonth.split('-');
  if (!year || !month) return referenceMonth;
  const names = ['jan', 'fev', 'mar', 'abr', 'mai', 'jun', 'jul', 'ago', 'set', 'out', 'nov', 'dez'];
  return `${names[Number(month) - 1] ?? month}/${year.slice(2)}`;
}

export function longReferenceMonth(referenceMonth: string): string {
  const [year, month] = referenceMonth.split('-');
  const date = new Date(Number(year), Number(month) - 1, 1);
  return new Intl.DateTimeFormat('pt-BR', { month: 'long', year: 'numeric' }).format(date);
}

export function currentReferenceMonth(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`;
}

export function todayInputDate(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

export function formatPhone(phone: string | null | undefined): string {
  if (!phone) return '—';
  const digits = phone.replace(/\D/g, '');
  const local = digits.startsWith('55') ? digits.slice(2) : digits;
  if (local.length === 11) return `(${local.slice(0, 2)}) ${local.slice(2, 7)}-${local.slice(7)}`;
  if (local.length === 10) return `(${local.slice(0, 2)}) ${local.slice(2, 6)}-${local.slice(6)}`;
  return phone;
}

export function initials(name: string): string {
  return name
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase() ?? '')
    .join('');
}

export function firstName(name: string): string {
  return name.trim().split(/\s+/)[0] ?? name;
}

export const DAY_NAMES = ['Domingo', 'Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado'];
export const DAY_SHORT = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
export const DAY_OPTIONS = [
  { value: 1, label: 'Segunda-feira' },
  { value: 2, label: 'Terça-feira' },
  { value: 3, label: 'Quarta-feira' },
  { value: 4, label: 'Quinta-feira' },
  { value: 5, label: 'Sexta-feira' },
  { value: 6, label: 'Sábado' },
  { value: 0, label: 'Domingo' },
];

export type ScheduleDay = number | string;

const DAY_INDEX_BY_NAME: Record<string, number> = {
  Sunday: 0,
  Monday: 1,
  Tuesday: 2,
  Wednesday: 3,
  Thursday: 4,
  Friday: 5,
  Saturday: 6,
};

/** The API serializes enums as names ("Monday"); forms use numbers (1). */
export function dayOfWeekIndex(value: ScheduleDay): number {
  if (typeof value === 'number') return value;
  if (/^\d+$/.test(value)) return Number(value);
  return DAY_INDEX_BY_NAME[value] ?? -1;
}

export function formatSchedule(schedule: { dayOfWeek: ScheduleDay; startTime: string; endTime: string }): string {
  const day = DAY_SHORT[dayOfWeekIndex(schedule.dayOfWeek)] ?? '?';
  return `${day} ${schedule.startTime}–${schedule.endTime}`;
}

export function scheduleSummary(schedules: { dayOfWeek: ScheduleDay; startTime: string; endTime: string }[]): string {
  if (!schedules.length) return 'Sem horários';
  return schedules
    .slice()
    .sort((a, b) => dayOfWeekIndex(a.dayOfWeek) - dayOfWeekIndex(b.dayOfWeek) || a.startTime.localeCompare(b.startTime))
    .map(formatSchedule)
    .join(' · ');
}

export function formatPercent(value: number, total: number): string {
  if (!total) return '0%';
  return `${Math.round((value / total) * 100)}%`;
}

export function formatActionLabel(action: string): string {
  const labels: Record<string, string> = {
    'auth.login': 'Login realizado',
    'auth.change_password': 'Senha alterada',
    'user.create': 'Usuário criado',
    'user.update': 'Usuário atualizado',
    'user.reset_password': 'Senha redefinida',
    'student.create': 'Aluno cadastrado',
    'student.update': 'Aluno atualizado',
    'student.deactivate': 'Aluno desativado',
    'student.reactivate': 'Aluno reativado',
    'class.create': 'Turma criada',
    'class.update': 'Turma atualizada',
    'class.enroll': 'Matrícula em turma',
    'class.unenroll': 'Matrícula removida',
    'modality.create': 'Modalidade criada',
    'modality.update': 'Modalidade atualizada',
    'plan.create': 'Plano criado',
    'plan.update': 'Plano atualizado',
    'instructor.create': 'Instrutor criado',
    'instructor.update': 'Instrutor atualizado',
    'settings.gym_update': 'Dados da academia atualizados',
    'settings.billing_update': 'Configurações de cobrança atualizadas',
    'settings.whatsapp_update': 'Configurações de WhatsApp atualizadas',
    'invoice.generate': 'Mensalidades geradas',
    'invoice.generate_month': 'Mensalidades geradas',
    'invoice.cancel': 'Mensalidade cancelada',
    'invoice.cancelled': 'Mensalidade cancelada',
    'payment.manual_confirmed': 'Pagamento registrado',
    'payment.undo': 'Pagamento desfeito',
    'whatsapp.reminder_queued': 'Lembrete automático enfileirado',
    'whatsapp.manual_queued': 'Cobrança manual enfileirada',
    'whatsapp.sent': 'Mensagem enviada pelo WhatsApp',
    'whatsapp.failed': 'Falha no envio pelo WhatsApp',
    'whatsapp.opt_out': 'Aluno descadastrado do WhatsApp',
  };
  return labels[action] ?? formatEnum(action.replace(/\./g, ' '));
}

export function humanizeEnum(value: string | null | undefined): string {
  if (!value) return '—';
  return formatEnum(value);
}

export const PAYMENT_METHOD_LABELS: Record<string, string> = {
  Pix: 'Pix',
  CreditCard: 'Cartão de crédito',
  DebitCard: 'Cartão de débito',
  Cash: 'Dinheiro',
  BankTransfer: 'Transferência',
  Other: 'Outro',
};

export const INVOICE_STATUS_LABELS: Record<string, string> = {
  Pending: 'Pendente',
  Paid: 'Paga',
  Overdue: 'Vencida',
  Cancelled: 'Cancelada',
};

export const REMINDER_STATUS_LABELS: Record<string, string> = {
  Queued: 'Na fila',
  Sent: 'Enviada',
  Delivered: 'Entregue',
  Read: 'Lida',
  Failed: 'Falhou',
  Cancelled: 'Cancelada',
};

export const TRIGGER_LABELS: Record<string, string> = {
  Automatic: 'Automático',
  Manual: 'Manual',
};

export const ROLE_LABELS: Record<string, string> = {
  Admin: 'Administrador',
  Reception: 'Recepção',
};

export const MODALITY_TYPE_LABELS: Record<string, string> = {
  Strength: 'Musculação',
  MartialArt: 'Arte marcial',
};

export function formatEnum(value: string): string {
  return value
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .replace(/^./, (char) => char.toUpperCase());
}
