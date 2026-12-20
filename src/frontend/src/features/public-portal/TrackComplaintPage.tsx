import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { ArrowUpRight, Download, Search } from 'lucide-react';
import { api, ApiError, newIdempotencyKey } from '../../core/api/client';
import { downloadPostedFile, uploadWithProgress } from '../../core/api/transfer';
import type { EvidenceItem, PublicTrackingResult } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { StatusBadge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { CharacterCounter, FormField } from '../../design-system/components/forms/FormField';
import { TextArea, TextInput } from '../../design-system/components/forms/controls';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { FileUploader, type UploadItem } from '../../shared/components/FileUploader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { uploadSequentially } from '../../shared/utilities/uploads';
import { RatingWidget } from './RatingWidget';
import { ESCALATION_SESSION_KEY } from './SubmitComplaintPage';

export function TrackComplaintPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const [reference, setReference] = useState(params.get('reference') ?? '');
  const [code, setCode] = useState('');
  const [errors, setErrors] = useState<Record<string, string | undefined>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<PublicTrackingResult | null>(null);
  const [message, setMessage] = useState('');
  const [responseError, setResponseError] = useState<string | null>(null);
  const [responding, setResponding] = useState(false);
  const [responded, setResponded] = useState(false);
  const [files, setFiles] = useState<UploadItem[]>([]);
  const [uploading, setUploading] = useState(false);
  const [downloading, setDownloading] = useState<string | null>(null);
  useDocumentTitle(t('portal.trackTitle'));

  const credentials = () => ({ referenceNumber: result?.referenceNumber ?? reference.trim(), trackingCode: code.trim() });

  const refresh = async () => {
    const r = await api.post<PublicTrackingResult>('/public/complaints/track', credentials(), { auth: false });
    setResult(r);
  };

  const track = async (event: React.FormEvent) => {
    event.preventDefault();
    const next: Record<string, string | undefined> = {};
    if (!reference.trim()) next.reference = t('validation.required');
    if (!code.trim()) next.code = t('validation.required');
    setErrors(next);
    if (next.reference || next.code) {
      document.getElementById(next.reference ? 'track-reference' : 'track-code')?.focus();
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const r = await api.post<PublicTrackingResult>('/public/complaints/track', { referenceNumber: reference.trim(), trackingCode: code.trim() }, { auth: false });
      setResult(r);
      setResponded(false);
      setFiles([]);
    } catch (err) {
      setResult(null);
      setError(err instanceof ApiError && (err.status === 404 || err.status === 400) ? t('portal.trackNotFound') : describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const respond = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!result) return;
    if (message.trim().length < 5) {
      setResponseError(t('validation.minLength', { min: 5 }));
      document.getElementById('track-response')?.focus();
      return;
    }
    setResponding(true);
    setResponseError(null);
    try {
      const r = await api.post<PublicTrackingResult>('/public/complaints/respond', { referenceNumber: result.referenceNumber, trackingCode: code.trim(), message: message.trim() }, { auth: false, idempotencyKey: newIdempotencyKey() });
      setResult(r);
      setMessage('');
      setResponded(true);
    } catch (err) {
      setResponseError(mapFieldErrors(err).message ?? describeError(err, t));
    } finally {
      setResponding(false);
    }
  };

  const download = async (documentId: string) => {
    setDownloading(documentId);
    try {
      await downloadPostedFile(`/public/complaints/documents/${documentId}`, credentials());
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setDownloading(null);
    }
  };

  const uploadFiles = async () => {
    if (!result || files.some((f) => !f.evidenceType && f.status !== 'done')) return;
    setUploading(true);
    const outcome = await uploadSequentially(
      files,
      (updater) => setFiles((prev) => updater(prev)),
      (item, onProgress) => {
        const fd = new FormData();
        fd.append('file', item.file);
        fd.append('evidenceType', item.evidenceType ?? '');
        fd.append('referenceNumber', result.referenceNumber);
        fd.append('trackingCode', code.trim());
        if (item.description) fd.append('description', item.description);
        return uploadWithProgress<EvidenceItem>('/public/complaints/attachments', fd, { onProgress, auth: false });
      },
      (err) => describeError(err, t),
    );
    setUploading(false);
    if (outcome.succeeded) toast.success(t('track.uploaded', { count: outcome.succeeded }));
  };

  /** Hands the reference and tracking code to the application page (this tab only) and opens the next-tier form. */
  const escalate = () => {
    if (!result) return;
    try {
      sessionStorage.setItem(ESCALATION_SESSION_KEY, JSON.stringify({ referenceNumber: result.referenceNumber, trackingCode: code.trim() }));
    } catch {
      /* without session storage the applicant re-enters the tracking code on the form */
    }
    navigate(`/portal/submit?escalate=${encodeURIComponent(result.referenceNumber)}`);
  };

  const decisionRating = result?.ratingStages?.includes('decision');
  return (
    <>
      <PageHeader title={t('portal.trackTitle')} description={t('portal.trackIntro')} breadcrumbs={[{ label: t('portal.title'), to: '/portal' }, { label: t('portal.trackTitle') }]} />
      <Card>
        <form className="stack" noValidate onSubmit={track}>
          <div className="grid-2">
            <FormField id="track-reference" label={t('portal.referenceNumber')} required showOptional={false} error={errors.reference}>
              {(aria) => <TextInput {...aria} value={reference} onChange={(e) => setReference(e.target.value)} autoCapitalize="characters" spellCheck={false} maxLength={60} />}
            </FormField>
            <FormField id="track-code" label={t('portal.trackingCode')} required showOptional={false} error={errors.code}>
              {(aria) => <TextInput {...aria} value={code} onChange={(e) => setCode(e.target.value)} autoComplete="off" spellCheck={false} maxLength={40} />}
            </FormField>
          </div>
          {error && <Alert tone="danger" role="alert">{error}</Alert>}
          <Button type="submit" variant="primary" icon={<Search size={18} aria-hidden="true" />} loading={busy} style={{ alignSelf: 'flex-start' }}>
            {t('portal.track')}
          </Button>
        </form>
      </Card>

      {result && (
        <div className="stack-lg" aria-live="polite">
          <Card title={result.referenceNumber} actions={<StatusBadge status={result.status} />}>
            <KeyValueList
              items={[
                { key: 'service', term: t('track.service'), value: result.service, hidden: !result.service },
                { key: 'stage', term: t('portal.currentStage'), value: result.stage },
                { key: 'category', term: t('portal.category'), value: result.category },
                { key: 'submitted', term: t('portal.submittedOn'), value: fmt.dateTime(result.submittedAt) },
                { key: 'updated', term: t('portal.lastUpdated'), value: fmt.dateTime(result.lastUpdatedAt) },
                { key: 'decision', term: t('portal.decision'), value: result.decision ? `${result.decision.type} (${t('portal.decisionNumber')} ${result.decision.number}, ${fmt.date(result.decision.decidedAt)})` : null, hidden: !result.decision },
                { key: 'from', term: t('track.escalatedFromTerm'), value: result.escalatedFrom, hidden: !result.escalatedFrom },
                { key: 'to', term: t('track.escalatedToTerm'), value: result.escalatedTo, hidden: !result.escalatedTo },
              ]}
            />
          </Card>

          {result.informationRequested && (
            <Card title={t('portal.informationRequested')}>
              <form className="stack" noValidate onSubmit={respond}>
                {result.requestedInformation && <Alert tone="warning">{result.requestedInformation}</Alert>}
                <FormField id="track-response" label={t('portal.respond')} help={t('portal.respondHelp')} required error={responseError} footer={<CharacterCounter value={message} max={3000} />}>
                  {(aria) => <TextArea {...aria} value={message} rows={6} maxLength={3050} onChange={(e) => setMessage(e.target.value)} />}
                </FormField>
                <Button type="submit" variant="primary" loading={responding} style={{ alignSelf: 'flex-start' }}>{t('portal.sendResponse')}</Button>
              </form>
            </Card>
          )}
          {responded && <Alert tone="success" role="status">{t('portal.responseSent')}</Alert>}

          {!!result.documents?.length && (
            <Card title={t('track.documents')}>
              <ul className="stack-sm">
                {result.documents.map((d) => (
                  <li key={d.id} className="spread">
                    <span>{d.title} <span className="text-muted text-small">({fmt.date(d.issuedAt)} · {d.verificationCode})</span></span>
                    <Button variant="secondary" size="sm" icon={<Download size={16} aria-hidden="true" />} loading={downloading === d.id}
                      onClick={() => void download(d.id)} aria-label={`${t('actions.download')}: ${d.title}`}>
                      {t('actions.download')}
                    </Button>
                  </li>
                ))}
              </ul>
            </Card>
          )}

          {result.escalation && (result.escalation.available || result.decision) && !result.escalatedTo && (
            <Card title={t('track.escalationTitle', { target: result.escalation.target.label })}>
              <div className="stack">
                {result.escalation.available ? (
                  <>
                    <p>{t('track.escalationText', { target: result.escalation.target.label })}</p>
                    {result.escalation.deadline && <p className="text-muted">{t('track.escalationDeadline', { date: fmt.date(result.escalation.deadline) })}</p>}
                    <Button variant="primary" icon={<ArrowUpRight size={18} aria-hidden="true" />} onClick={escalate} style={{ alignSelf: 'flex-start' }}>
                      {t('track.escalate', { target: result.escalation.target.label })}
                    </Button>
                  </>
                ) : (
                  result.escalation.reason && <Alert tone="info">{result.escalation.reason}</Alert>
                )}
              </div>
            </Card>
          )}
          {result.escalatedTo && <Alert tone="info">{t('track.escalatedTo', { reference: result.escalatedTo })}</Alert>}

          {result.ratingStages && result.ratingStages.length > 0 && (
            <Card title={t('track.rateTitle')}>
              <div className="stack-lg">
                <RatingWidget referenceNumber={result.referenceNumber} trackingCode={code.trim()} stage="intake" question={t('track.rateIntake')}
                  existing={result.ratings?.find((r) => r.stage === 'intake')} onRated={setResult} />
                {decisionRating && (
                  <RatingWidget referenceNumber={result.referenceNumber} trackingCode={code.trim()} stage="decision" question={t('track.rateDecision')}
                    existing={result.ratings?.find((r) => r.stage === 'decision')} onRated={setResult} />
                )}
              </div>
            </Card>
          )}

          {result.canUpload && result.upload && result.evidenceTypes && (
            <Card title={t('track.addDocuments')}>
              <div className="stack">
                <p className="text-muted text-small">{t('track.addDocumentsIntro')}</p>
                <FileUploader items={files} onItemsChange={setFiles} policy={result.upload} evidenceTypes={result.evidenceTypes} showDescription disabled={uploading} />
                {files.some((f) => f.status !== 'done') && (
                  <Button variant="primary" onClick={() => void uploadFiles().then(() => refresh().catch(() => undefined))} loading={uploading}
                    disabled={files.some((f) => !f.evidenceType && f.status !== 'done')} style={{ alignSelf: 'flex-start' }}>
                    {t('actions.upload')}
                  </Button>
                )}
              </div>
            </Card>
          )}

          <Card title={t('portal.progress')}>
            <ol className="timeline">
              {result.timeline.map((entry, idx) => (
                <li key={`${entry.at}-${idx}`} className="timeline__item">
                  <span className="timeline__icon" aria-hidden="true">{idx + 1}</span>
                  <div className="timeline__content">
                    <span className="timeline__title">{entry.label}</span>
                    <time className="timeline__meta" dateTime={entry.at}>{fmt.dateTime(entry.at)}</time>
                  </div>
                </li>
              ))}
            </ol>
          </Card>
        </div>
      )}
    </>
  );
}
