import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, Lock, LockOpen } from 'lucide-react';
import { api } from '../../core/api/client';
import type { RecordsState } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Dialog } from '../../design-system/components/Dialog';
import { FormField } from '../../design-system/components/forms/FormField';
import { TextArea } from '../../design-system/components/forms/controls';

/** Records management on a case: archived/disposed state and legal hold (protects the case from archiving rules and disposal). */
export function RecordsPanel({ complaintId }: { complaintId: string }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const key = ['records', complaintId];
  const state = useQuery({ queryKey: key, queryFn: () => api.get<RecordsState>(`/complaints/${complaintId}/records`) });
  const [dialog, setDialog] = useState<'hold' | 'release' | null>(null);
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const s = state.data;
  if (!s || (!s.archivedAt && !s.disposedAt && !s.legalHold && !s.canManageLegalHold)) return null;

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const next = await api.post<RecordsState>(`/complaints/${complaintId}/records/legal-hold${dialog === 'release' ? '/release' : ''}`, { reason });
      queryClient.setQueryData(key, next);
      toast.success(dialog === 'release' ? t('records.released') : t('records.held'));
      setDialog(null);
      setReason('');
    } catch (err) {
      setError(mapFieldErrors(err).reason ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="card" aria-labelledby="records-title">
      <div className="card__body stack-sm">
        <h2 id="records-title" className="card__title">{t('records.title')}</h2>
        <div className="cluster">
          {s.legalHold && <Badge tone="danger" icon={<Lock size={14} aria-hidden="true" />}>{t('records.legalHold')}</Badge>}
          {s.archivedAt && <Badge icon={<Archive size={14} aria-hidden="true" />}>{t('records.archived', { date: fmt.date(s.archivedAt) })}</Badge>}
          {s.disposedAt && <Badge tone="warning">{t('records.disposed', { date: fmt.date(s.disposedAt) })}</Badge>}
        </div>
        {s.legalHold && <p className="text-small">{t('records.heldBy', { name: s.legalHoldBy ?? '—', date: fmt.date(s.legalHoldAt) })}: {s.legalHoldReason}</p>}
        {s.canManageLegalHold && !s.disposedAt && (
          <Button size="sm" variant={s.legalHold ? 'secondary' : 'ghost'} icon={s.legalHold ? <LockOpen size={16} aria-hidden="true" /> : <Lock size={16} aria-hidden="true" />}
            onClick={() => setDialog(s.legalHold ? 'release' : 'hold')} style={{ alignSelf: 'flex-start' }}>
            {s.legalHold ? t('records.release') : t('records.hold')}
          </Button>
        )}
      </div>
      {dialog && (
        <Dialog
          open
          onClose={() => setDialog(null)}
          busy={busy}
          title={dialog === 'release' ? t('records.release') : t('records.hold')}
          footer={
            <>
              <Button variant="secondary" onClick={() => setDialog(null)} disabled={busy}>{t('actions.cancel')}</Button>
              <Button variant="primary" loading={busy} onClick={() => void submit()}>{t('actions.confirm')}</Button>
            </>
          }
        >
          <div className="stack">
            <p className="text-muted">{dialog === 'release' ? t('records.releaseHelp') : t('records.holdHelp')}</p>
            {error && <Alert tone="danger" role="alert">{error}</Alert>}
            <FormField id="hold-reason" label={t('records.reason')} required>
              {(aria) => <TextArea {...aria} rows={3} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />}
            </FormField>
          </div>
        </Dialog>
      )}
    </section>
  );
}
