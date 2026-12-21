import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Check, Clock, Copy, MessageCircle, PlugZap, Save, X } from 'lucide-react';
import { useMemo, useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { copyToClipboard } from '../../lib/clipboard';
import { cn, formatDateTime } from '../../lib/format';
import type { WhatsAppConnectionResult, WhatsAppSettings } from '../../lib/types';
import { Badge, Button, Card, CardHeader, ErrorState, Field, Input, Spinner, Switch } from '../ui';

interface UpdateWhatsAppPayload {
  enabled: boolean;
  templateName: string;
  templateLanguage: string;
  reminderDays: number[];
  maxRemindersPerInvoice: number;
  sendWindowStart: string;
  sendWindowEnd: string;
  sendWeekdaysOnly: boolean;
}

const PRESET_REMINDER_DAYS = [1, 2, 3, 5, 7, 10, 15, 30];

function parseReminderDays(text: string): { days: number[]; invalid: string[] } {
  const tokens = text
    .split(',')
    .map((part) => part.trim())
    .filter(Boolean);
  const days: number[] = [];
  const invalid: string[] = [];
  for (const token of tokens) {
    if (!/^\d+$/.test(token)) {
      invalid.push(token);
      continue;
    }
    const value = Number(token);
    if (value < 1 || value > 365) {
      invalid.push(token);
      continue;
    }
    if (!days.includes(value)) days.push(value);
  }
  days.sort((a, b) => a - b);
  return { days, invalid };
}

async function copyValue(value: string, successMessage: string): Promise<void> {
  const ok = await copyToClipboard(value);
  if (ok) toast.success(successMessage);
  else toast.error('Não foi possível copiar. Selecione o texto e copie manualmente.');
}

function StatusRow({ ok, label, detail }: { ok: boolean; label: string; detail: string }) {
  return (
    <li className="flex items-start gap-3 px-5 py-3">
      <span
        className={cn(
          'mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full',
          ok ? 'bg-success-100 text-success-700' : 'bg-cream-200 text-ink-400',
        )}
      >
        {ok ? <Check className="h-3.5 w-3.5" strokeWidth={3} /> : <X className="h-3.5 w-3.5" strokeWidth={3} />}
      </span>
      <div className="min-w-0 flex-1">
        <p className="break-words text-[13px] font-semibold text-ink-800">{label}</p>
        <p className="mt-0.5 text-[11.5px] leading-relaxed text-ink-400">{detail}</p>
      </div>
      <Badge tone={ok ? 'success' : 'neutral'}>{ok ? 'OK' : 'Pendente'}</Badge>
    </li>
  );
}

function CopyField({ label, value, ariaLabel, hint }: { label: string; value: string; ariaLabel: string; hint: string }) {
  return (
    <div>
      <p className="mb-1.5 text-[13px] font-semibold text-ink-700">{label}</p>
      <div className="flex items-center gap-1.5">
        <input
          readOnly
          value={value}
          aria-label={ariaLabel}
          onFocus={(event) => event.currentTarget.select()}
          className="h-9 min-w-0 flex-1 rounded-lg border border-cream-300 bg-cream-50 px-2.5 font-mono text-[11.5px] text-ink-700"
        />
        <button
          type="button"
          onClick={() => void copyValue(value, 'Link copiado para a área de transferência.')}
          title={`Copiar ${label.toLowerCase()}`}
          aria-label={`Copiar ${ariaLabel}`}
          className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-cream-300 bg-white text-ink-500 transition-colors hover:bg-cream-50 hover:text-ink-900"
        >
          <Copy className="h-4 w-4" />
        </button>
      </div>
      <p className="mt-1.5 text-[11.5px] leading-relaxed text-ink-400">{hint}</p>
    </div>
  );
}

export function WhatsAppSection() {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['settings-whatsapp'],
    queryFn: () => api<WhatsAppSettings>('/api/settings/whatsapp'),
  });

  const [loaded, setLoaded] = useState(false);
  const [enabled, setEnabled] = useState(false);
  const [templateName, setTemplateName] = useState('mensalidade_vencida');
  const [templateLanguage, setTemplateLanguage] = useState('pt_BR');
  const [daysText, setDaysText] = useState('1, 3, 7');
  const [maxReminders, setMaxReminders] = useState('3');
  const [windowStart, setWindowStart] = useState('09:00');
  const [windowEnd, setWindowEnd] = useState('18:00');
  const [weekdaysOnly, setWeekdaysOnly] = useState(true);
  const [formError, setFormError] = useState<string | null>(null);
  const [testResult, setTestResult] = useState<WhatsAppConnectionResult | null>(null);

  const parsed = useMemo(() => parseReminderDays(daysText), [daysText]);

  const saveMutation = useMutation({
    mutationFn: (payload: UpdateWhatsAppPayload) =>
      api<WhatsAppSettings>('/api/settings/whatsapp', { method: 'PUT', body: payload }),
    onSuccess: (data) => {
      toast.success('Configurações de WhatsApp salvas.');
      queryClient.setQueryData(['settings-whatsapp'], data);
      setLoaded(false);
      void queryClient.invalidateQueries({ queryKey: ['settings-whatsapp'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
    },
    onError: (error: Error) => setFormError(error.message),
  });

  const testMutation = useMutation({
    mutationFn: () => api<WhatsAppConnectionResult>('/api/settings/whatsapp/test', { method: 'POST' }),
    onSuccess: (result) => {
      setTestResult(result);
      if (result.connected) toast.success('Conexão com a API oficial do WhatsApp verificada.');
      else toast.error('Não foi possível conectar à API do WhatsApp.');
    },
    onError: (error: Error) => {
      setTestResult({ connected: false, displayPhoneNumber: null, verifiedName: null, error: error.message });
      toast.error(error.message);
    },
  });

  // Hydrate the form from the server once data arrives, and again after a save normalizes it
  // (adjust state during render).
  const data = query.data;
  if (data && !loaded) {
    setLoaded(true);
    setEnabled(data.enabled);
    setTemplateName(data.templateName);
    setTemplateLanguage(data.templateLanguage);
    setDaysText(data.reminderDays.join(', '));
    setMaxReminders(String(data.maxRemindersPerInvoice));
    setWindowStart(data.sendWindowStart);
    setWindowEnd(data.sendWindowEnd);
    setWeekdaysOnly(data.sendWeekdaysOnly);
  }

  const toggleDay = (day: number) => {
    const next = new Set(parsed.days);
    if (next.has(day)) next.delete(day);
    else next.add(day);
    setDaysText([...next].sort((a, b) => a - b).join(', '));
  };

  const submit = () => {
    setFormError(null);
    if (daysText.trim() === '') {
      setFormError('Informe pelo menos um dia de atraso para o envio automático.');
      return;
    }
    if (parsed.invalid.length > 0) {
      setFormError(
        `Dias inválidos: ${parsed.invalid.join(', ')}. Use números inteiros entre 1 e 365 separados por vírgula.`,
      );
      return;
    }
    if (parsed.days.length === 0) {
      setFormError('Informe pelo menos um dia de atraso para o envio automático.');
      return;
    }
    if (parsed.days.length > 10) {
      setFormError('Informe no máximo 10 dias de atraso.');
      return;
    }
    const template = templateName.trim().toLowerCase();
    if (!/^[a-z0-9_]{1,120}$/.test(template)) {
      setFormError('Nome do template inválido. Use apenas letras minúsculas, números e sublinhado (ex.: mensalidade_vencida).');
      return;
    }
    const language = templateLanguage.trim();
    if (!/^[a-z]{2}(_[A-Z]{2})?$/.test(language)) {
      setFormError('Idioma do template inválido. Exemplo: pt_BR.');
      return;
    }
    const max = Number(maxReminders);
    if (!Number.isInteger(max) || max < 1 || max > 10) {
      setFormError('O limite de lembretes por mensalidade deve ser um número inteiro entre 1 e 10.');
      return;
    }
    if (!windowStart || !windowEnd) {
      setFormError('Informe o início e o fim da janela de envio.');
      return;
    }
    if (windowStart >= windowEnd) {
      setFormError('O fim da janela de envio deve ser depois do início.');
      return;
    }

    saveMutation.mutate({
      enabled,
      templateName: template,
      templateLanguage: language,
      reminderDays: parsed.days,
      maxRemindersPerInvoice: max,
      sendWindowStart: windowStart,
      sendWindowEnd: windowEnd,
      sendWeekdaysOnly: weekdaysOnly,
    });
  };

  if (query.isLoading) {
    return (
      <Card className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
        <Spinner /> Carregando configurações de WhatsApp…
      </Card>
    );
  }
  if (query.isError) {
    return <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />;
  }

  if (!data) return null;

  const missing: string[] = [];
  if (!data.integrationConfigured) missing.push('as credenciais da API oficial do WhatsApp (Meta)');
  if (!data.paymentsConfigured) missing.push('as credenciais do Asaas para gerar o link de pagamento');
  const usesLocalhost = /localhost|127\.0\.0\.1/i.test(data.webhookUrl);

  return (
    <div className="grid gap-6 xl:grid-cols-[1.5fr_1fr]">
      <Card>
        <CardHeader
          title="Lembretes automáticos"
          description="Envio de lembretes de mensalidades vencidas pela API oficial do WhatsApp Cloud (Meta), sem automação por QR Code."
          icon={MessageCircle}
        />
        <form
          className="space-y-5 p-5 sm:p-6"
          onSubmit={(event) => {
            event.preventDefault();
            submit();
          }}
        >
          {formError ? (
            <div role="alert" className="rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-2.5 text-[13px] font-medium leading-relaxed text-danger-700">
              {formError}
            </div>
          ) : null}

          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="wa-enabled"
              checked={enabled}
              onCheckedChange={setEnabled}
              disabled={saveMutation.isPending}
              label="Automação de lembretes ativa"
              description="Quando ativada, o sistema envia lembretes automáticos para mensalidades vencidas, respeitando os dias de atraso, o limite por mensalidade e a janela de envio. Lembretes manuais continuam disponíveis na tela de Mensalidades."
            />
          </div>

          {missing.length > 0 ? (
            <div className="flex items-start gap-2.5 rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-3 text-xs leading-relaxed text-warn-700">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
              <div>
                <p className="font-semibold">Integrações pendentes para o envio automático</p>
                <p className="mt-0.5">
                  Configure {missing.join(' e ')} no arquivo <code className="font-mono">.env</code> da API e reinicie os
                  containers para habilitar a automação.
                </p>
              </div>
            </div>
          ) : null}

          <div className="grid gap-4 sm:grid-cols-[1.4fr_1fr]">
            <Field
              label="Template utilitário"
              htmlFor="wa-template"
              required
              hint="Nome do template aprovado na Meta. Padrão: mensalidade_vencida."
            >
              <Input
                id="wa-template"
                value={templateName}
                onChange={(event) => setTemplateName(event.target.value)}
                placeholder="mensalidade_vencida"
                autoCapitalize="none"
                autoComplete="off"
                spellCheck={false}
                className="font-mono text-[13px]"
                disabled={saveMutation.isPending}
              />
            </Field>
            <Field label="Idioma do template" htmlFor="wa-language" required hint="Código do idioma aprovado. Ex.: pt_BR.">
              <Input
                id="wa-language"
                value={templateLanguage}
                onChange={(event) => setTemplateLanguage(event.target.value)}
                placeholder="pt_BR"
                autoCapitalize="none"
                autoComplete="off"
                spellCheck={false}
                className="font-mono text-[13px]"
                disabled={saveMutation.isPending}
              />
            </Field>
          </div>

          <div className="space-y-2.5">
            <Field
              label="Dias de atraso para enviar"
              htmlFor="wa-days"
              required
              hint="Dias corridos após o vencimento, separados por vírgula (1 a 365). Máximo de 10 dias."
            >
              <Input
                id="wa-days"
                value={daysText}
                onChange={(event) => setDaysText(event.target.value)}
                placeholder="1, 3, 7"
                inputMode="numeric"
                autoComplete="off"
                disabled={saveMutation.isPending}
              />
            </Field>
            <div className="flex flex-wrap items-center gap-1.5">
              <span className="mr-1 text-[11.5px] font-medium text-ink-400">Atalhos:</span>
              {PRESET_REMINDER_DAYS.map((day) => {
                const active = parsed.days.includes(day);
                return (
                  <button
                    key={day}
                    type="button"
                    disabled={saveMutation.isPending}
                    aria-pressed={active}
                    onClick={() => toggleDay(day)}
                    className={cn(
                      'rounded-full border px-2.5 py-1 text-[11.5px] font-semibold transition-colors disabled:cursor-not-allowed disabled:opacity-60',
                      active
                        ? 'border-flame-600 bg-flame-600 text-white'
                        : 'border-cream-300 bg-white text-ink-600 hover:border-flame-300 hover:text-flame-700',
                    )}
                  >
                    {day} {day === 1 ? 'dia' : 'dias'}
                  </button>
                );
              })}
            </div>
            <p className="text-[11.5px] leading-relaxed text-ink-400">
              {parsed.invalid.length > 0 ? (
                <span className="font-medium text-danger-600">
                  Valores inválidos: {parsed.invalid.join(', ')}. Corrija o campo antes de salvar.
                </span>
              ) : parsed.days.length === 0 ? (
                'Nenhum dia selecionado.'
              ) : (
                <>
                  Serão enviados lembretes nos dias de atraso: <strong className="font-semibold text-ink-600">{parsed.days.join(', ')}</strong>.
                </>
              )}
            </p>
          </div>

          <div className="grid gap-4 sm:grid-cols-3">
            <Field
              label="Máximo por mensalidade"
              htmlFor="wa-max"
              required
              hint="Entre 1 e 10 envios por cobrança."
            >
              <Input
                id="wa-max"
                type="number"
                min={1}
                max={10}
                value={maxReminders}
                onChange={(event) => setMaxReminders(event.target.value)}
                disabled={saveMutation.isPending}
              />
            </Field>
            <Field label="Início da janela" htmlFor="wa-start" required hint="Horário local de São Paulo.">
              <Input
                id="wa-start"
                type="time"
                value={windowStart}
                onChange={(event) => setWindowStart(event.target.value)}
                disabled={saveMutation.isPending}
              />
            </Field>
            <Field label="Fim da janela" htmlFor="wa-end" required hint="Deve ser depois do início.">
              <Input
                id="wa-end"
                type="time"
                value={windowEnd}
                onChange={(event) => setWindowEnd(event.target.value)}
                disabled={saveMutation.isPending}
              />
            </Field>
          </div>

          <div className="rounded-xl border border-cream-200 bg-cream-50 px-4 py-3">
            <Switch
              id="wa-weekdays"
              checked={weekdaysOnly}
              onCheckedChange={setWeekdaysOnly}
              disabled={saveMutation.isPending}
              label="Enviar somente em dias úteis (segunda a sexta)"
              description="Lembretes automáticos fora da janela de envio aguardam o próximo horário permitido, no fuso America/Sao_Paulo."
            />
          </div>

          <div className="rounded-2xl border border-cream-200 bg-white p-4">
            <p className="flex items-center gap-2 text-[11px] font-bold uppercase tracking-[0.16em] text-ink-400">
              <MessageCircle className="h-3.5 w-3.5" /> Variáveis esperadas no template
            </p>
            <ul className="mt-3 grid gap-2 text-xs leading-relaxed text-ink-500 sm:grid-cols-2">
              <li className="flex items-center gap-2">
                <code className="rounded-md bg-cream-100 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-flame-700">{'{{1}}'}</code>
                Primeiro nome do aluno
              </li>
              <li className="flex items-center gap-2">
                <code className="rounded-md bg-cream-100 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-flame-700">{'{{2}}'}</code>
                Mês de referência (MM/aaaa)
              </li>
              <li className="flex items-center gap-2">
                <code className="rounded-md bg-cream-100 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-flame-700">{'{{3}}'}</code>
                Data de vencimento (dd/mm/aaaa)
              </li>
              <li className="flex items-center gap-2">
                <span className="rounded-md bg-cream-100 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-flame-700">Botão URL</span>
                Token do link público de pagamento
              </li>
            </ul>
            <p className="mt-3 text-[11.5px] leading-relaxed text-ink-400">
              O botão de URL dinâmica do template deve apontar para{' '}
              <code className="break-all font-mono text-ink-600">{data.publicPaymentBaseUrl}/&#123;token&#125;</code>. O aluno pode
              responder <strong className="font-semibold text-ink-600">SAIR</strong>, <strong className="font-semibold text-ink-600">PARAR</strong>,{' '}
              <strong className="font-semibold text-ink-600">CANCELAR</strong>, <strong className="font-semibold text-ink-600">STOP</strong> ou{' '}
              <strong className="font-semibold text-ink-600">DESCADASTRAR</strong> para deixar de receber lembretes.
            </p>
          </div>

          <div className="flex flex-col-reverse gap-3 border-t border-cream-200 pt-5 sm:flex-row sm:items-center sm:justify-between">
            <p className="flex items-center gap-1.5 text-[11.5px] text-ink-400">
              <Clock className="h-3.5 w-3.5" /> Última atualização: {formatDateTime(data.updatedAt)}
            </p>
            <Button type="submit" icon={Save} loading={saveMutation.isPending}>
              Salvar configurações
            </Button>
          </div>
        </form>
      </Card>

      <div className="space-y-6">
        <Card>
          <CardHeader
            title="Conexão com a Meta"
            description="Credenciais lidas do ambiente da API. Segredos nunca são exibidos nesta tela."
            icon={PlugZap}
          />
          <ul className="divide-y divide-cream-200">
            <StatusRow
              ok={data.integrationConfigured}
              label="Integração do WhatsApp configurada"
              detail={
                data.integrationConfigured
                  ? `API oficial do WhatsApp Cloud · versão ${data.apiVersion}`
                  : 'Preencha todas as variáveis WHATSAPP_* no .env da API.'
              }
            />
            <StatusRow
              ok={data.paymentsConfigured}
              label="Pagamentos (Asaas) configurados"
              detail={
                data.paymentsConfigured
                  ? 'Checkout Pix e cartão disponível para os links de pagamento.'
                  : 'Sem o Asaas, os lembretes não conseguem gerar o link de pagamento.'
              }
            />
            <StatusRow
              ok={data.phoneNumberIdConfigured}
              label="WHATSAPP_PHONE_NUMBER_ID"
              detail="ID do número de telefone no WhatsApp Business."
            />
            <StatusRow
              ok={data.accessTokenConfigured}
              label="WHATSAPP_ACCESS_TOKEN"
              detail="Token de acesso da conta WhatsApp Business (recomendado: token permanente de usuário do sistema)."
            />
            <StatusRow
              ok={data.appSecretConfigured}
              label="WHATSAPP_APP_SECRET"
              detail="Usado para validar a assinatura X-Hub-Signature-256 dos webhooks recebidos."
            />
            <StatusRow
              ok={data.webhookVerifyTokenConfigured}
              label="WHATSAPP_WEBHOOK_VERIFY_TOKEN"
              detail="Token de verificação exigido pela Meta ao cadastrar o webhook."
            />
          </ul>

          <div className="space-y-4 border-t border-cream-200 p-5">
            <CopyField
              label="URL do webhook (Meta)"
              value={data.webhookUrl}
              ariaLabel="URL do webhook do WhatsApp"
              hint="Cadastre esta URL no app da Meta em WhatsApp → Configuração → Webhook e assine o campo messages. A Meta também envia status (sent, delivered, read, failed)."
            />

            {usesLocalhost ? (
              <div className="flex items-start gap-2.5 rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-2.5 text-xs leading-relaxed text-warn-700">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>
                  A URL atual usa endereço local. A Meta exige uma URL pública HTTPS para entregar webhooks — ajuste{' '}
                  <code className="font-mono">PUBLIC_APP_URL</code> ao publicar a aplicação.
                </span>
              </div>
            ) : null}

            <CopyField
              label="Base do link público de pagamento"
              value={`${data.publicPaymentBaseUrl}/token-do-checkout`}
              ariaLabel="Base do link público de pagamento"
              hint="Cada lembrete gera um link curto do Forge que redireciona o aluno ao checkout hospedado do Asaas."
            />

            <div className="border-t border-cream-200 pt-4">
              <Button
                variant="secondary"
                icon={PlugZap}
                className="w-full"
                loading={testMutation.isPending}
                disabled={!data.integrationConfigured}
                onClick={() => {
                  setTestResult(null);
                  testMutation.mutate();
                }}
              >
                Testar conexão com a Meta
              </Button>
              {!data.integrationConfigured ? (
                <p className="mt-2 text-[11.5px] leading-relaxed text-ink-400">
                  O teste fica disponível após configurar as credenciais WHATSAPP_* no ambiente da API.
                </p>
              ) : null}

              {testResult ? (
                testResult.connected ? (
                  <div className="mt-3 flex items-start gap-2.5 rounded-xl border border-success-500/25 bg-success-50 px-3.5 py-3 text-xs leading-relaxed text-success-700">
                    <Check className="mt-0.5 h-4 w-4 shrink-0" strokeWidth={3} />
                    <div>
                      <p className="font-semibold">Conexão estabelecida com a Meta</p>
                      <p className="mt-0.5">
                        {[
                          testResult.verifiedName ? `Conta: ${testResult.verifiedName}` : null,
                          testResult.displayPhoneNumber ? `Número: ${testResult.displayPhoneNumber}` : null,
                        ]
                          .filter(Boolean)
                          .join(' · ') || 'Credenciais válidas.'}
                      </p>
                    </div>
                  </div>
                ) : (
                  <div role="alert" className="mt-3 flex items-start gap-2.5 rounded-xl border border-danger-500/25 bg-danger-50 px-3.5 py-3 text-xs leading-relaxed text-danger-700">
                    <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
                    <div className="min-w-0">
                      <p className="font-semibold">Não foi possível conectar</p>
                      <p className="mt-0.5 break-words">{testResult.error ?? 'Verifique as credenciais e tente novamente.'}</p>
                    </div>
                  </div>
                )
              ) : null}
            </div>
          </div>
        </Card>

        <Card className="relative overflow-hidden border-ink-900 bg-ink-900 bg-grid-dark text-cream-50">
          <div aria-hidden className="pointer-events-none absolute -right-10 -top-16 h-44 w-44 rounded-full bg-success-500/15 blur-2xl" />
          <div className="relative p-5">
            <p className="text-[11px] font-bold uppercase tracking-[0.18em] text-flame-400">Passo a passo</p>
            <h2 className="mt-1 font-display text-2xl font-semibold tracking-wide">Ativar o WhatsApp oficial</h2>
            <ol className="mt-4 space-y-3 text-xs leading-relaxed text-cream-300">
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">1</span>
                <span>Crie um app na Meta for Developers, adicione o produto WhatsApp e vincule um número de telefone do WhatsApp Business.</span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">2</span>
                <span>
                  Crie o template utilitário <code className="font-mono text-cream-100">mensalidade_vencida</code> com as três variáveis de
                  corpo e o botão de URL dinâmica, e aguarde a aprovação.
                </span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">3</span>
                <span>Gere um token permanente de usuário do sistema e copie o Phone Number ID e o App Secret.</span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">4</span>
                <span>
                  Preencha as variáveis <code className="font-mono text-cream-100">WHATSAPP_*</code> e{' '}
                  <code className="font-mono text-cream-100">PUBLIC_APP_URL</code> (HTTPS público) no <code className="font-mono text-cream-100">.env</code> e
                  reinicie os containers.
                </span>
              </li>
              <li className="flex gap-2.5">
                <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-flame-500/20 text-[11px] font-bold text-flame-400">5</span>
                <span>Cadastre a URL do webhook no painel da Meta, teste a conexão e ative a automação acima.</span>
              </li>
            </ol>
          </div>
        </Card>
      </div>
    </div>
  );
}
