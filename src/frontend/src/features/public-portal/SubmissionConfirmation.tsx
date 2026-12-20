import { useState } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { Copy, CircleCheck, Download } from 'lucide-react';
import { api } from '../../core/api/client';
import { downloadPostedFile, uploadWithProgress } from '../../core/api/transfer';
import type { ComplaintFormDefinition, EvidenceItem, PublicTrackingResult } from '../../core/api/contracts';
import { useTenant } from '../../core/configuration/TenantProvider';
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
import { RatingWidget } from './RatingWidget';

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

/**
 * Confirmation after a public submission: reference, one-time tracking code, the registration receipt (issued at
 * submission), the documents attached, an optional rating of the application experience, and further files.
 */
export function SubmissionConfirmation({ submission, onReset }: { submission: ComplaintFormResult; onReset: () => void }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const { profile } = useTenant();
  const { result, uploads } = submission;
  const [more, setMore] = useState<UploadItem[]>([]);
  const [busy, setBusy] = useState(false);
  const [downloading, setDownloading] = useState(false);
  const credentials = { referenceNumber: result.referenceNumber, trackingCode: result.trackingCode };
  const form = useQuery({ queryKey: ['complaint-form', 'public'], queryFn: () => api.get<ComplaintFormDefinition>('/public/complaint-form', undefined, { auth: false }), staleTime: 300_000 });
  const tracking = useQuery({
    queryKey: ['tracking', result.referenceNumber],
    queryFn: () => api.post<PublicTrackingResult>('/public/complaints/track', credentials, { auth: false }),
    enabled: !!result.hasReceipt || !!profile?.publicPortal.rating,
  });
  const receipt = tracking.data?.documents?.[0];

  const downloadReceipt = async () => {
    if (!receipt) return;
    setDownloading(true);
    try {
      await downloadPostedFile(`/public/complaints/documents/${receipt.id}`, credentials, `receipt-${result.referenceNumber}.pdf`);
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setDownloading(false);
    }
  };

  const uploadMore = async () => {
    if (more.some((m) => !m.evidenceType)) return;
    setBusy(true);
    const outcome = await uploadSequentially(
      more,
      (updater) => setMore((prev) => updater(prev)),
      (item, onProgress) => {
        const fd = new FormData();
        fd.append('file', item.file);
        fd.append('evidenceType', item.evidenceType ?? '');
        fd.append('referenceNumber', result.referenceNumber);
        fd.append('trackingCode', result.trackingCode);
        if (item.description) fd.append('description', item.description);
        return uploadWithProgress<EvidenceItem>('/public/complaints/attachments', fd, { onProgress, auth: false });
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
      {result.escalatedFrom && <Alert tone="info">{t('track.escalatedFrom', { reference: result.escalatedFrom })}</Alert>}
      {result.possibleDuplicate && <Alert tone="info">{t('portal.possibleDuplicate')}</Alert>}
      {!!result.attachedFiles && <p>{t('apply.attachedFiles', { count: result.attachedFiles })}</p>}
      {result.hasReceipt && (
        <Card title={t('apply.receipt')}>
          <div className="stack-sm">
            <p className="text-muted">{t('apply.receiptHelp')}</p>
            <Button variant="secondary" icon={<Download size={18} aria-hidden="true" />} onClick={() => void downloadReceipt()} loading={downloading || tracking.isPending}
              disabled={!receipt} style={{ alignSelf: 'flex-start' }}>
              {t('apply.downloadReceipt')}
            </Button>
          </div>
        </Card>
      )}
      {uploads.length > 0 && (
        <Card title={t('portal.attachmentResults')}>
          <ul className="stack-sm">
            {uploads.map((u) => (
              <li key={u.id}>{u.status === 'done' ? t('portal.uploaded', { name: u.file.name }) : t('portal.uploadFailed', { name: u.file.name, reason: u.error ?? '' })}</li>
            ))}
          </ul>
        </Card>
      )}
      {profile?.publicPortal.rating && tracking.data?.ratingStages?.includes('intake') && (
        <Card title={t('track.rateTitle')}>
          <RatingWidget referenceNumber={result.referenceNumber} trackingCode={result.trackingCode} stage="intake" question={t('track.rateIntake')}
            existing={tracking.data.ratings?.find((r) => r.stage === 'intake')} onRated={() => void tracking.refetch()} />
        </Card>
      )}
      {form.data && (
        <Card title={t('portal.addMoreFiles')}>
          <div className="stack">
            <p className="text-muted text-small">{t('track.addDocumentsIntro')}</p>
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
