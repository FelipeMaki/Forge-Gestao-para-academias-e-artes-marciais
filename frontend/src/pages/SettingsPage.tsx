import {
  Building2,
  CreditCard,
  Dumbbell,
  MessageCircle,
  ScrollText,
  Tags,
  UserRound,
  Users,
  type LucideIcon,
} from 'lucide-react';
import { useSearchParams } from 'react-router-dom';
import { AuditSection } from '../components/settings/AuditSection';
import { GymSettingsSection } from '../components/settings/GymSettingsSection';
import { InstructorsSection } from '../components/settings/InstructorsSection';
import { ModalitiesSection } from '../components/settings/ModalitiesSection';
import { PaymentsSection } from '../components/settings/PaymentsSection';
import { PlansSection } from '../components/settings/PlansSection';
import { TeamSection } from '../components/settings/TeamSection';
import { WhatsAppSection } from '../components/settings/WhatsAppSection';
import { PageHeader } from '../components/ui';
import { cn } from '../lib/format';

interface SettingsSectionDef {
  id: string;
  label: string;
  icon: LucideIcon;
}

const SECTIONS: SettingsSectionDef[] = [
  { id: 'academia', label: 'Academia', icon: Building2 },
  { id: 'modalidades', label: 'Modalidades', icon: Dumbbell },
  { id: 'planos', label: 'Planos', icon: Tags },
  { id: 'instrutores', label: 'Instrutores', icon: UserRound },
  { id: 'equipe', label: 'Equipe', icon: Users },
  { id: 'whatsapp', label: 'WhatsApp', icon: MessageCircle },
  { id: 'pagamentos', label: 'Pagamentos', icon: CreditCard },
  { id: 'auditoria', label: 'Auditoria', icon: ScrollText },
];

const DEFAULT_SECTION = 'academia';

export function SettingsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const requested = searchParams.get('secao') ?? DEFAULT_SECTION;
  const activeId = SECTIONS.some((section) => section.id === requested) ? requested : DEFAULT_SECTION;

  const selectSection = (id: string) => {
    if (id === activeId) return;
    const next = new URLSearchParams(searchParams);
    if (id === DEFAULT_SECTION) next.delete('secao');
    else next.set('secao', id);
    setSearchParams(next, { replace: true });
  };

  return (
    <div className="animate-fade-in">
      <PageHeader
        eyebrow="Administração"
        title="Configurações"
        subtitle="Dados da academia, catálogo de modalidades, planos e instrutores, equipe, integrações de pagamento e WhatsApp, além da trilha de auditoria."
      />

      <nav
        aria-label="Seções de configurações"
        className="mb-6 flex flex-wrap gap-1.5 rounded-2xl border border-cream-200 bg-white p-1.5 shadow-card"
      >
        {SECTIONS.map((section) => {
          const active = section.id === activeId;
          return (
            <button
              key={section.id}
              type="button"
              aria-current={active ? 'page' : undefined}
              onClick={() => selectSection(section.id)}
              className={cn(
                'inline-flex items-center gap-2 rounded-xl px-3.5 py-2 text-[13px] font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flame-500/50',
                active
                  ? 'bg-ink-900 text-cream-50 shadow-sm'
                  : 'text-ink-600 hover:bg-cream-100 hover:text-ink-900',
              )}
            >
              <section.icon className={cn('h-4 w-4 shrink-0', active ? 'text-flame-400' : 'text-ink-400')} />
              {section.label}
            </button>
          );
        })}
      </nav>

      <div key={activeId} className="animate-fade-in">
        {activeId === 'modalidades' ? (
          <ModalitiesSection />
        ) : activeId === 'planos' ? (
          <PlansSection />
        ) : activeId === 'instrutores' ? (
          <InstructorsSection />
        ) : activeId === 'equipe' ? (
          <TeamSection />
        ) : activeId === 'whatsapp' ? (
          <WhatsAppSection />
        ) : activeId === 'pagamentos' ? (
          <PaymentsSection />
        ) : activeId === 'auditoria' ? (
          <AuditSection />
        ) : (
          <GymSettingsSection />
        )}
      </div>
    </div>
  );
}
