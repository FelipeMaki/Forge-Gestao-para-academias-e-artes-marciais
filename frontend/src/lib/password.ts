export interface PasswordCheck {
  id: string;
  label: string;
  ok: boolean;
}

/**
 * Mirrors the ASP.NET Identity password policy configured on the API:
 * minimum 12 characters, upper/lower case, digit, symbol and at least 5 unique characters.
 */
export function evaluatePassword(password: string): { checks: PasswordCheck[]; valid: boolean } {
  const unique = new Set(password).size;
  const checks: PasswordCheck[] = [
    { id: 'length', label: 'Pelo menos 12 caracteres', ok: password.length >= 12 },
    { id: 'upper', label: 'Uma letra maiúscula', ok: /[A-Z]/.test(password) },
    { id: 'lower', label: 'Uma letra minúscula', ok: /[a-z]/.test(password) },
    { id: 'digit', label: 'Um número', ok: /\d/.test(password) },
    { id: 'symbol', label: 'Um caractere especial (!@#$%…)', ok: /[^A-Za-z0-9\s]/.test(password) },
    { id: 'unique', label: 'Pelo menos 5 caracteres diferentes', ok: unique >= 5 },
  ];
  return { checks, valid: checks.every((check) => check.ok) };
}

const UPPER = 'ABCDEFGHJKLMNPQRSTUVWXYZ';
const LOWER = 'abcdefghijkmnopqrstuvwxyz';
const DIGITS = '23456789';
const SYMBOLS = '!@#$%&*?+-=';

function pick(chars: string, random: Uint32Array, index: number): string {
  return chars[random[index] % chars.length];
}

/** Generates a cryptographically random password that satisfies the API policy. */
export function generateStrongPassword(length = 16): string {
  const safeLength = Math.max(12, Math.min(64, length));
  const all = UPPER + LOWER + DIGITS + SYMBOLS;
  const random = new Uint32Array(safeLength);
  crypto.getRandomValues(random);

  const chars: string[] = [pick(UPPER, random, 0), pick(LOWER, random, 1), pick(DIGITS, random, 2), pick(SYMBOLS, random, 3)];
  for (let i = chars.length; i < safeLength; i++) {
    chars.push(pick(all, random, i));
  }

  for (let i = chars.length - 1; i > 0; i--) {
    const j = random[i] % (i + 1);
    [chars[i], chars[j]] = [chars[j], chars[i]];
  }

  return chars.join('');
}
