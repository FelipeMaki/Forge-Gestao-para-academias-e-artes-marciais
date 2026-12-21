import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CalendarPlus, CheckCircle2, Info } from 'lucide-react';
import { useState } from 'react';
import { toast } from 'sonner';
import { api } from '../lib/api';
import { currentReferenceMonth, longReferenceMonth } from '../lib/format';
import type { GenerateInvoicesResult } from '../lib/types';
import { Button, Field, Input, Modal } from './ui';

export function GenerateInvoicesModal({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
  const queryClient = useQueryClient();
  const [referenceMonth, setReferenceMonth] = useState(currentReferenceMonth());
  const [result, setResult] = useState<GenerateInvoicesResult | null>(null);

  // Reset the form when the modal transitions from closed to open (adjust state during render).
  const [wasOpen, setWasOpen] = useState(open);
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      setReferenceMonth(currentReferenceMonth());
      setResult(null);
    }
  }

  const mutation = useMutation({
    mutationFn: () =>
      api<GenerateInvoicesResult>('/api/invoices/generate', {
        method: 'POST',
        body: { referenceMonth },
      }),
    onSuccess: (data) => {
      setResult(data);
      toast.success(data.message);
      void queryClient.invalidateQueries({ queryKey: ['invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['invoice-summary'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['student-invoices'] });
    },
    onError: (error: Error) => toast.error(error.message),
  });

  const submit = () => {
    if (!/^\d{4}-\d{2}$/.test(referenceMonth)) {
      toast.error('Informe um mês de referência válido.');
      return;
    }
    mutation.mutate();
  };

  return (
    <Modal
      open={open}
      onOpenChange={(value) => {
        if (!mutation.isPending) onOpenChange(value);
      }}
      title="Gerar mensalidades"
      description="Crie as cobranças do mês para os alunos ativos com plano ativo."
      size="md"
      footer={
        result ? (
          <Button variant="dark" onClick={() => onOpenChange(false)}>
            Fechar
          </Button>
        ) : (
          <>
            <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={mutation.isPending}>
              Cancelar
            </Button>
            <Button icon={CalendarPlus} loading={mutation.isPending} onClick={submit}>
              Gerar mensalidades
            </Button>
          </>
        )
      }
    >
      {result ? (
        <div className="space-y-4">
          <div className="flex items-start gap-3 rounded-2xl border border-success-500/25 bg-success-50 p-4">
            <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-success-100 text-success-700">
              <CheckCircle2 className="h-5 w-5" />
            </span>
            <div>
              <p className="font-semibold text-success-700">Geração concluída para {longReferenceMonth(result.referenceMonth)}</p>
              <p className="mt-1 text-[13px] leading-relaxed text-success-700/85">{result.message}</p>
            </div>
          </div>
          <dl className="grid grid-cols-3 gap-3 text-center">
            <div className="rounded-xl border border-cream-200 bg-cream-50/70 px-3 py-3">
              <dt className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">Elegíveis</dt>
              <dd className="mt-1 font-display text-3xl font-bold leading-none text-ink-900">{result.eligible}</dd>
            </div>
            <div className="rounded-xl border border-cream-200 bg-cream-50/70 px-3 py-3">
              <dt className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">Geradas agora</dt>
              <dd className="mt-1 font-display text-3xl font-bold leading-none text-success-700">{result.created}</dd>
            </div>
            <div className="rounded-xl border border-cream-200 bg-cream-50/70 px-3 py-3">
              <dt className="text-[11px] font-bold uppercase tracking-[0.14em] text-ink-400">Já existiam</dt>
              <dd className="mt-1 font-display text-3xl font-bold leading-none text-ink-500">{result.skipped}</dd>
            </div>
          </dl>
          <p className="text-xs leading-relaxed text-ink-400">
            Mensalidades já existentes não são duplicadas. Para cobranças de um aluno específico, cadastre-o com o plano desejado antes
            de gerar o mês.
          </p>
        </div>
      ) : (
        <form
          className="space-y-5"
          onSubmit={(event) => {
            event.preventDefault();
            submit();
          }}
        >
          <Field label="Mês de referência" htmlFor="generate-month" required hint="O vencimento de cada aluno é calculado pelo dia de vencimento do plano.">
            <Input
              id="generate-month"
              type="month"
              value={referenceMonth}
              onChange={(event) => setReferenceMonth(event.target.value)}
              disabled={mutation.isPending}
            />
          </Field>

          <div className="space-y-2.5 rounded-2xl border border-cream-200 bg-cream-50/70 p-4 text-[13px] leading-relaxed text-ink-600">
            <p className="flex items-start gap-2">
              <Info className="mt-0.5 h-4 w-4 shrink-0 text-flame-600" />
              Entram na geração os alunos <strong className="font-semibold text-ink-800">ativos</strong> com <strong className="font-semibold text-ink-800">plano ativo</strong>. Alunos sem plano ou inativos são ignorados.
            </p>
            <p className="flex items-start gap-2">
              <Info className="mt-0.5 h-4 w-4 shrink-0 text-flame-600" />
              O valor e o dia de vencimento são copiados do plano atual do aluno no momento da geração.
            </p>
            <p className="flex items-start gap-2">
              <Info className="mt-0.5 h-4 w-4 shrink-0 text-flame-600" />
              A operação é idempotente: quem já possui a mensalidade do mês não é cobrado novamente.
            </p>
          </div>

          <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />
        </form>
      )}
    </Modal>
  );
}
