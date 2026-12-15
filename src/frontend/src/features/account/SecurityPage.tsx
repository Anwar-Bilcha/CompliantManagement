import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { KeyRound, ShieldCheck, ShieldOff } from 'lucide-react';
import { api } from '../../core/api/client';
import type { MfaEnabledResult, MfaMethod, MfaSetupResult, MfaStatus } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { Dialog } from '../../design-system/components/Dialog';
import { RadioGroup } from '../../design-system/components/forms/controls';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { CodeField, codeIsComplete, methodHelp, RecoveryCodes, SetupInstructions } from '../auth/mfa/MfaParts';

const KEY = ['me-mfa'];

/** Set up two-step verification: choose a method, confirm a code, keep the recovery codes. */
function EnableDialog({ status, onClose }: { status: MfaStatus; onClose: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [method, setMethod] = useState<MfaMethod>(status.availableMethods[0] ?? 'totp');
  const [setup, setSetup] = useState<MfaSetupResult | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const start = async () => {
    setBusy(true);
    setError(null);
    try {
      setSetup(await api.post<MfaSetupResult>('/me/mfa/setup', { method }));
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const confirm = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!codeIsComplete(code, false)) return setError(t('mfa.codeIncomplete'));
    setBusy(true);
    setError(null);
    try {
      const result = await api.post<MfaEnabledResult>('/me/mfa/confirm', { code });
      queryClient.setQueryData(KEY, result.status);
      setCodes(result.recoveryCodes);
    } catch (err) {
      setCode('');
      setError(mapFieldErrors(err).code ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open onClose={onClose} busy={busy} title={t('security.enable')}>
      {codes ? (
        <RecoveryCodes codes={codes} onDone={onClose} />
      ) : !setup ? (
        <div className="stack">
          {error && <Alert tone="danger" role="alert">{error}</Alert>}
          <fieldset className="stack-sm" style={{ border: 0, padding: 0, margin: 0 }}>
            <legend className="field__label">{t('mfa.chooseMethod')}</legend>
            <RadioGroup
              name="enable-method"
              value={method}
              onChange={(v) => setMethod(v as MfaMethod)}
              options={status.availableMethods.map((m) => ({ value: m, label: t(`mfa.methods.${m}`), hint: t(`mfa.methodHelp.${m}`, { destination: m === 'email' ? status.emailHint : status.phoneHint }) }))}
            />
          </fieldset>
          <div className="cluster">
            <Button variant="secondary" onClick={onClose}>{t('actions.cancel')}</Button>
            <Button variant="primary" loading={busy} onClick={() => void start()}>{t('mfa.continue')}</Button>
          </div>
        </div>
      ) : (
        <form className="stack" noValidate onSubmit={(e) => void confirm(e)}>
          {error && <Alert tone="danger" role="alert">{error}</Alert>}
          <SetupInstructions setup={setup} />
          <CodeField id="enable-code" value={code} onChange={setCode} />
          <div className="cluster">
            <Button variant="secondary" onClick={onClose}>{t('actions.cancel')}</Button>
            <Button type="submit" variant="primary" loading={busy}>{t('mfa.verify')}</Button>
          </div>
        </form>
      )}
    </Dialog>
  );
}

/** Confirms a sensitive change (switching off, new recovery codes) with a current code or a recovery code. */
function CodeDialog({ status, title, help, onConfirm, onClose }: {
  status: MfaStatus;
  title: string;
  help: string;
  onConfirm: (method: string, code: string) => Promise<void>;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [recovery, setRecovery] = useState(false);
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const method = status.method ?? 'totp';

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!codeIsComplete(code, recovery)) return setError(t('mfa.codeIncomplete'));
    setBusy(true);
    setError(null);
    try {
      await onConfirm(recovery ? 'recovery' : method, code);
    } catch (err) {
      setCode('');
      setError(mapFieldErrors(err).code ?? describeError(err, t));
      setBusy(false);
    }
  };

  const send = async () => {
    try {
      await api.post('/me/mfa/send');
      setNotice(t('mfa.codeSent', { destination: method === 'email' ? status.emailHint : status.phoneHint }));
    } catch (err) {
      setError(describeError(err, t));
    }
  };

  return (
    <Dialog open onClose={onClose} busy={busy} title={title}>
      <form className="stack" noValidate onSubmit={(e) => void submit(e)}>
        <p className="text-muted">{help}</p>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        {notice && !error && <Alert tone="info" role="status">{notice}</Alert>}
        <CodeField id="confirm-code" value={code} onChange={setCode} recovery={recovery} help={methodHelp(t, recovery ? 'recovery' : method, status)} />
        <div className="cluster">
          {!recovery && method !== 'totp' && <Button variant="link" onClick={() => void send()}>{t('mfa.sendCode')}</Button>}
          <Button variant="link" onClick={() => { setRecovery(!recovery); setCode(''); }}>{recovery ? t('mfa.useMethod') : t('mfa.useRecovery')}</Button>
        </div>
        <div className="cluster">
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" variant="primary" loading={busy}>{t('actions.confirm')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Account security for staff and platform administrators. Two-step verification is optional unless an administrator requires it. */
export function SecurityPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [dialog, setDialog] = useState<'enable' | 'disable' | 'codes' | null>(null);
  const [newCodes, setNewCodes] = useState<string[] | null>(null);
  useDocumentTitle(t('security.title'));
  const status = useQuery({ queryKey: KEY, queryFn: () => api.get<MfaStatus>('/me/mfa') });

  if (status.isPending) return <LoadingState variant="detail" rows={3} />;
  if (status.isError) return <ErrorState message={describeError(status.error, t)} onRetry={() => void status.refetch()} />;
  const s = status.data;

  return (
    <div className="stack-lg">
      <PageHeader title={t('security.title')} description={t('security.description')} />
      <Card
        title={t('mfa.title')}
        actions={s.enabled ? <Badge tone="success" icon={<ShieldCheck size={14} aria-hidden="true" />}>{t('security.on')}</Badge> : <Badge tone="neutral">{t('security.off')}</Badge>}
      >
        <div className="stack">
          {s.enabled ? (
            <p>{t('security.onWith', { method: t(`mfa.methods.${s.method}`) })} {s.enrolledAt && <span className="text-muted text-small">{t('security.enrolledOn', { date: fmt.date(s.enrolledAt) })}</span>}</p>
          ) : (
            <p>{t('security.offHelp')}</p>
          )}
          {s.required && <Alert tone="info">{t('security.required')}</Alert>}
          {s.enabled && <p className="text-small text-muted">{t('security.recoveryRemaining', { count: s.recoveryCodesRemaining })}</p>}
          {newCodes && <RecoveryCodes codes={newCodes} onDone={() => setNewCodes(null)} />}
          <div className="cluster">
            <Button variant={s.enabled ? 'secondary' : 'primary'} icon={<ShieldCheck size={16} aria-hidden="true" />} onClick={() => setDialog('enable')}>
              {s.enabled ? t('security.change') : t('security.enable')}
            </Button>
            {s.enabled && (
              <Button variant="secondary" icon={<KeyRound size={16} aria-hidden="true" />} onClick={() => setDialog('codes')}>{t('security.regenerate')}</Button>
            )}
            {s.enabled && !s.required && (
              <Button variant="danger" icon={<ShieldOff size={16} aria-hidden="true" />} onClick={() => setDialog('disable')}>{t('security.disable')}</Button>
            )}
          </div>
        </div>
      </Card>
      {dialog === 'enable' && <EnableDialog status={s} onClose={() => { setDialog(null); void status.refetch(); }} />}
      {dialog === 'disable' && (
        <CodeDialog
          status={s}
          title={t('security.disableTitle')}
          help={t('security.confirmHelp')}
          onClose={() => setDialog(null)}
          onConfirm={async (method, code) => {
            queryClient.setQueryData(KEY, await api.post<MfaStatus>('/me/mfa/disable', { method, code }));
            setDialog(null);
            toast.success(t('security.disabled'));
          }}
        />
      )}
      {dialog === 'codes' && (
        <CodeDialog
          status={s}
          title={t('security.regenerate')}
          help={t('security.regenerateHelp')}
          onClose={() => setDialog(null)}
          onConfirm={async (method, code) => {
            const result = await api.post<MfaEnabledResult>('/me/mfa/recovery-codes', { method, code });
            queryClient.setQueryData(KEY, result.status);
            setNewCodes(result.recoveryCodes);
            setDialog(null);
          }}
        />
      )}
    </div>
  );
}
