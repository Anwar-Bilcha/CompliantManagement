import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, Eye, EyeOff, LogIn, ShieldCheck } from 'lucide-react';
import { api, ApiError } from '../../core/api/client';
import type { MfaChallenge, MfaMethod, MfaSetupResult } from '../../core/api/contracts';
import { authBase, useAuth } from '../../core/auth/AuthProvider';
import { useTenant } from '../../core/configuration/TenantProvider';
import { describeError } from '../../core/error-handling/errors';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { FormField } from '../../design-system/components/forms/FormField';
import { RadioGroup, TextInput } from '../../design-system/components/forms/controls';
import { CodeField, codeIsComplete, methodHelp, RecoveryCodes, SetupInstructions } from './mfa/MfaParts';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { LanguageSwitcher } from '../../app/layouts/LanguageSwitcher';

/** Only same-application relative paths are accepted as return targets (prevents open redirects). */
function safeReturnUrl(value: string | null, fallback: string): string {
  if (!value || !value.startsWith('/') || value.startsWith('//')) return fallback;
  return value;
}

type Step =
  | { kind: 'credentials' }
  | { kind: 'verify'; challenge: MfaChallenge; recovery: boolean }
  | { kind: 'choose'; challenge: MfaChallenge }
  | { kind: 'confirm'; challenge: MfaChallenge; setup: MfaSetupResult }
  | { kind: 'recovery'; codes: string[] };

/**
 * Second sign-in step for accounts with two-step verification (optional per user), including first-time set-up when an
 * administrator requires it. Recovery codes issued at set-up are shown once before continuing.
 */
function TwoStep({ step, setStep, kind, onSignedIn }: {
  step: Exclude<Step, { kind: 'credentials' }>;
  setStep: (s: Step) => void;
  kind: 'tenant' | 'platform';
  onSignedIn: () => void;
}) {
  const { t } = useTranslation();
  const { completeMfa } = useAuth();
  const [code, setCode] = useState('');
  const [method, setMethod] = useState<MfaMethod>('totp');
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const autoSent = useRef<string | null>(null);
  const opts = { auth: false, tenant: kind === 'tenant' } as const;

  const sendCode = async (challenge: MfaChallenge) => {
    setError(null);
    try {
      await api.post(`${authBase(kind)}/mfa/send`, { challengeToken: challenge.challengeToken }, opts);
      setNotice(t('mfa.codeSent', { destination: challenge.method === 'email' ? challenge.emailHint : challenge.phoneHint }));
    } catch (err) {
      setError(describeError(err, t));
    }
  };

  // Email and SMS codes are sent as soon as the verification step opens.
  useEffect(() => {
    if (step.kind === 'verify' && !step.recovery && (step.challenge.method === 'email' || step.challenge.method === 'sms') && autoSent.current !== step.challenge.challengeToken) {
      autoSent.current = step.challenge.challengeToken;
      void sendCode(step.challenge);
    }
  }, [step]);

  const verify = async (event: React.FormEvent, challenge: MfaChallenge, usedMethod: string, recovery: boolean) => {
    event.preventDefault();
    if (!codeIsComplete(code, recovery)) {
      setError(t('mfa.codeIncomplete'));
      document.getElementById('mfa-code')?.focus();
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const { recoveryCodes } = await completeMfa(kind, challenge.challengeToken, usedMethod, code);
      if (recoveryCodes?.length) setStep({ kind: 'recovery', codes: recoveryCodes });
      else onSignedIn();
    } catch (err) {
      setCode('');
      if (err instanceof ApiError && err.code === 'auth.locked') setError(t('auth.locked'));
      else if (err instanceof ApiError && err.code === 'auth.mfaExpired') setError(t('mfa.expired'));
      else if (err instanceof ApiError && err.status === 401) setError(t('mfa.invalidCode'));
      else setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const back = (
    <Button variant="link" icon={<ArrowLeft size={16} aria-hidden="true" />} onClick={() => setStep({ kind: 'credentials' })}>{t('mfa.backToSignIn')}</Button>
  );

  if (step.kind === 'recovery') return <RecoveryCodes codes={step.codes} onDone={onSignedIn} doneLabel={t('mfa.savedAndContinue')} />;

  if (step.kind === 'choose') {
    const c = step.challenge;
    const options = c.methods.filter((m): m is MfaMethod => m !== 'recovery').map((m) => ({
      value: m, label: t(`mfa.methods.${m}`), hint: t(`mfa.methodHelp.${m}`, { destination: m === 'email' ? c.emailHint : c.phoneHint }),
    }));
    const start = async () => {
      setBusy(true);
      setError(null);
      try {
        const setup = await api.post<MfaSetupResult>(`${authBase(kind)}/mfa/setup`, { challengeToken: c.challengeToken, method }, opts);
        setCode('');
        setStep({ kind: 'confirm', challenge: c, setup });
      } catch (err) {
        setError(describeError(err, t));
      } finally {
        setBusy(false);
      }
    };
    return (
      <div className="stack">
        <h2 className="cluster"><ShieldCheck size={20} aria-hidden="true" />{t('mfa.setupRequiredTitle')}</h2>
        <p className="text-muted">{t('mfa.setupRequired')}</p>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <fieldset className="stack-sm" style={{ border: 0, padding: 0, margin: 0 }}>
          <legend className="field__label">{t('mfa.chooseMethod')}</legend>
          <RadioGroup name="mfa-method" options={options} value={method} onChange={(v) => setMethod(v as MfaMethod)} />
        </fieldset>
        <Button variant="primary" loading={busy} onClick={() => void start()}>{t('mfa.continue')}</Button>
        {back}
      </div>
    );
  }

  if (step.kind === 'confirm') {
    return (
      <form className="stack" noValidate onSubmit={(e) => void verify(e, step.challenge, step.setup.method, false)}>
        <h2>{t(`mfa.methods.${step.setup.method}`)}</h2>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <SetupInstructions setup={step.setup} />
        <CodeField id="mfa-code" value={code} onChange={setCode} />
        <Button type="submit" variant="primary" loading={busy}>{t('mfa.verify')}</Button>
        {back}
      </form>
    );
  }

  const c = step.challenge;
  const usual = c.method ?? 'totp';
  const used = step.recovery ? 'recovery' : usual;
  return (
    <form className="stack" noValidate onSubmit={(e) => void verify(e, c, used, step.recovery)}>
      <h2 className="cluster"><ShieldCheck size={20} aria-hidden="true" />{t('mfa.title')}</h2>
      {error && <Alert tone="danger" role="alert">{error}</Alert>}
      {notice && !error && <Alert tone="info" role="status">{notice}</Alert>}
      <CodeField id="mfa-code" value={code} onChange={setCode} recovery={step.recovery} help={methodHelp(t, used, c)} />
      <Button type="submit" variant="primary" loading={busy}>{t('mfa.verify')}</Button>
      <div className="cluster">
        {!step.recovery && (usual === 'email' || usual === 'sms') && (
          <Button variant="link" onClick={() => void sendCode(c)}>{t('mfa.resendCode')}</Button>
        )}
        <Button variant="link" onClick={() => { setCode(''); setError(null); setStep({ kind: 'verify', challenge: c, recovery: !step.recovery }); }}>
          {step.recovery ? t('mfa.useMethod') : t('mfa.useRecovery')}
        </Button>
      </div>
      {back}
    </form>
  );
}

export function LoginPage({ kind = 'tenant' }: { kind?: 'tenant' | 'platform' }) {
  const { t } = useTranslation();
  const { login, sessionExpired } = useAuth();
  const [step, setStep] = useState<Step>({ kind: 'credentials' });
  const { profile } = useTenant();
  const navigate = useNavigate();
  const location = useLocation();
  const [params] = useSearchParams();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [errors, setErrors] = useState<{ userName?: string; password?: string }>({});
  const [formError, setFormError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const platform = kind === 'platform';
  const signedOut = (location.state as { signedOut?: boolean } | null)?.signedOut;

  useDocumentTitle(platform ? t('auth.platformTitle') : t('auth.title'));
  const finish = () => navigate(safeReturnUrl(params.get('returnUrl'), platform ? '/platform/tenants' : '/dashboard'), { replace: true });

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (submitting) return;
    const next: typeof errors = {};
    if (!userName.trim()) next.userName = t('validation.required');
    if (!password) next.password = t('validation.required');
    setErrors(next);
    if (next.userName || next.password) {
      document.getElementById(next.userName ? 'login-username' : 'login-password')?.focus();
      return;
    }
    setSubmitting(true);
    setFormError(null);
    try {
      const outcome = await login(userName.trim(), password, kind);
      setPassword('');
      if (outcome.mfa) setStep(outcome.mfa.setupRequired ? { kind: 'choose', challenge: outcome.mfa } : { kind: 'verify', challenge: outcome.mfa, recovery: false });
      else finish();
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) setFormError(t('auth.invalidCredentials'));
      else if (err instanceof ApiError && (err.status === 423 || err.code === 'auth.locked')) setFormError(t('auth.locked'));
      else setFormError(describeError(err, t));
      setPassword('');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="card">
      <div className="card__body stack-lg">
        <div className="stack-sm" style={{ alignItems: 'center', textAlign: 'center' }}>
          {!platform && profile?.branding.logoUrl && <img src={profile.branding.logoUrl} alt="" style={{ inlineSize: '4rem', blockSize: '4rem' }} />}
          <h1>{platform ? t('auth.platformTitle') : profile?.branding.loginTitle ?? t('auth.title')}</h1>
          {!platform && profile && <p className="text-muted">{profile.name}</p>}
          <p className="text-muted text-small">{platform ? t('auth.platformMessage') : profile?.branding.loginMessage}</p>
        </div>
        {step.kind !== 'credentials' ? (
          <TwoStep step={step} setStep={setStep} kind={kind} onSignedIn={finish} />
        ) : (
        <>
        {sessionExpired && <Alert tone="warning" role="status">{t('auth.sessionExpired')}</Alert>}
        {signedOut && !sessionExpired && <Alert tone="success" role="status">{t('auth.signedOut')}</Alert>}
        {formError && <Alert tone="danger" role="alert">{formError}</Alert>}
        <form className="stack" noValidate onSubmit={onSubmit}>
          <FormField id="login-username" label={t('auth.userName')} required showOptional={false} error={errors.userName}>
            {(aria) => <TextInput {...aria} autoComplete="username" value={userName} onChange={(e) => setUserName(e.target.value)} autoCapitalize="none" spellCheck={false} maxLength={100} />}
          </FormField>
          <FormField id="login-password" label={t('auth.password')} required showOptional={false} error={errors.password}>
            {(aria) => (
              <div className="input-group">
                <TextInput {...aria} style={{ paddingInlineStart: 'var(--control-padding-inline)', paddingInlineEnd: '3rem' }} type={showPassword ? 'text' : 'password'} autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} maxLength={200} />
                <span className="input-group__action">
                  <Button variant="ghost" iconOnly size="sm" onClick={() => setShowPassword((s) => !s)} aria-label={showPassword ? t('auth.hidePassword') : t('auth.showPassword')} aria-pressed={showPassword} icon={showPassword ? <EyeOff size={18} aria-hidden="true" /> : <Eye size={18} aria-hidden="true" />} />
                </span>
              </div>
            )}
          </FormField>
          <Button type="submit" variant="primary" block loading={submitting} icon={<LogIn size={18} aria-hidden="true" />}>
            {submitting ? t('auth.signingIn') : t('actions.signIn')}
          </Button>
        </form>
        </>
        )}
        <div className="spread text-small">
          {!platform && profile?.publicPortal.enabled ? <Link to="/portal">{t('auth.publicPortal')}</Link> : <span />}
          <LanguageSwitcher />
        </div>
      </div>
    </div>
  );
}
