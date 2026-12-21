import { describe, expect, it } from 'vitest';
import { evaluatePassword, generateStrongPassword } from './password';

describe('password policy', () => {
  it('accepts a password with length, cases, digit, symbol and unique characters', () => {
    const result = evaluatePassword('Forge@Test2026!Admin');
    expect(result.valid).toBe(true);
    expect(result.checks.every((check) => check.ok)).toBe(true);
  });

  it('rejects weak passwords and points out every failed requirement', () => {
    const result = evaluatePassword('aaaaa');
    expect(result.valid).toBe(false);
    const failed = result.checks.filter((check) => !check.ok).map((check) => check.id);
    expect(failed).toEqual(expect.arrayContaining(['length', 'upper', 'digit', 'symbol']));
  });

  it('rejects a long password without a symbol', () => {
    const result = evaluatePassword('Forge2026Admin');
    expect(result.valid).toBe(false);
    expect(result.checks.find((check) => check.id === 'symbol')?.ok).toBe(false);
  });

  it('requires at least five distinct characters', () => {
    // Only four distinct characters (A, a, 1, !) even though every other rule passes.
    const repeated = evaluatePassword('Aaaaaaaa1!aa');
    expect(repeated.checks.find((check) => check.id === 'unique')?.ok).toBe(false);
    expect(repeated.valid).toBe(false);
    expect(evaluatePassword('Forge@Test2026!Admin').checks.find((check) => check.id === 'unique')?.ok).toBe(true);
  });

  it('generates strong passwords that satisfy the policy', () => {
    for (let i = 0; i < 40; i++) {
      const password = generateStrongPassword();
      expect(password).toHaveLength(16);
      expect(evaluatePassword(password).valid).toBe(true);
    }
  });

  it('clamps generated password length between 12 and 64', () => {
    expect(generateStrongPassword(4)).toHaveLength(12);
    expect(generateStrongPassword(200)).toHaveLength(64);
    expect(evaluatePassword(generateStrongPassword(12)).valid).toBe(true);
  });

  it('produces different passwords on each call', () => {
    const generated = new Set(Array.from({ length: 20 }, () => generateStrongPassword()));
    expect(generated.size).toBe(20);
  });
});
