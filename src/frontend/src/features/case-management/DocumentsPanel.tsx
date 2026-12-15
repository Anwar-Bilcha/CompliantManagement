import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Download, FilePlus2 } from 'lucide-react';
import { api } from '../../core/api/client';
import { downloadFile } from '../../core/api/transfer';
import type { ComplaintDocuments, IssuedDocument } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useLocale } from '../../core/localization/LocaleProvider';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Dialog } from '../../design-system/components/Dialog';
import { FormField } from '../../design-system/components/forms/FormField';
import { TextArea } from '../../design-system/components/forms/controls';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import type { UiFieldDefinition } from '../../shared/validation/engine';

/** Letters and receipts for the case: issue from the institution's templates, download, and revoke. Each carries a verification code. */
export function DocumentsPanel({ complaintId }: { complaintId: string }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const { languages } = useLocale();
  const queryClient = useQueryClient();
  const key = ['documents', complaintId];
  const docs = useQuery({ queryKey: key, queryFn: () => api.get<ComplaintDocuments>(`/complaints/${complaintId}/documents`) });
  const [issuing, setIssuing] = useState(false);
  const [revoking, setRevoking] = useState<IssuedDocument | null>(null);
  const [values, setValues] = useState<Record<string, unknown>>({});
  const [reason, setReason] = useState('');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (docs.isPending) return <LoadingState rows={3} />;
  if (docs.isError) return <ErrorState message={describeError(docs.error, t)} onRetry={() => void docs.refetch()} />;
  const d = docs.data;

  const fields: UiFieldDefinition[] = [
    { key: 'templateCode', type: 'select', label: t('documents.template'), required: true, staticOptions: d.templates.filter((x) => x.available).map((x) => ({ value: x.code, label: x.name })) },
    { key: 'language', type: 'select', label: t('documents.language'), required: false, help: t('documents.languageHelp'), staticOptions: languages.map((l) => ({ value: l.code, label: l.nativeName })) },
  ];

  const issue = async () => {
    if (!values.templateCode) return setErrors({ templateCode: t('validation.required') });
    setBusy(true);
    setError(null);
    try {
      const doc = await api.post<IssuedDocument>(`/complaints/${complaintId}/documents`, { templateCode: values.templateCode, language: values.language ?? null });
      toast.success(t('documents.issued', { code: doc.verificationCode }));
      void queryClient.invalidateQueries({ queryKey: key });
      void queryClient.invalidateQueries({ queryKey: ['history', complaintId] });
      setIssuing(false);
      setValues({});
    } catch (err) {
      setErrors(mapFieldErrors(err));
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const revoke = async () => {
    if (!revoking) return;
    setBusy(true);
    setError(null);
    try {
      await api.post(`/complaints/${complaintId}/documents/${revoking.id}/revoke`, { reason });
      toast.success(t('documents.revokedNotice'));
      void queryClient.invalidateQueries({ queryKey: key });
      setRevoking(null);
      setReason('');
    } catch (err) {
      setError(mapFieldErrors(err).reason ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="stack">
      {d.canIssue && d.templates.some((x) => x.available) && (
        <Button variant="secondary" icon={<FilePlus2 size={18} aria-hidden="true" />} onClick={() => setIssuing(true)} style={{ alignSelf: 'flex-start' }}>{t('documents.issue')}</Button>
      )}
      {d.issued.length === 0 ? (
        <EmptyState title={t('documents.empty')} />
      ) : (
        <ul className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {d.issued.map((doc) => (
            <li key={doc.id} className="spread" style={{ gap: 'var(--space-3)', flexWrap: 'wrap' }}>
              <span className="stack-sm" style={{ gap: 0 }}>
                <span className="cluster">
                  <strong>{doc.title}</strong>
                  {doc.revokedAt ? <Badge tone="danger">{t('documents.revoked')}</Badge> : <Badge tone="success">{t('documents.valid')}</Badge>}
                </span>
                <span className="text-small text-muted">{t('documents.issuedBy', { name: doc.issuedByName, date: fmt.dateTime(doc.issuedAt) })} · <span className="mono">{doc.verificationCode}</span></span>
                {doc.revokedAt && <span className="text-small">{t('documents.revokedBy', { name: doc.revokedBy ?? '—', date: fmt.date(doc.revokedAt) })}: {doc.revokedReason}</span>}
              </span>
              <span className="cluster">
                {doc.fileAvailable && (
                  <Button size="sm" variant="secondary" icon={<Download size={16} aria-hidden="true" />}
                    onClick={() => void downloadFile(`/complaints/${complaintId}/documents/${doc.id}/file`).catch((err) => toast.error(describeError(err, t)))}>
                    {t('evidence.download')}
                  </Button>
                )}
                {d.canIssue && !doc.revokedAt && (
                  <Button size="sm" variant="ghost" icon={<Ban size={16} aria-hidden="true" />} onClick={() => setRevoking(doc)}>{t('documents.revoke')}</Button>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
      {issuing && (
        <Dialog
          open
          onClose={() => setIssuing(false)}
          busy={busy}
          title={t('documents.issue')}
          footer={
            <>
              <Button variant="secondary" onClick={() => setIssuing(false)} disabled={busy}>{t('actions.cancel')}</Button>
              <Button variant="primary" loading={busy} onClick={() => void issue()}>{t('documents.issue')}</Button>
            </>
          }
        >
          <div className="stack">
            {error && <Alert tone="danger" role="alert">{error}</Alert>}
            <FormBuilder fields={fields} values={values} onChange={(k, v) => setValues((p) => ({ ...p, [k]: v }))} errors={errors} scope={values} idPrefix="doc-" disabled={busy} />
          </div>
        </Dialog>
      )}
      {revoking && (
        <Dialog
          open
          onClose={() => setRevoking(null)}
          busy={busy}
          title={t('documents.revokeTitle', { title: revoking.title })}
          footer={
            <>
              <Button variant="secondary" onClick={() => setRevoking(null)} disabled={busy}>{t('actions.cancel')}</Button>
              <Button variant="danger" loading={busy} onClick={() => void revoke()}>{t('documents.revoke')}</Button>
            </>
          }
        >
          <div className="stack">
            <p className="text-muted">{t('documents.revokeHelp')}</p>
            {error && <Alert tone="danger" role="alert">{error}</Alert>}
            <FormField id="revoke-reason" label={t('records.reason')} required>
              {(aria) => <TextArea {...aria} rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />}
            </FormField>
          </div>
        </Dialog>
      )}
    </div>
  );
}
