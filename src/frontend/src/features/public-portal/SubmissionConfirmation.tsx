import { useState } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { Copy, CircleCheck } from 'lucide-react';
import { api } from '../../core/api/client';
import { uploadWithProgress } from '../../core/api/transfer';
import type { ComplaintFormDefinition, EvidenceItem } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { StatusBadge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { FileUploader, type UploadItem } from '../../shared/components/FileUploader';
import { uploadSequentially } from '../../shared/utilities/uploads';
import type { ComplaintFormResult } from '../complaints/ComplaintForm';

function CopyValue({ label, value }: { label: string; value: string }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <div className="reference-box">
      <span className="text-muted">{label}</span>
      <span className="reference-box__value">{value}</span>
      <Button
        size="sm"
        variant="secondary"
        icon={copied ? <CircleCheck size={16} aria-hidden="true" /> : <Copy size={16} aria-hidden="true" />}
        onClick={() => {
          void navigator.clipboard?.writeText(value).then(() => setCopied(true));
        }}
        aria-label={`${t('actions.copy')}: ${label}`}
        style={{ alignSelf: 'flex-start' }}
      >
        {copied ? t('actions.copied') : t('actions.copy')}
      </Button>
    </div>
  );
}

/** Confirmation after a public submission: reference, one-time tracking code, attachment results. */
export function SubmissionConfirmation({ submission, onReset }: { submission: ComplaintFormResult; onReset: () => void }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const { result, uploads } = submission;
  const [more, setMore] = useState<UploadItem[]>([]);
  const [busy, setBusy] = useState(false);
  const form = useQuery({ queryKey: ['complaint-form', 'public'], queryFn: () => api.get<ComplaintFormDefinition>('/public/complaint-form', undefined, { auth: false }), staleTime: 300_000 });

  const uploadMore = async () => {
    if (!result.uploadToken || more.some((m) => !m.evidenceType)) return;
    setBusy(true);
    const outcome = await uploadSequentially(
      more,
      (updater) => setMore((prev) => updater(prev)),
      (item, onProgress) => {
        const fd = new FormData();
        fd.append('file', item.file);
        fd.append('evidenceType', item.evidenceType ?? '');
        if (item.description) fd.append('description', item.description);
        return uploadWithProgress<EvidenceItem>(`/public/complaints/${encodeURIComponent(result.referenceNumber)}/attachments`, fd, { headers: { 'X-Upload-Token': result.uploadToken ?? '' }, onProgress, auth: false });
      },
      (err) => describeError(err, t),
    );
    setBusy(false);
    if (outcome.succeeded) toast.success(t('evidence.uploaded', { name: `${outcome.succeeded}` }));
  };

  return (
    <div className="stack-lg">
      <Alert tone="success" title={<span role="heading" aria-level={1}>{t('portal.submittedTitle')}</span>}>
        {t('portal.submittedMessage')}
      </Alert>
      <div className="grid-2">
        <CopyValue label={t('portal.referenceNumber')} value={result.referenceNumber} />
        <CopyValue label={t('portal.trackingCode')} value={result.trackingCode} />
      </div>
      <Alert tone="warning">{t('portal.trackingCodeWarning')}</Alert>
      <div className="cluster">
        <StatusBadge status={result.status} />
        <span className="text-muted">{t('portal.submittedOn')}: {fmt.dateTime(result.submittedAt)}</span>
      </div>
      {result.possibleDuplicate && <Alert tone="info">{t('portal.possibleDuplicate')}</Alert>}
      {uploads.length > 0 && (
        <Card title={t('portal.attachmentResults')}>
          <ul className="stack-sm">
            {uploads.map((u) => (
              <li key={u.id}>{u.status === 'done' ? t('portal.uploaded', { name: u.file.name }) : t('portal.uploadFailed', { name: u.file.name, reason: u.error ?? '' })}</li>
            ))}
          </ul>
        </Card>
      )}
      {result.uploadToken && form.data && (
        <Card title={t('portal.addMoreFiles')}>
          <div className="stack">
            <FileUploader items={more} onItemsChange={setMore} policy={form.data.upload} evidenceTypes={form.data.evidenceTypes} showDescription disabled={busy} />
            {more.some((m) => m.status !== 'done') && (
              <Button variant="primary" onClick={() => void uploadMore()} loading={busy} disabled={more.some((m) => !m.evidenceType && m.status !== 'done')} style={{ alignSelf: 'flex-start' }}>
                {t('actions.upload')}
              </Button>
            )}
          </div>
        </Card>
      )}
      <div className="cluster">
        <Link className="btn btn--primary" to={`/portal/track?reference=${encodeURIComponent(result.referenceNumber)}`}>{t('portal.goToTracking')}</Link>
        <Button variant="secondary" onClick={onReset}>{t('portal.submitAnother')}</Button>
      </div>
    </div>
  );
}
