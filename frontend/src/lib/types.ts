export type Role = 'Admin' | 'Reception';

export interface SessionUser {
  id: string;
  fullName: string;
  email: string;
  role: Role;
  mustChangePassword: boolean;
}

export interface Session {
  authenticated: boolean;
  user: SessionUser | null;
  gymName: string;
}

export interface Paged<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/* -------------------------------------------------------------------------- */
/* Catálogo                                                                   */
/* -------------------------------------------------------------------------- */

export type ModalityType = 'Strength' | 'MartialArt';

export interface Modality {
  id: string;
  name: string;
  type: ModalityType;
  color: string;
  sortOrder: number;
  isActive: boolean;
  createdAt: string;
}

export interface Plan {
  id: string;
  name: string;
  description: string | null;
  monthlyPrice: number;
  isActive: boolean;
  createdAt: string;
}

export interface Instructor {
  id: string;
  name: string;
  phone: string | null;
  email: string | null;
  isActive: boolean;
  createdAt: string;
}

/* -------------------------------------------------------------------------- */
/* Alunos                                                                     */
/* -------------------------------------------------------------------------- */

export type StudentStatus = 'Active' | 'Inactive';

export interface StudentModalitySummary {
  modalityId: string;
  name: string;
  type: ModalityType;
  color: string;
  graduation: string | null;
}

export interface StudentPlanSummary {
  planId: string;
  planName: string;
  monthlyPrice: number;
  dueDay: number;
}

export interface StudentListItem {
  id: string;
  fullName: string;
  phone: string;
  email: string | null;
  status: StudentStatus;
  whatsAppOptIn: boolean;
  modalities: StudentModalitySummary[];
  plan: StudentPlanSummary | null;
  createdAt: string;
}

export interface StudentDetailModality extends StudentModalitySummary {
  startedAt: string;
  promotedAt: string | null;
}

export interface StudentDetail {
  id: string;
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  address: string | null;
  guardianName: string | null;
  guardianPhone: string | null;
  notes: string | null;
  status: StudentStatus;
  whatsAppOptIn: boolean;
  whatsAppOptInAt: string | null;
  whatsAppOptOutAt: string | null;
  createdAt: string;
  updatedAt: string;
  modalities: StudentDetailModality[];
  subscription: {
    id: string;
    planId: string;
    planName: string;
    monthlyPrice: number;
    dueDay: number;
    startDate: string;
    status: string;
  } | null;
  classes: {
    classGroupId: string;
    className: string;
    modalityName: string;
    color: string;
    enrolledAt: string;
  }[];
}

export interface StudentPayload {
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  address: string | null;
  guardianName: string | null;
  guardianPhone: string | null;
  notes: string | null;
  whatsAppOptIn: boolean;
  status: StudentStatus;
  planId: string | null;
  dueDay: number | null;
  planStartDate: string | null;
  modalities: { modalityId: string; graduation: string | null }[];
}

/* -------------------------------------------------------------------------- */
/* Turmas                                                                     */
/* -------------------------------------------------------------------------- */

export type DayName = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';
export type DayValue = DayName | number;

export interface ClassSchedule {
  id?: string;
  dayOfWeek: DayName;
  startTime: string;
  endTime: string;
}

export interface ClassSchedulePayload {
  dayOfWeek: number;
  startTime: string;
  endTime: string;
}

export interface ClassListItem {
  id: string;
  name: string;
  modalityId: string;
  modalityName: string;
  modalityColor: string;
  modalityType: ModalityType;
  instructorId: string | null;
  instructorName: string | null;
  capacity: number;
  enrolledCount: number;
  room: string | null;
  notes: string | null;
  isActive: boolean;
  schedules: ClassSchedule[];
  createdAt: string;
}

export interface ClassEnrolledStudent {
  studentId: string;
  fullName: string;
  phone: string;
  status: StudentStatus;
  enrolledAt: string;
  whatsAppOptIn: boolean;
}

export interface ClassDetail extends Omit<ClassListItem, 'instructorName'> {
  instructorName: string | null;
  students: ClassEnrolledStudent[];
}

export interface ClassPayload {
  name: string;
  modalityId: string;
  instructorId: string | null;
  capacity: number;
  room: string | null;
  notes: string | null;
  isActive: boolean;
  schedules: ClassSchedulePayload[];
}

/* -------------------------------------------------------------------------- */
/* Mensalidades e pagamentos                                                  */
/* -------------------------------------------------------------------------- */

export type InvoiceStatus = 'Pending' | 'Paid' | 'Overdue' | 'Cancelled';
export type PaymentMethod =
  | 'Pix'
  | 'CreditCard'
  | 'Boleto'
  | 'Cash'
  | 'BankTransfer'
  | 'CardInPerson'
  | 'Other'
  | 'Online';
export type PaymentSource = 'Online' | 'Manual';
export type PaymentStatus = 'Pending' | 'Confirmed' | 'Refunded' | 'Failed' | 'Cancelled';
export type WhatsAppMessageStatus = 'Queued' | 'Sent' | 'Delivered' | 'Read' | 'Failed' | 'Cancelled';
export type WhatsAppTrigger = 'Automatic' | 'Manual';

export interface CheckoutInfo {
  paymentId: string;
  checkoutId: string | null;
  provider: string | null;
  status: PaymentStatus;
  checkoutUrl: string | null;
  publicUrl: string | null;
  expiresAt: string | null;
  createdAt: string;
}

export interface ConfirmedPaymentInfo {
  id: string;
  method: PaymentMethod;
  source: PaymentSource;
  paidAt: string | null;
  amount: number;
  providerPaymentId: string | null;
}

export interface InvoiceListItem {
  id: string;
  studentId: string;
  studentName: string;
  studentPhone: string;
  whatsAppOptIn: boolean;
  planName: string;
  referenceMonth: string;
  dueDate: string;
  amount: number;
  status: InvoiceStatus;
  daysOverdue: number;
  paidAt: string | null;
  paymentMethod: PaymentMethod | null;
  createdAt: string;
  activeCheckout: CheckoutInfo | null;
  confirmedPayment: ConfirmedPaymentInfo | null;
  remindersCount: number;
  lastReminderAt: string | null;
  lastReminderStatus: WhatsAppMessageStatus | null;
}

export interface PaymentItem {
  id: string;
  amount: number;
  method: PaymentMethod;
  source: PaymentSource;
  status: PaymentStatus;
  provider: string | null;
  providerCheckoutId: string | null;
  providerPaymentId: string | null;
  checkoutUrl: string | null;
  publicUrl: string | null;
  expiresAt: string | null;
  paidAt: string | null;
  createdAt: string;
  notes: string | null;
}

export interface WhatsAppMessageItem {
  id: string;
  phone: string;
  trigger: WhatsAppTrigger;
  status: WhatsAppMessageStatus;
  providerMessageId: string | null;
  errorMessage: string | null;
  attemptCount: number;
  createdAt: string;
  sentAt: string | null;
  deliveredAt: string | null;
  readAt: string | null;
  failedAt: string | null;
}

export interface InvoiceDetail extends InvoiceListItem {
  notes: string | null;
  payments: PaymentItem[];
  whatsAppMessages: WhatsAppMessageItem[];
}

export interface InvoiceSummary {
  referenceMonth: string;
  totalOpen: number;
  overdueCount: number;
  overdueAmount: number;
  pendingCount: number;
  pendingAmount: number;
  paidThisMonthCount: number;
  paidThisMonthAmount: number;
}

export interface GenerateInvoicesResult {
  message: string;
  referenceMonth: string;
  created: number;
  skipped: number;
  eligible: number;
}

/* -------------------------------------------------------------------------- */
/* Dashboard                                                                  */
/* -------------------------------------------------------------------------- */

export interface DashboardData {
  today: string;
  activeStudents: number;
  activeClasses: number;
  receivedThisMonth: number;
  overdueCount: number;
  overdueAmount: number;
  monthlyRevenue: { month: string; received: number }[];
  todaysClasses: {
    classId: string;
    name: string;
    modalityName: string;
    color: string;
    instructorName: string | null;
    room: string | null;
    startTime: string;
    endTime: string;
    enrolledCount: number;
    capacity: number;
  }[];
  recentPayments: {
    id: string;
    studentName: string;
    amount: number;
    method: PaymentMethod;
    source: PaymentSource;
    paidAt: string;
  }[];
  overdueInvoices: {
    id: string;
    studentId: string;
    studentName: string;
    studentPhone: string;
    referenceMonth: string;
    dueDate: string;
    amount: number;
    daysOverdue: number;
    whatsAppOptIn: boolean;
  }[];
  whatsApp: {
    remindersThisMonth: number;
    deliveredThisMonth: number;
    configured: boolean;
  };
}

/* -------------------------------------------------------------------------- */
/* Configurações, usuários e auditoria                                        */
/* -------------------------------------------------------------------------- */

export interface GymSettings {
  id: number;
  name: string;
  legalName: string | null;
  document: string | null;
  phone: string | null;
  email: string | null;
  address: string | null;
  city: string | null;
  state: string | null;
  zipCode: string | null;
  defaultDueDay: number;
  updatedAt: string;
}

export interface WhatsAppSettings {
  enabled: boolean;
  templateName: string;
  templateLanguage: string;
  reminderDays: number[];
  maxRemindersPerInvoice: number;
  sendWindowStart: string;
  sendWindowEnd: string;
  sendWeekdaysOnly: boolean;
  updatedAt: string;
  integrationConfigured: boolean;
  paymentsConfigured: boolean;
  webhookUrl: string;
  publicPaymentBaseUrl: string;
  apiVersion: string;
  phoneNumberIdConfigured: boolean;
  accessTokenConfigured: boolean;
  appSecretConfigured: boolean;
  webhookVerifyTokenConfigured: boolean;
}

export interface WhatsAppConnectionResult {
  connected: boolean;
  displayPhoneNumber: string | null;
  verifiedName: string | null;
  error: string | null;
}

export interface PaymentSettings {
  provider: string;
  configured: boolean;
  environment: 'sandbox' | 'production';
  webhookTokenConfigured: boolean;
  webhookUrl: string;
  checkoutExpiryMinutes: number;
}

export interface UserItem {
  id: string;
  fullName: string;
  email: string;
  role: Role;
  isActive: boolean;
  mustChangePassword: boolean;
  createdAt: string;
}

export interface AuditLogItem {
  id: number;
  userName: string | null;
  action: string;
  entityType: string;
  entityId: string;
  timestamp: string;
  ipAddress: string | null;
}

export interface MessageResponse {
  message: string;
}
