import { Check, Eye, EyeOff, X } from 'lucide-react';
import { useState } from 'react';
import { cn } from '../lib/format';
import { evaluatePassword, type PasswordCheck } from '../lib/password';
import { Input } from './ui';

interface PasswordFieldProps {
  id: string;
  value: string;
  onChange: (value: string) => void;
  placeholder?: string;
  autoComplete?: string;
  disabled?: boolean;
  invalid?: boolean;
  onEnter?: () => void;
}

export function PasswordField({
  id,
  value,
  onChange,
  placeholder,
  autoComplete = 'current-password',
  disabled,
  invalid,
  onEnter,
}: PasswordFieldProps) {
  const [visible, setVisible] = useState(false);
  return (
    <div className="relative">
      <Input
        id={id}
        type={visible ? 'text' : 'password'}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        placeholder={placeholder}
        autoComplete={autoComplete}
        disabled={disabled}
        aria-invalid={invalid || undefined}
        className={cn('pr-11', invalid && 'border-danger-500 focus:border-danger-500 focus:ring-danger-500/20')}
        onKeyDown={(event) => {
          if (event.key === 'Enter' && onEnter) onEnter();
        }}
      />
      <button
        type="button"
        tabIndex={-1}
        onClick={() => setVisible((current) => !current)}
        aria-label={visible ? 'Ocultar senha' : 'Mostrar senha'}
        className="absolute inset-y-0 right-0 flex w-10 items-center justify-center rounded-r-xl text-ink-400 transition-colors hover:text-ink-700"
      >
        {visible ? <EyeOff className="h-[18px] w-[18px]" /> : <Eye className="h-[18px] w-[18px]" />}
      </button>
    </div>
  );
}

export function PasswordChecklist({
  password,
  checks,
  className,
  compact = false,
}: {
  password?: string;
  checks?: PasswordCheck[];
  className?: string;
  compact?: boolean;
}) {
  const list = checks ?? evaluatePassword(password ?? '').checks;
  return (
    <ul className={cn('grid gap-x-4 gap-y-1.5', compact ? 'sm:grid-cols-2' : 'grid-cols-1', className)}>
      {list.map((check) => (
        <li
          key={check.id}
          className={cn(
            'flex items-center gap-2 text-xs transition-colors',
            check.ok ? 'font-medium text-success-700' : 'text-ink-400',
          )}
        >
          <span
            className={cn(
              'flex h-4 w-4 shrink-0 items-center justify-center rounded-full',
              check.ok ? 'bg-success-100 text-success-700' : 'bg-cream-200 text-ink-400',
            )}
          >
            {check.ok ? <Check className="h-3 w-3" strokeWidth={3} /> : <X className="h-2.5 w-2.5" strokeWidth={3} />}
          </span>
          {check.label}
        </li>
      ))}
    </ul>
  );
}
