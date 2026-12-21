import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Building2, Save } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../../lib/api';
import type { GymSettings } from '../../lib/types';
import { Button, Card, CardHeader, ErrorState, Field, Input, Spinner } from '../ui';

export function GymSettingsSection() {
  const queryClient = useQueryClient();
  const query = useQuery({
    queryKey: ['settings-gym'],
    queryFn: () => api<GymSettings>('/api/settings/gym'),
  });

  const [loaded, setLoaded] = useState(false);
  const [name, setName] = useState('');
  const [legalName, setLegalName] = useState('');
  const [document, setDocument] = useState('');
  const [phone, setPhone] = useState('');
  const [email, setEmail] = useState('');
  const [address, setAddress] = useState('');
  const [city, setCity] = useState('');
  const [stateUf, setStateUf] = useState('');
  const [zipCode, setZipCode] = useState('');
  const [defaultDueDay, setDefaultDueDay] = useState('10');
  const [formError, setFormError] = useState<string | null>(null);

  const mutation = useMutation({
    mutationFn: (payload: Record<string, unknown>) => api<GymSettings>('/api/settings/gym', { method: 'PUT', body: payload }),
    onSuccess: () => {
      toast.success('Dados da academia atualizados.');
      void queryClient.invalidateQueries({ queryKey: ['settings-gym'] });
      void queryClient.invalidateQueries({ queryKey: ['session'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
    },
    onError: (error: Error) => setFormError(error.message),
  });

  // Hydrate the form once the gym settings arrive (adjust state during render).
  const data = query.data;
  if (data && !loaded) {
    setLoaded(true);
    setName(data.name);
    setLegalName(data.legalName ?? '');
    setDocument(data.document ?? '');
    setPhone(data.phone ?? '');
    setEmail(data.email ?? '');
    setAddress(data.address ?? '');
    setCity(data.city ?? '');
    setStateUf(data.state ?? '');
    setZipCode(data.zipCode ?? '');
    setDefaultDueDay(String(data.defaultDueDay));
  }

  const submit = () => {
    setFormError(null);
    if (name.trim().length < 2 || name.trim().length > 120) {
      setFormError('Informe o nome da academia entre 2 e 120 caracteres.');
      return;
    }
    if (email.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email.trim())) {
      setFormError('Informe um e-mail válido ou deixe em branco.');
      return;
    }
    const dueDay = Number(defaultDueDay);
    if (!Number.isInteger(dueDay) || dueDay < 1 || dueDay > 31) {
      setFormError('O dia de vencimento padrão deve estar entre 1 e 31.');
      return;
    }
    mutation.mutate({
      name: name.trim(),
      legalName: legalName.trim() || null,
      document: document.trim() || null,
      phone: phone.trim() || null,
      email: email.trim() || null,
      address: address.trim() || null,
      city: city.trim() || null,
      state: stateUf.trim() || null,
      zipCode: zipCode.trim() || null,
      defaultDueDay: dueDay,
    });
  };

  if (query.isLoading) {
    return (
      <Card className="flex items-center justify-center gap-2 py-16 text-sm text-ink-400">
        <Spinner /> Carregando dados da academia…
      </Card>
    );
  }
  if (query.isError) {
    return <ErrorState message={(query.error as Error).message} onRetry={() => void query.refetch()} />;
  }

  return (
    <Card>
      <CardHeader
        title="Dados da academia"
        description="Informações institucionais usadas no sistema e como padrão para novos alunos."
        icon={Building2}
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

        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Nome da academia" htmlFor="gym-name" required>
            <Input id="gym-name" value={name} onChange={(event) => setName(event.target.value)} placeholder="Ex.: Forge Academia" disabled={mutation.isPending} />
          </Field>
          <Field label="Razão social" htmlFor="gym-legal-name" optional>
            <Input id="gym-legal-name" value={legalName} onChange={(event) => setLegalName(event.target.value)} disabled={mutation.isPending} />
          </Field>
          <Field label="CNPJ / CPF" htmlFor="gym-document" optional>
            <Input id="gym-document" value={document} onChange={(event) => setDocument(event.target.value)} disabled={mutation.isPending} />
          </Field>
          <Field label="Telefone" htmlFor="gym-phone" optional>
            <Input id="gym-phone" value={phone} onChange={(event) => setPhone(event.target.value)} placeholder="(11) 3000-0000" inputMode="tel" disabled={mutation.isPending} />
          </Field>
          <Field label="E-mail" htmlFor="gym-email" optional>
            <Input id="gym-email" type="email" value={email} onChange={(event) => setEmail(event.target.value)} placeholder="contato@academia.com" disabled={mutation.isPending} />
          </Field>
          <Field label="Dia de vencimento padrão" htmlFor="gym-due-day" required hint="Usado quando o aluno não tem um dia de vencimento próprio no plano.">
            <Input
              id="gym-due-day"
              type="number"
              min={1}
              max={31}
              value={defaultDueDay}
              onChange={(event) => setDefaultDueDay(event.target.value)}
              disabled={mutation.isPending}
            />
          </Field>
          <Field label="Endereço" htmlFor="gym-address" optional className="sm:col-span-2">
            <Input id="gym-address" value={address} onChange={(event) => setAddress(event.target.value)} placeholder="Rua, número, bairro" disabled={mutation.isPending} />
          </Field>
          <Field label="Cidade" htmlFor="gym-city" optional>
            <Input id="gym-city" value={city} onChange={(event) => setCity(event.target.value)} disabled={mutation.isPending} />
          </Field>
          <div className="grid grid-cols-[1fr_140px] gap-4">
            <Field label="UF" htmlFor="gym-state" optional>
              <Input id="gym-state" value={stateUf} onChange={(event) => setStateUf(event.target.value.toUpperCase().slice(0, 2))} placeholder="SP" maxLength={2} disabled={mutation.isPending} />
            </Field>
            <Field label="CEP" htmlFor="gym-zip" optional>
              <Input id="gym-zip" value={zipCode} onChange={(event) => setZipCode(event.target.value)} placeholder="00000-000" inputMode="numeric" disabled={mutation.isPending} />
            </Field>
          </div>
        </div>

        <div className="flex justify-end border-t border-cream-200 pt-5">
          <Button type="submit" icon={Save} loading={mutation.isPending}>
            Salvar dados da academia
          </Button>
        </div>
      </form>
    </Card>
  );
}
