import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { LogIn, LogOut, Plus } from 'lucide-react';
import { api, ApiError } from '../../../core/api/client';
import type { CitizenCodeSent, CitizenComplaintItem, LoginResponse, PublicTrackingResult } from '../../../core/api/contracts';
import { useTenant } from '../../../core/configuration/TenantProvider';
import { describeError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { Alert } from '../../../design-system/components/Alert';
import { StatusBadge, Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { CharacterCounter, FormField } from '../../../design-system/components/forms/FormField';
import { RadioGroup, TextArea, TextInput } from '../../../design-system/components/forms/controls';
import { KeyValueList } from '../../../design-system/components/KeyValue';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../../design-system/patterns/States';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import { CodeField, codeIsComplete } from '../../auth/mfa/MfaParts';
import { citizenGet, citizenPost, citizenSession, ensureCitizenToken, signOutCitizen } from './citizenSession';

function useCitizenEnabled() {
  const { profile } = useTenant();
  return profile?.publicPortal.citizenRegistration === true;
}

/** Sends the visitor to sign-in when there is no citizen session. */
function useRequireCitizen() {
  const navigate = useNavigate();
  const [ready, setReady] = useState(false);
  useEffect(() => {
    let active = true;
    void ensureCitizenToken().then((token) => {
      if (!active) return;
      if (token) setReady(true);
      else navigate('/portal/account/sign-in', { replace: true });
    }).catch(() => navigate('/portal/account/sign-in', { replace: true }));
    return () => { active = false; };
  }, [navigate]);
  return ready;
}

/** Sign in (or create an account) with a one-time code sent by email or SMS; this also verifies the contact. */
export function CitizenSignInPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const enabled = useCitizenEnabled();
  const [channel, setChannel] = useState<'email' | 'sms'>('email');
  const [destination, setDestination] = useState('');
  const [fullName, setFullName] = useState('');
  const [sent, setSent] = useState<CitizenCodeSent | null>(null);
  const [code, setCode] = useState('');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  useDocumentTitle(t('citizen.signInTitle'));

  if (!enabled) return <Alert tone="info">{t('citizen.notAvailable')}</Alert>;

  const send = async (event?: React.FormEvent) => {
    event?.preventDefault();
    if (!destination.trim()) return setErrors({ destination: t('validation.required') });
    setBusy(true);
    setError(null);
    setErrors({});
    try {
      setSent(await api.post<CitizenCodeSent>('/citizen/auth/code', { channel, destination: destination.trim() }, { auth: false }));
      setCode('');
    } catch (err) {
      setErrors(mapFieldErrors(err));
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const verify = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!codeIsComplete(code, false)) return setError(t('mfa.codeIncomplete'));
    setBusy(true);
    setError(null);
    try {
      citizenSession.set(await api.post<LoginResponse>('/citizen/auth/verify', { channel, destination: destination.trim(), code, fullName: fullName.trim() || null }, { auth: false }));
      navigate('/portal/account', { replace: true });
    } catch (err) {
      setCode('');
      setError(err instanceof ApiError && err.status === 401 ? t('mfa.invalidCode') : describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <PageHeader title={t('citizen.signInTitle')} description={t('citizen.signInDescription')} />
      <Card>
        {!sent ? (
          <form className="stack" noValidate onSubmit={(e) => void send(e)}>
            {error && <Alert tone="danger" role="alert">{error}</Alert>}
            <fieldset className="stack-sm" style={{ border: 0, padding: 0, margin: 0 }}>
              <legend className="field__label">{t('citizen.channel')}</legend>
              <RadioGroup name="citizen-channel" inline value={channel} onChange={(v) => { setChannel(v as 'email' | 'sms'); setDestination(''); }}
                options={[{ value: 'email', label: t('citizen.byEmail') }, { value: 'sms', label: t('citizen.bySms') }]} />
            </fieldset>
            <FormField id="citizen-destination" label={channel === 'email' ? t('portal.email') : t('portal.phone')} required error={errors.destination}>
              {(aria) => <TextInput {...aria} type={channel === 'email' ? 'email' : 'tel'} autoComplete={channel === 'email' ? 'email' : 'tel'} value={destination} onChange={(e) => setDestination(e.target.value)} maxLength={200} />}
            </FormField>
            <Button type="submit" variant="primary" loading={busy} style={{ alignSelf: 'flex-start' }}>{t('citizen.sendCode')}</Button>
          </form>
        ) : (
          <form className="stack" noValidate onSubmit={(e) => void verify(e)}>
            <Alert tone="info" role="status">{t('mfa.codeSent', { destination: sent.sentTo })}</Alert>
            {error && <Alert tone="danger" role="alert">{error}</Alert>}
            <CodeField id="citizen-code" value={code} onChange={setCode} />
            <FormField id="citizen-name" label={t('portal.fullName')} help={t('citizen.nameHelp')}>
              {(aria) => <TextInput {...aria} autoComplete="name" value={fullName} onChange={(e) => setFullName(e.target.value)} maxLength={200} />}
            </FormField>
            <div className="cluster">
              <Button type="submit" variant="primary" loading={busy} icon={<LogIn size={18} aria-hidden="true" />}>{t('actions.signIn')}</Button>
              <Button variant="link" onClick={() => void send()}>{t('mfa.resendCode')}</Button>
              <Button variant="link" onClick={() => setSent(null)}>{t('citizen.changeContact')}</Button>
            </div>
          </form>
        )}
      </Card>
    </>
  );
}

/** The signed-in citizen's complaints. */
export function CitizenComplaintsPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const navigate = useNavigate();
  const ready = useRequireCitizen();
  useDocumentTitle(t('citizen.myComplaints'));
  const list = useQuery({ queryKey: ['citizen-complaints'], queryFn: () => citizenGet<CitizenComplaintItem[]>('/citizen/complaints'), enabled: ready });

  if (!ready) return <LoadingState variant="detail" rows={2} />;
  return (
    <>
      <PageHeader
        title={t('citizen.myComplaints')}
        description={citizenSession.name() ? t('citizen.signedInAs', { name: citizenSession.name() }) : undefined}
        actions={
          <>
            <Link to="/portal/submit" className="btn btn--primary"><Plus size={18} aria-hidden="true" />{t('citizen.newComplaint')}</Link>
            <Button variant="ghost" icon={<LogOut size={18} aria-hidden="true" />} onClick={() => void signOutCitizen().then(() => navigate('/portal'))}>{t('actions.signOut')}</Button>
          </>
        }
      />
      {list.isPending && <LoadingState rows={3} />}
      {list.isError && <ErrorState message={describeError(list.error, t)} onRetry={() => void list.refetch()} />}
      {list.data && list.data.length === 0 && <EmptyState title={t('citizen.noComplaints')} message={t('citizen.noComplaintsHelp')} />}
      {list.data && list.data.length > 0 && (
        <ul className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {list.data.map((c) => (
            <li key={c.id}>
              <Card title={<Link to={`/portal/account/complaints/${c.id}`} className="mono">{c.referenceNumber}</Link>} actions={<StatusBadge status={c.status} />}>
                <div className="cluster text-small text-muted">
                  <span>{c.category}</span>
                  <span>{t('portal.submittedOn')}: {fmt.date(c.submittedAt)}</span>
                  <span>{t('portal.lastUpdated')}: {fmt.date(c.lastUpdatedAt)}</span>
                  {c.awaitingResponse && <Badge tone="warning">{t('citizen.awaitingYou')}</Badge>}
                </div>
              </Card>
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

/** One complaint of the signed-in citizen, with the reply form when information was requested. */
export function CitizenComplaintPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const fmt = useFormatters();
  const ready = useRequireCitizen();
  const [message, setMessage] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [sentReply, setSentReply] = useState(false);
  const [busy, setBusy] = useState(false);
  const detail = useQuery({ queryKey: ['citizen-complaint', id], queryFn: () => citizenGet<PublicTrackingResult>(`/citizen/complaints/${id}`), enabled: ready });
  useDocumentTitle(detail.data?.referenceNumber ?? t('citizen.myComplaints'));

  if (!ready || detail.isPending) return <LoadingState variant="detail" rows={3} />;
  if (detail.isError) return <ErrorState message={describeError(detail.error, t)} onRetry={() => void detail.refetch()} />;
  const r = detail.data;

  const reply = async (event: React.FormEvent) => {
    event.preventDefault();
    if (message.trim().length < 5) return setError(t('validation.minLength', { min: 5 }));
    setBusy(true);
    setError(null);
    try {
      await citizenPost<PublicTrackingResult>(`/citizen/complaints/${id}/respond`, { message: message.trim() });
      setSentReply(true);
      setMessage('');
      void detail.refetch();
    } catch (err) {
      setError(mapFieldErrors(err).message ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <PageHeader title={r.referenceNumber} breadcrumbs={[{ label: t('citizen.myComplaints'), to: '/portal/account' }, { label: r.referenceNumber }]} meta={<StatusBadge status={r.status} />} />
      <div className="stack-lg">
        <Card>
          <KeyValueList
            items={[
              { key: 'stage', term: t('portal.currentStage'), value: r.stage },
              { key: 'category', term: t('portal.category'), value: r.category },
              { key: 'submitted', term: t('portal.submittedOn'), value: fmt.dateTime(r.submittedAt) },
              { key: 'updated', term: t('portal.lastUpdated'), value: fmt.dateTime(r.lastUpdatedAt) },
              { key: 'decision', term: t('portal.decision'), value: r.decision ? `${r.decision.type} (${t('portal.decisionNumber')} ${r.decision.number}, ${fmt.date(r.decision.decidedAt)})` : null, hidden: !r.decision },
            ]}
          />
        </Card>
        {r.informationRequested && (
          <Card title={t('portal.informationRequested')}>
            <form className="stack" noValidate onSubmit={(e) => void reply(e)}>
              {r.requestedInformation && <Alert tone="warning">{r.requestedInformation}</Alert>}
              {error && <Alert tone="danger" role="alert">{error}</Alert>}
              <FormField id="citizen-reply" label={t('portal.respond')} help={t('portal.respondHelp')} required footer={<CharacterCounter value={message} max={3000} />}>
                {(aria) => <TextArea {...aria} value={message} rows={6} maxLength={3050} onChange={(e) => setMessage(e.target.value)} />}
              </FormField>
              <Button type="submit" variant="primary" loading={busy} style={{ alignSelf: 'flex-start' }}>{t('portal.sendResponse')}</Button>
            </form>
          </Card>
        )}
        {sentReply && <Alert tone="success" role="status">{t('portal.responseSent')}</Alert>}
        <Card title={t('portal.progress')}>
          <ol className="timeline">
            {r.timeline.map((entry, idx) => (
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
    </>
  );
}
