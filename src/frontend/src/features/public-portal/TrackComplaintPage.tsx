import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { Search } from 'lucide-react';
import { api, ApiError, newIdempotencyKey } from '../../core/api/client';
import type { PublicTrackingResult } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { Alert } from '../../design-system/components/Alert';
import { StatusBadge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { CharacterCounter, FormField } from '../../design-system/components/forms/FormField';
import { TextArea, TextInput } from '../../design-system/components/forms/controls';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function TrackComplaintPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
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
  useDocumentTitle(t('portal.trackTitle'));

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
                { key: 'stage', term: t('portal.currentStage'), value: result.stage },
                { key: 'category', term: t('portal.category'), value: result.category },
                { key: 'submitted', term: t('portal.submittedOn'), value: fmt.dateTime(result.submittedAt) },
                { key: 'updated', term: t('portal.lastUpdated'), value: fmt.dateTime(result.lastUpdatedAt) },
                { key: 'decision', term: t('portal.decision'), value: result.decision ? `${result.decision.type} (${t('portal.decisionNumber')} ${result.decision.number}, ${fmt.date(result.decision.decidedAt)})` : null, hidden: !result.decision },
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
