import { useQuery } from '@tanstack/react-query';
import { Globe, RefreshCw, ScrollText, UserRound } from 'lucide-react';
import { api } from '../../lib/api';
import { formatActionLabel, formatDateTime, initials } from '../../lib/format';
import type { AuditLogItem } from '../../lib/types';
import { Badge, Button, Card, CardHeader, EmptyState, ErrorState, Spinner } from '../ui';

function shortEntityId(value: string): string {
  return value.length > 12 ? `${value.slice(0, 8)}…` : value;
}

export function AuditSection() {
  const query = useQuery({
    queryKey: ['audit'],
    queryFn: () => api<AuditLogItem[]>('/api/audit?limit=100'),
  });

  const items = query.data ?? [];

  return (
    <Card>
      <CardHeader
        title="Auditoria"
        description="Registro das ações sensíveis realizadas no sistema, com usuário, data/hora e IP de origem."
        icon={ScrollText}
        action={
          <Button
            variant="secondary"
            size="sm"
            icon={RefreshCw}
            loading={query.isFetching && !query.isLoading}
            onClick={() => void query.refetch()}
          >
            Atualizar
          </Button>
        }
      />

      {query.isLoading ? (
        <div className="flex items-center justify-center gap-2 py-12 text-sm text-ink-400">
          <Spinner /> Carregando registros de auditoria…
        </div>
      ) : query.isError ? (
        <div className="p-5">
          <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />
        </div>
      ) : items.length === 0 ? (
        <EmptyState
          icon={ScrollText}
          title="Nenhum registro de auditoria"
          description="As ações realizadas no sistema — logins, cadastros, pagamentos, cancelamentos e configurações — aparecerão aqui."
        />
      ) : (
        <>
          {/* Tabela (desktop) */}
          <div className="hidden overflow-x-auto md:block">
            <table className="w-full text-left text-sm">
              <thead>
                <tr className="border-b border-cream-200 bg-cream-50/80 text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">
                  <th className="px-5 py-3">Data / hora</th>
                  <th className="px-4 py-3">Usuário</th>
                  <th className="px-4 py-3">Ação</th>
                  <th className="px-4 py-3">Entidade</th>
                  <th className="px-5 py-3">IP</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-cream-200">
                {items.map((item) => (
                  <tr key={item.id} className="transition-colors hover:bg-cream-50/70">
                    <td className="whitespace-nowrap px-5 py-3 text-[12.5px] text-ink-600">{formatDateTime(item.timestamp)}</td>
                    <td className="px-4 py-3">
                      <div className="flex items-center gap-2">
                        <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-ink-900 text-[10px] font-bold text-cream-50">
                          {item.userName ? initials(item.userName) : <UserRound className="h-3.5 w-3.5" />}
                        </span>
                        <span className="max-w-[180px] truncate text-[13px] font-medium text-ink-800">
                          {item.userName ?? 'Sistema'}
                        </span>
                      </div>
                    </td>
                    <td className="px-4 py-3">
                      <p className="text-[13px] font-semibold text-ink-800">{formatActionLabel(item.action)}</p>
                      <p className="font-mono text-[11px] text-ink-400">{item.action}</p>
                    </td>
                    <td className="px-4 py-3">
                      <Badge tone="neutral">{item.entityType}</Badge>
                      <p className="mt-1 font-mono text-[11px] text-ink-400" title={item.entityId}>
                        {shortEntityId(item.entityId)}
                      </p>
                    </td>
                    <td className="whitespace-nowrap px-5 py-3">
                      {item.ipAddress ? (
                        <span className="inline-flex items-center gap-1.5 font-mono text-[11.5px] text-ink-500">
                          <Globe className="h-3.5 w-3.5 text-ink-400" /> {item.ipAddress}
                        </span>
                      ) : (
                        <span className="text-xs text-ink-400">—</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          {/* Cards (mobile/tablet) */}
          <ul className="divide-y divide-cream-200 md:hidden">
            {items.map((item) => (
              <li key={item.id} className="px-5 py-4">
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <p className="text-sm font-semibold text-ink-900">{formatActionLabel(item.action)}</p>
                    <p className="mt-0.5 font-mono text-[11px] text-ink-400">{item.action}</p>
                  </div>
                  <span className="shrink-0 text-[11.5px] text-ink-400">{formatDateTime(item.timestamp)}</span>
                </div>
                <div className="mt-2.5 flex flex-wrap items-center gap-x-3 gap-y-1.5 text-[11.5px] text-ink-500">
                  <span className="inline-flex items-center gap-1.5">
                    <UserRound className="h-3.5 w-3.5 text-ink-400" /> {item.userName ?? 'Sistema'}
                  </span>
                  <span className="inline-flex items-center gap-1.5">
                    <Badge tone="neutral">{item.entityType}</Badge>
                    <span className="font-mono text-ink-400" title={item.entityId}>
                      {shortEntityId(item.entityId)}
                    </span>
                  </span>
                  {item.ipAddress ? (
                    <span className="inline-flex items-center gap-1.5 font-mono">
                      <Globe className="h-3.5 w-3.5 text-ink-400" /> {item.ipAddress}
                    </span>
                  ) : null}
                </div>
              </li>
            ))}
          </ul>

          <div className="border-t border-cream-200 px-5 py-3 text-[11.5px] text-ink-400">
            Exibindo os {items.length} registros mais recentes. Cada registro é gravado automaticamente pela API com dados
            complementares em JSONB.
          </div>
        </>
      )}
    </Card>
  );
}
