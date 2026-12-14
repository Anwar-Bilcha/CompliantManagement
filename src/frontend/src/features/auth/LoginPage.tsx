import { useState } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { Eye, EyeOff, LogIn } from 'lucide-react';
import { ApiError } from '../../core/api/client';
import { useAuth } from '../../core/auth/AuthProvider';
import { useTenant } from '../../core/configuration/TenantProvider';
import { describeError } from '../../core/error-handling/errors';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { FormField } from '../../design-system/components/forms/FormField';
import { TextInput } from '../../design-system/components/forms/controls';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { LanguageSwitcher } from '../../app/layouts/LanguageSwitcher';

/** Only same-application relative paths are accepted as return targets (prevents open redirects). */
function safeReturnUrl(value: string | null, fallback: string): string {
  if (!value || !value.startsWith('/') || value.startsWith('//')) return fallback;
  return value;
}

export function LoginPage({ kind = 'tenant' }: { kind?: 'tenant' | 'platform' }) {
  const { t } = useTranslation();
  const { login, sessionExpired } = useAuth();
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
      await login(userName.trim(), password, kind);
      navigate(safeReturnUrl(params.get('returnUrl'), platform ? '/platform/tenants' : '/dashboard'), { replace: true });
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
        <div className="spread text-small">
          {!platform && profile?.publicPortal.enabled ? <Link to="/portal">{t('auth.publicPortal')}</Link> : <span />}
          <LanguageSwitcher />
        </div>
      </div>
    </div>
  );
}
