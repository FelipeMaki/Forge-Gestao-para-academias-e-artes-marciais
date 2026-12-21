import { useId } from 'react';
import { cn } from '../lib/format';

interface ForgeMarkProps {
  className?: string;
}

/** Anvil + spark mark: the forge where routines become results. */
export function ForgeMark({ className }: ForgeMarkProps) {
  const id = useId().replace(/:/g, '');
  return (
    <svg viewBox="0 0 48 48" role="img" aria-label="Forge" className={cn('h-10 w-10', className)}>
      <defs>
        <linearGradient id={`${id}-flame`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stopColor="#ffb000" />
          <stop offset="55%" stopColor="#f25a1c" />
          <stop offset="100%" stopColor="#b73609" />
        </linearGradient>
      </defs>
      <rect x="1" y="1" width="46" height="46" rx="12" fill="#14161a" />
      <rect x="1" y="1" width="46" height="46" rx="12" fill="none" stroke="rgba(255,255,255,0.08)" />
      {/* Bigorna */}
      <path
        d="M7.5 16.5h21.2l7.3 5.1-5.4 2.6-4.3-1.5c-.5 5.2-2.8 8.3-6.8 10.1h9.8v4.2H10.6v-4.2h6.6c2.6-1.6 3.9-3.9 4.1-7.5h-4.4c-4 0-6.6-1.6-9.4-4.6z"
        fill="#f6f4ef"
      />
      {/* Faísca */}
      <path
        d="M37.3 4.5c1.1 3.6 2.3 4.8 5.9 5.9-3.6 1.1-4.8 2.3-5.9 5.9-1.1-3.6-2.3-4.8-5.9-5.9 3.6-1.1 4.8-2.3 5.9-5.9z"
        fill={`url(#${id}-flame)`}
      />
      <circle cx="40.6" cy="19.4" r="1.5" fill="#ffb000" />
      <circle cx="33.3" cy="11.8" r="1" fill="#f25a1c" />
    </svg>
  );
}

interface ForgeLogoProps {
  variant?: 'light' | 'dark';
  size?: 'sm' | 'md' | 'lg';
  subtitle?: string;
  className?: string;
}

const sizes = {
  sm: { mark: 'h-8 w-8', word: 'text-2xl', sub: 'text-[10px]' },
  md: { mark: 'h-10 w-10', word: 'text-[32px]', sub: 'text-[11px]' },
  lg: { mark: 'h-14 w-14', word: 'text-5xl', sub: 'text-xs' },
};

export function ForgeLogo({ variant = 'dark', size = 'md', subtitle = 'Gestão de academia', className }: ForgeLogoProps) {
  const s = sizes[size];
  return (
    <div className={cn('flex items-center gap-3', className)}>
      <ForgeMark className={s.mark} />
      <div className="leading-none">
        <div
          className={cn(
            'font-display font-bold uppercase tracking-[0.08em]',
            s.word,
            variant === 'light' ? 'text-cream-50' : 'text-ink-900',
          )}
        >
          Forge
        </div>
        {subtitle ? (
          <div
            className={cn(
              'mt-1 font-medium uppercase tracking-[0.22em]',
              s.sub,
              variant === 'light' ? 'text-cream-400' : 'text-ink-400',
            )}
          >
            {subtitle}
          </div>
        ) : null}
      </div>
    </div>
  );
}
