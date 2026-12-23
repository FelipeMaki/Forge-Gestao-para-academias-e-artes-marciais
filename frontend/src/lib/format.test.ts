import { describe, expect, it } from 'vitest';
import {
  dayOfWeekIndex,
  firstName,
  formatActionLabel,
  formatCurrency,
  formatPhone,
  formatReferenceMonth,
  formatSchedule,
  initials,
  parseCurrencyInput,
  scheduleSummary,
} from './format';

describe('format helpers', () => {
  it('formats BRL currency in pt-BR', () => {
    expect(formatCurrency(129.9)).toContain('129,90');
    expect(formatCurrency(129.9)).toContain('R$');
    expect(formatCurrency(null)).toContain('0,00');
    expect(formatCurrency(undefined)).toContain('0,00');
  });

  it('parses currency inputs typed in pt-BR', () => {
    expect(parseCurrencyInput('R$ 1.234,56')).toBeCloseTo(1234.56);
    expect(parseCurrencyInput('129,90')).toBeCloseTo(129.9);
    expect(parseCurrencyInput('abc')).toBe(0);
  });

  it('formats reference months', () => {
    expect(formatReferenceMonth('2026-07')).toBe('jul/26');
    expect(formatReferenceMonth('2026-12')).toBe('dez/26');
    expect(formatReferenceMonth(null)).toBe('—');
    expect(formatReferenceMonth('invalido')).toBe('invalido');
  });

  it('formats Brazilian phone numbers with or without country code', () => {
    expect(formatPhone('5511987654321')).toBe('(11) 98765-4321');
    expect(formatPhone('(11) 3456-7890')).toBe('(11) 3456-7890');
    expect(formatPhone(null)).toBe('—');
    expect(formatPhone('123')).toBe('123');
  });

  it('derives initials and first name', () => {
    expect(initials('Maria Oliveira Souza')).toBe('MO');
    expect(initials('  ana ')).toBe('A');
    expect(firstName(' João da Silva ')).toBe('João');
  });

  it('maps API day-of-week enum names and numbers to agenda indexes', () => {
    expect(dayOfWeekIndex('Sunday')).toBe(0);
    expect(dayOfWeekIndex('Monday')).toBe(1);
    expect(dayOfWeekIndex('Wednesday')).toBe(3);
    expect(dayOfWeekIndex('Saturday')).toBe(6);
    expect(dayOfWeekIndex(5)).toBe(5);
    expect(dayOfWeekIndex('2')).toBe(2);
    expect(dayOfWeekIndex('Funday')).toBe(-1);
  });

  it('formats schedule entries returned with string day names', () => {
    expect(formatSchedule({ dayOfWeek: 'Monday', startTime: '18:00', endTime: '19:30' })).toBe('Seg 18:00–19:30');
    expect(formatSchedule({ dayOfWeek: 3, startTime: '07:00', endTime: '08:00' })).toBe('Qua 07:00–08:00');
  });

  it('summarizes schedules sorted by day and start time', () => {
    const summary = scheduleSummary([
      { dayOfWeek: 'Wednesday', startTime: '19:00', endTime: '20:00' },
      { dayOfWeek: 'Monday', startTime: '18:00', endTime: '19:00' },
      { dayOfWeek: 'Monday', startTime: '07:00', endTime: '08:00' },
    ]);
    expect(summary).toBe('Seg 07:00–08:00 · Seg 18:00–19:00 · Qua 19:00–20:00');
    expect(scheduleSummary([])).toBe('Sem horários');
  });

  it('maps audit actions to friendly Portuguese labels', () => {
    expect(formatActionLabel('payment.undo')).toBe('Pagamento desfeito');
    expect(formatActionLabel('settings.billing_update')).toBe('Configurações de cobrança atualizadas');
    expect(formatActionLabel('whatsapp.opt_out')).toBe('Aluno descadastrado do WhatsApp');
    expect(formatActionLabel('custom.someAction')).toBe('Custom some Action');
  });
});
