import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../core/api/client';
import type { CaseNote } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { CharacterCounter, FormField } from '../../design-system/components/forms/FormField';
import { Checkbox, TextArea } from '../../design-system/components/forms/controls';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';

const MAX = 4000;

export function NotesPanel({ complaintId, canAdd, canAddInternal }: { complaintId: string; canAdd: boolean; canAddInternal: boolean }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [body, setBody] = useState('');
  const [internal, setInternal] = useState(canAddInternal);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const notes = useQuery({ queryKey: ['notes', complaintId], queryFn: () => api.get<CaseNote[]>(`/complaints/${complaintId}/notes`) });

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (busy) return;
    const len = [...body.trim()].length;
    if (!len) {
      setError(t('validation.required'));
      document.getElementById('note-body')?.focus();
      return;
    }
    if (len > MAX) {
      setError(t('validation.maxLength', { max: MAX }));
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await api.post<CaseNote>(`/complaints/${complaintId}/notes`, { body: body.trim(), isInternal: canAddInternal && internal });
      setBody('');
      toast.success(t('notes.added'));
      void queryClient.invalidateQueries({ queryKey: ['notes', complaintId] });
      void queryClient.invalidateQueries({ queryKey: ['history', complaintId] });
    } catch (err) {
      setError(mapFieldErrors(err).body ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="stack-lg">
      {canAdd && (
        <form className="stack" onSubmit={submit} noValidate>
          <FormField id="note-body" label={t('notes.body')} required error={error} footer={<CharacterCounter value={body} max={MAX} />}>
            {(aria) => <TextArea {...aria} rows={4} value={body} maxLength={MAX + 100} onChange={(e) => setBody(e.target.value)} />}
          </FormField>
          {canAddInternal && <Checkbox label={t('notes.internal')} checked={internal} onChange={setInternal} />}
          <Button type="submit" variant="primary" loading={busy} style={{ alignSelf: 'flex-start' }}>{t('notes.add')}</Button>
        </form>
      )}
      {notes.isPending ? (
        <LoadingState rows={2} />
      ) : notes.isError ? (
        <ErrorState message={describeError(notes.error, t)} onRetry={() => void notes.refetch()} />
      ) : notes.data.length === 0 ? (
        <EmptyState title={t('notes.empty')} />
      ) : (
        <ul className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {notes.data.map((n) => (
            <li key={n.id} className="card card__body stack-sm">
              <div className="spread">
                <span className="text-small text-muted">
                  <strong>{n.author}</strong> · <time dateTime={n.createdAt}>{fmt.dateTime(n.createdAt)}</time>
                </span>
                {n.isInternal && <Badge tone="warning">{t('notes.internalBadge')}</Badge>}
              </div>
              <p className="preline">{n.body}</p>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
