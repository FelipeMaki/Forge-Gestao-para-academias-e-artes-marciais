import { useQuery } from '@tanstack/react-query';
import { AlertTriangle, Check, Copy, CreditCard, ShieldCheck, Webhook, X } from 'lucide-react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { copyToClipboard } from '../../lib/clipboard';
import { cn } from '../../lib/format';
import type { PaymentSettings } from '../../lib/types';
import { Badge, Card, CardHeader, ErrorState, Spinner } from '../ui';

function formatExpiry(minutes: number): string {
  if (minutes >= 60 && minutes % 60 === 0) {
    const hours = minutes / 60;
    return `${hours} ${hours === 1 ? 'hora' : 'horas'} (${minutes} minutos)`;
  }
  return `${minutes} ${minutes === 1 ? 'minuto' : 'minutos'}`;
}

function StatusRow({ ok, label, detail, okText = 'OK' }: { ok: boolean; label: string; detail: string; okText?: string }) {
  return (
    <li className="flex items-start gap-3 px-5 py-3.5">
      <span
        className={cn(
          'mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full',
          ok ? 'bg-success-100 text-success-700' : 'bg-cream-200 text-ink-400',
        )}
      >
        {ok ? <Check className="h-3.5 w-3.5" strokeWidth={3} /> : <X className="h-3.5 w-3.5" strokeWidth={3} />}
      </span>
      <div className="min-w-0 flex-1">
        <p className="text-[13px] font-semibold text-ink-800">{label}</p>
        <p className="mt-0.5 text-[11.5px] leading-relaxed text-ink-400">{detail}</p>
      </div>
      <Badge tone={ok ? 'success' : 'warn'}>{ok ? okText : 'Pendente'}</Badge>
    </li>
  );
}

function EnvVar({ name, example, description }: { name: string; example: string; description: string }) {
  return (
    <li className="rounded-xl border border-cream-200 bg-cream-50/70 px-3.5 py-3">
      <code className="font-mono text-[12px] font-semibold text-flame-700">{name}</code>
      <p className="mt-1 text-xs leading-relaxed text-ink-500">{description}</p>
      <p className="mt-1.5 break-all font-mono text-[11px] text-ink-400">{example}</p>
    </li>
  );
}

export function PaymentsSection() {
  const query = useQuery({
    queryKey: ['settings-payments'],
    queryFn: () => api<PaymentSettings>('/api/settings/payments'),
  });

  const copyWebhook = async () => {
    if (!query.data) return;
    const ok = await copyToClipboard(query.data.webhookUrl);
    if (ok) toast.success('URL do webhook copiada para a área de transferência.');
    else toast.error('Não foi possível copiar. Selecione o texto e copie manualmente.');
  };

  if (query.isLoading) {
    return (
      <Card className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
        <Spinner /> Carregando configurações de pagamentos…
      </Card>
    );
  }
  if (query.isError) {
    return <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />;
  }

  const data = query.data;
  if (!data) return null;

  const isProduction = data.environment === 'production';
  const usesLocalhost = /localhost|127\.0\.0\.1/i.test(data.webhookUrl);

  return (
    <div className="grid gap-6 xl:grid-cols-[1.5fr_1fr]">
      <div className="space-y-6">
        <Card>
          <CardHeader
            title="Pagamentos online — Asaas"
            description="Checkout hospedado com Pix e cartão de crédito. Os segredos ficam somente nas variáveis de ambiente da API e nunca são exibidos aqui."
            icon={CreditCard}
            action={
              <Badge tone={isProduction ? 'success' : 'warn'} dot>
                {isProduction ? 'Produção' : 'Sandbox'}
              </Badge>
            }
          />

          {!data.configured ? (
            <div className="mx-5 mt-5 flex items-start gap-2.5 rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-3 text-xs leading-relaxed text-warn-700">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
              <div>
                <p className="font-semibold">Pagamentos online ainda não configurados</p>
                <p className="mt-0.5">
                  Preencha <code className="font-mono">ASAAS_API_KEY</code> e <code className="font-mono">ASAAS_BASE_URL</code> no
                  arquivo <code className="font-mono">.env</code> da API e reinicie os containers. Enquanto isso, os pagamentos
                  presenciais continuam funcionando normalmente.
                </p>
              </div>
            </div>
          ) : null}

          <ul className="mt-3 divide-y divide-cream-200">
            <li className="flex items-center gap-3 px-5 py-3.5">
              <span className="mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-flame-100 text-flame-700">
                <CreditCard className="h-3.5 w-3.5" />
              </span>
              <div className="min-w-0 flex-1">
                <p className="text-[13px] font-semibold text-ink-800">Provedor de pagamentos</p>
                <p className="mt-0.5 text-[11.5px] leading-relaxed text-ink-400">
                  Adapter de checkout hospedado com Pix e cartão de crédito.
                </p>
              </div>
              <Badge tone="neutral">{data.provider}</Badge>
            </li>
            <StatusRow
              ok={data.configured}
              label="Credenciais da API configuradas"
              detail={
                data.configured
                  ? `Chave de API e URL base presentes no ambiente (${data.environment === 'production' ? 'produção' : 'sandbox'}).`
                  : 'Defina ASAAS_API_KEY e ASAAS_BASE_URL no .env da API.'
              }
              okText="Configurado"
            />
            <StatusRow
              ok={data.webhookTokenConfigured}
              label="Token do webhook (ASAAS_WEBHOOK_TOKEN)"
              detail="A API só aceita webhooks cujo cabeçalho asaas-access-token corresponda a este valor."
              okText="Configurado"
            />
            <li className="flex items-center gap-3 px-5 py-3.5">
              <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-cream-200 text-ink-500">
                <ShieldCheck className="h-3.5 w-3.5" />
              </span>
              <div className="min-w-0 flex-1">
                <p className="text-[13px] font-semibold text-ink-800">Validade do link de pagamento</p>
                <p className="mt-0.5 text-[11.5px] leading-relaxed text-ink-400">
                  Definida por PAYMENT_CHECKOUT_EXPIRY_MINUTES. Após expirar, gere um novo link nos detalhes da mensalidade.
                </p>
              </div>
              <Badge tone="neutral">{formatExpiry(data.checkoutExpiryMinutes)}</Badge>
            </li>
          </ul>

          <div className="space-y-4 border-t border-cream-200 p-5">
            <div>
              <p className="mb-1.5 flex items-center gap-1.5 text-[13px] font-semibold text-ink-700">
                <Webhook className="h-4 w-4 text-ink-400" /> URL do webhook de pagamentos
              </p>
              <div className="flex items-center gap-1.5">
                <input
                  readOnly
                  value={data.webhookUrl}
                  aria-label="URL do webhook de pagamentos"
                  onFocus={(event) => event.currentTarget.select()}
                  className="h-9 min-w-0 flex-1 rounded-lg border border-cream-300 bg-cream-50 px-2.5 font-mono text-[11.5px] text-ink-700"
                />
                <button
                  type="button"
                  onClick={() => void copyWebhook()}
                  title="Copiar URL do webhook"
                  aria-label="Copiar URL do webhook de pagamentos"
                  className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-cream-300 bg-white text-ink-500 transition-colors hover:bg-cream-50 hover:text-ink-900"
                >
                  <Copy className="h-4 w-4" />
                </button>
              </div>
              <p className="mt-1.5 text-[11.5px] leading-relaxed text-ink-400">
                Cadastre esta URL no Asaas em <strong className="font-semibold text-ink-600">Integrações → Webhooks</strong>, informe o
                mesmo token de <code className="font-mono">ASAAS_WEBHOOK_TOKEN</code> e selecione os eventos de checkout e cobrança
                (CHECKOUT_PAID, CHECKOUT_CANCELED, CHECKOUT_EXPIRED, PAYMENT_RECEIVED, PAYMENT_CONFIRMED, PAYMENT_REFUNDED,
                PAYMENT_DELETED, PAYMENT_CANCELLED).
              </p>
            </div>

            {usesLocalhost ? (
              <div className="flex items-start gap-2.5 rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-2.5 text-xs leading-relaxed text-warn-700">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>
                  A URL atual usa endereço local. O Asaas precisa de uma URL pública HTTPS para enviar os webhooks — ajuste{' '}
                  <code className="font-mono">PUBLIC_APP_URL</code> ao publicar a aplicação.
                </span>
              </div>
            ) : null}

            <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3 text-xs leading-relaxed text-ink-500">
              <p className="font-semibold text-ink-800">Como o checkout funciona</p>
              <p className="mt-1">
                O Forge cria uma cobrança e um checkout hospedado no Asaas para cada mensalidade em aberto. O aluno paga via Pix ou
                cartão na página do Asaas e é redirecionado de volta para{' '}
                <code className="break-all font-mono text-ink-600">/mensalidades?pagamento=sucesso</code>. A confirmação chega pelo
                webhook e também é reconciliada periodicamente pela API.
              </p>
            </div>
          </div>
        </Card>
      </div>

      <div className="space-y-6">
        <Card>
          <CardHeader
            title="Variáveis de ambiente"
            description="Configure no arquivo .env ao lado do docker-compose.yml e reinicie com docker compose up -d."
            icon={Webhook}
          />
          <ul className="space-y-2.5 p-5">
            <EnvVar
              name="PAYMENT_PROVIDER"
              example="Asaas"
              description="Provedor de pagamentos online ativo. O adapter disponível é o Asaas Checkout."
            />
            <EnvVar
              name="ASAAS_API_KEY"
              example="sua_chave_de_api_asaas"
              description="Chave de API gerada no painel do Asaas em Integrações → Chaves de API. Use a chave do sandbox durante os testes."
            />
            <EnvVar
              name="ASAAS_BASE_URL"
              example="sandbox: https://api-sandbox.asaas.com/v3 · produção: https://api.asaas.com/v3"
              description="URL base da API do Asaas. A presença de sandbox na URL define o ambiente como Sandbox."
            />
            <EnvVar
              name="ASAAS_WEBHOOK_TOKEN"
              example="um_token_longo_e_aleatorio"
              description="Token enviado pelo Asaas no cabeçalho asaas-access-token. A API rejeita webhooks sem correspondência."
            />
            <EnvVar
              name="PAYMENT_CHECKOUT_EXPIRY_MINUTES"
              example="1440"
              description="Validade do link de pagamento em minutos. O padrão de 1440 minutos equivale a 24 horas."
            />
            <EnvVar
              name="PUBLIC_APP_URL"
              example="https://forge.suaacademia.com.br"
              description="URL pública HTTPS da aplicação. É usada nos links de retorno do checkout, no link público de pagamento e nos webhooks."
            />
          </ul>
        </Card>

        <Card className="relative overflow-hidden border-ink-900 bg-ink-900 bg-grid-dark text-cream-50">
          <div aria-hidden className="pointer-events-none absolute -right-10 -top-16 h-44 w-44 rounded-full bg-flame-500/25 blur-2xl" />
          <div className="relative p-5">
            <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-400">Passo a passo</p>
            <h2 className="mt-1 font-display text-2xl font-semibold tracking-wide">Ativar o Asaas Checkout</h2>
            <ol className="mt-4 space-y-3 text-xs leading-relaxed text-cream-300">
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">1</span>
                <span>
                  Crie uma conta no Asaas (comece pelo ambiente sandbox em{' '}
                  <span className="font-mono text-cream-100">sandbox.asaas.com</span>) e gere uma chave de API em Integrações →
                  Chaves de API.
                </span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">2</span>
                <span>
                  Preencha <code className="font-mono text-cream-100">ASAAS_API_KEY</code>,{' '}
                  <code className="font-mono text-cream-100">ASAAS_BASE_URL</code> (sandbox ou produção) e{' '}
                  <code className="font-mono text-cream-100">ASAAS_WEBHOOK_TOKEN</code> no <code className="font-mono text-cream-100">.env</code>.
                </span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">3</span>
                <span>
                  Publique a aplicação em uma URL HTTPS e ajuste <code className="font-mono text-cream-100">PUBLIC_APP_URL</code>, depois
                  reinicie os containers com <code className="font-mono text-cream-100">docker compose up -d --build</code>.
                </span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">4</span>
                <span>Cadastre a URL do webhook e os eventos no painel do Asaas, usando o mesmo token configurado no ambiente.</span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">5</span>
                <span>
                  Em Mensalidades, abra uma cobrança em aberto, clique em <strong className="font-semibold text-cream-100">Gerar link Pix ou cartão</strong> e
                  simule o pagamento no sandbox para validar a confirmação automática.
                </span>
              </li>
            </ol>
            <p className="mt-4 border-t border-white/[0.08] pt-3.5 text-[11px] leading-relaxed text-cream-400">
              Documentação oficial: <span className="font-mono text-cream-200">docs.asaas.com</span> · Nenhum dado de cartão passa pelos
              servidores do Forge: o pagamento acontece no checkout hospedado do Asaas.
            </p>
          </div>
        </Card>
      </div>
    </div>
  );
}
