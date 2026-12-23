import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Check, Copy, QrCode, Save, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import { copyToClipboard } from '../../lib/clipboard';
import type { BillingSettings, PixKeyType } from '../../lib/types';
import { Badge, Button, Card, CardHeader, ConfirmDialog, ErrorState, Field, Input, Select, Spinner } from '../ui';

const KEY_TYPE_OPTIONS: { value: PixKeyType; label: string; placeholder: string; hint: string }[] = [
  { value: 'cpf', label: 'CPF', placeholder: '000.000.000-00', hint: 'Informe o CPF do recebedor.' },
  { value: 'cnpj', label: 'CNPJ', placeholder: '00.000.000/0000-00', hint: 'Informe o CNPJ do recebedor.' },
  { value: 'email', label: 'E-mail', placeholder: 'financeiro@academia.com', hint: 'Informe o e-mail cadastrado como chave Pix.' },
  { value: 'phone', label: 'Telefone', placeholder: '(11) 99999-0000', hint: 'Informe o celular com DDD.' },
  { value: 'random', label: 'Chave aleatória', placeholder: 'chave-evp-00000000-0000-0000-0000-000000000000', hint: 'Informe a chave aleatória (EVP) do recebedor.' },
];

interface BillingPayload {
  pixKeyType: string | null;
  pixKey: string | null;
  pixHolderName: string | null;
  pixCity: string | null;
}

export function PaymentsSection() {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['settings-billing'],
    queryFn: () => api<BillingSettings>('/api/settings/billing'),
  });

  const [loaded, setLoaded] = useState(false);
  const [keyType, setKeyType] = useState<PixKeyType>('cpf');
  const [pixKey, setPixKey] = useState('');
  const [holderName, setHolderName] = useState('');
  const [city, setCity] = useState('');
  const [formError, setFormError] = useState<string | null>(null);
  const [clearOpen, setClearOpen] = useState(false);

  const invalidate = () => {
    void queryClient.invalidateQueries({ queryKey: ['settings-billing'] });
    void queryClient.invalidateQueries({ queryKey: ['settings-whatsapp'] });
    void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
  };

  const saveMutation = useMutation({
    mutationFn: (payload: BillingPayload) => api<BillingSettings>('/api/settings/billing', { method: 'PUT', body: payload }),
    onSuccess: (updated) => {
      toast.success(updated.configured ? 'Dados de cobrança via Pix salvos.' : 'Configuração de cobrança via Pix removida.');
      setLoaded(false);
      setFormError(null);
      setClearOpen(false);
      invalidate();
    },
    onError: (error: Error) => setFormError(error.message),
  });

  const data = query.data;
  if (data && !loaded) {
    setLoaded(true);
    setKeyType(data.pixKeyType ?? 'cpf');
    setPixKey(data.pixKey ?? '');
    setHolderName(data.pixHolderName ?? '');
    setCity(data.pixCity ?? '');
  }

  const selectedType = KEY_TYPE_OPTIONS.find((option) => option.value === keyType) ?? KEY_TYPE_OPTIONS[0];

  const submit = () => {
    setFormError(null);
    if (!pixKey.trim()) {
      setFormError('Informe a chave Pix da academia.');
      return;
    }
    if (holderName.trim().length < 2 || holderName.trim().length > 60) {
      setFormError('Informe o nome do recebedor com até 60 caracteres.');
      return;
    }
    if (city.trim().length < 2 || city.trim().length > 40) {
      setFormError('Informe a cidade do recebedor com até 40 caracteres.');
      return;
    }
    saveMutation.mutate({
      pixKeyType: keyType,
      pixKey: pixKey.trim(),
      pixHolderName: holderName.trim(),
      pixCity: city.trim(),
    });
  };

  const clearConfig = () => {
    setFormError(null);
    saveMutation.mutate({ pixKeyType: null, pixKey: null, pixHolderName: null, pixCity: null });
  };

  const copyPayload = async () => {
    if (!data?.preview?.payload) return;
    const ok = await copyToClipboard(data.preview.payload);
    if (ok) toast.success('Pix copia e cola copiado para a área de transferência.');
    else toast.error('Não foi possível copiar. Selecione o código e copie manualmente.');
  };

  if (query.isLoading) {
    return (
      <Card className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
        <Spinner /> Carregando configurações de cobrança…
      </Card>
    );
  }
  if (query.isError) {
    return <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />;
  }
  if (!data) return null;

  return (
    <div className="grid gap-6 xl:grid-cols-[1.5fr_1fr]">
      <Card>
        <CardHeader
          title="Cobrança via Pix"
          description="Cadastre a chave Pix da academia para gerar o Pix copia e cola e o QR Code localmente. Nenhum banco ou gateway é integrado."
          icon={QrCode}
          action={
            <Badge tone={data.configured ? 'success' : 'warn'} dot>
              {data.configured ? 'Configurado' : 'Pendente'}
            </Badge>
          }
        />

        {!data.configured ? (
          <div className="mx-5 mt-5 flex items-start gap-2.5 rounded-xl border border-warn-600/25 bg-warn-50 px-3.5 py-3 text-xs leading-relaxed text-warn-700">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
            <div>
              <p className="font-semibold">Chave Pix ainda não configurada</p>
              <p className="mt-0.5">
                Sem a chave Pix, as mensalidades não exibem o QR Code para pagamento e as cobranças pelo WhatsApp não são
                enfileiradas.
              </p>
            </div>
          </div>
        ) : null}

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

          <div className="grid gap-4 sm:grid-cols-[180px_1fr]">
            <Field label="Tipo de chave" htmlFor="pix-key-type" required>
              <Select
                id="pix-key-type"
                value={keyType}
                onChange={(event) => setKeyType(event.target.value as PixKeyType)}
                disabled={saveMutation.isPending}
              >
                {KEY_TYPE_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label="Chave Pix" htmlFor="pix-key" required hint={selectedType.hint}>
              <Input
                id="pix-key"
                value={pixKey}
                onChange={(event) => setPixKey(event.target.value)}
                placeholder={selectedType.placeholder}
                autoComplete="off"
                spellCheck={false}
                disabled={saveMutation.isPending}
              />
            </Field>
            <Field label="Nome do recebedor" htmlFor="pix-holder" required hint="Nome exibido no aplicativo do banco ao pagar o Pix.">
              <Input
                id="pix-holder"
                value={holderName}
                onChange={(event) => setHolderName(event.target.value)}
                placeholder="Ex.: Forge Academia"
                maxLength={60}
                disabled={saveMutation.isPending}
              />
            </Field>
            <Field label="Cidade do recebedor" htmlFor="pix-city" required hint="Cidade do recebedor cadastrada na chave Pix.">
              <Input
                id="pix-city"
                value={city}
                onChange={(event) => setCity(event.target.value)}
                placeholder="Ex.: São Paulo"
                maxLength={40}
                disabled={saveMutation.isPending}
              />
            </Field>
          </div>

          <div className="flex flex-col-reverse gap-3 border-t border-cream-200 pt-5 sm:flex-row sm:items-center sm:justify-between">
            {data.configured ? (
              <Button
                type="button"
                variant="dangerOutline"
                icon={Trash2}
                onClick={() => setClearOpen(true)}
                disabled={saveMutation.isPending}
              >
                Limpar configuração
              </Button>
            ) : (
              <span />
            )}
            <Button type="submit" icon={Save} loading={saveMutation.isPending}>
              Salvar cobrança
            </Button>
          </div>
        </form>
      </Card>

      <Card>
        <CardHeader
          title="Pré-visualização do QR Code"
          description="O QR Code abaixo usa a chave cadastrada, sem valor fixo. O valor da mensalidade é incluído em cada cobrança."
          icon={QrCode}
        />
        {data.preview ? (
          <div className="space-y-4 p-5 sm:p-6">
            <div className="flex justify-center rounded-2xl border border-cream-200 bg-cream-50 p-4">
              <img
                src={data.preview.qrCodeDataUrl}
                alt="Pré-visualização do QR Code Pix"
                className="h-52 w-52 rounded-lg bg-white"
              />
            </div>
            <div>
              <p className="mb-1.5 text-[12px] font-semibold text-ink-700">Pix copia e cola (sem valor)</p>
              <div className="flex items-start gap-1.5">
                <textarea
                  readOnly
                  value={data.preview.payload}
                  aria-label="Pix copia e cola de pré-visualização"
                  rows={3}
                  onFocus={(event) => event.currentTarget.select()}
                  className="min-w-0 flex-1 resize-none rounded-lg border border-cream-300 bg-cream-50 px-2.5 py-2 font-mono text-[11px] leading-relaxed text-ink-700"
                />
                <button
                  type="button"
                  onClick={() => void copyPayload()}
                  title="Copiar Pix copia e cola"
                  aria-label="Copiar Pix copia e cola"
                  className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-cream-300 bg-white text-ink-500 transition-colors hover:bg-cream-50 hover:text-ink-900"
                >
                  <Copy className="h-4 w-4" />
                </button>
              </div>
            </div>
            <ul className="space-y-1.5 text-[11.5px] leading-relaxed text-ink-400">
              <li className="flex items-center gap-1.5">
                <Check className="h-3.5 w-3.5 shrink-0 text-success-600" /> Payload BR Code (EMV) gerado pela própria API.
              </li>
              <li className="flex items-center gap-1.5">
                <Check className="h-3.5 w-3.5 shrink-0 text-success-600" /> QR Code PNG enviado como imagem no cabeçalho do template do WhatsApp.
              </li>
              <li className="flex items-center gap-1.5">
                <Check className="h-3.5 w-3.5 shrink-0 text-success-600" /> Nos detalhes da mensalidade, o QR Code inclui o valor e a identificação da cobrança.
              </li>
            </ul>
          </div>
        ) : (
          <p className="p-5 text-xs leading-relaxed text-ink-400 sm:p-6">
            Salve uma chave Pix válida para visualizar o QR Code e o código copia e cola.
          </p>
        )}
      </Card>

      <ConfirmDialog
        open={clearOpen}
        onOpenChange={(value) => {
          if (!saveMutation.isPending) setClearOpen(value);
        }}
        title="Limpar configuração de Pix"
        description="Remover a chave Pix da academia? As mensalidades deixarão de exibir o QR Code e novas cobranças pelo WhatsApp serão bloqueadas até configurar novamente. Esta ação não pode ser desfeita."
        confirmLabel="Limpar configuração"
        cancelLabel="Manter configuração"
        tone="danger"
        loading={saveMutation.isPending}
        onConfirm={clearConfig}
      />
    </div>
  );
}
