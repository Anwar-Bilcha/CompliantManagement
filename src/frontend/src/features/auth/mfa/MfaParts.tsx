import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Copy, Download } from 'lucide-react';
import type { MfaMethod, MfaSetupResult } from '../../../core/api/contracts';
import { saveBlob } from '../../../core/api/transfer';
import { Alert } from '../../../design-system/components/Alert';
import { Button } from '../../../design-system/components/Button';
import { FormField } from '../../../design-system/components/forms/FormField';
import { TextInput } from '../../../design-system/components/forms/controls';

/** A verification code input: 6 digits, or a recovery code (xxxx-xxxx). */
export function CodeField({ id, value, onChange, error, recovery, help }: {
  id: string;
  value: string;
  onChange: (value: string) => void;
  error?: string | null;
  recovery?: boolean;
  help?: string;
}) {
  const { t } = useTranslation();
  return (
    <FormField id={id} label={recovery ? t('mfa.methods.recovery') : t('mfa.codeLabel')} required showOptional={false} error={error} help={help}>
      {(aria) => (
        <TextInput
          {...aria}
          value={value}
          onChange={(e) => onChange(recovery ? e.target.value.slice(0, 9) : e.target.value.replace(/\D/g, '').slice(0, 6))}
          inputMode={recovery ? 'text' : 'numeric'}
          autoComplete="one-time-code"
          autoCapitalize="none"
          spellCheck={false}
          className="mono"
          maxLength={recovery ? 9 : 6}
          placeholder={recovery ? 'abcd-efgh' : '123456'}
        />
      )}
    </FormField>
  );
}

export function codeIsComplete(code: string, recovery: boolean): boolean {
  return recovery ? code.replace('-', '').trim().length === 8 : /^\d{6}$/.test(code);
}

/** Instructions for finishing set-up: a QR code and key for authenticator apps, or where the code was sent. */
export function SetupInstructions({ setup }: { setup: MfaSetupResult }) {
  const { t } = useTranslation();
  if (setup.method !== 'totp') return <Alert tone="info" role="status">{t('mfa.codeSent', { destination: setup.sentTo })}</Alert>;
  return (
    <div className="stack">
      <p><strong>{t('mfa.scanTitle')}</strong></p>
      {setup.qrCodeDataUrl && (
        <img src={setup.qrCodeDataUrl} alt={t('mfa.qrAlt')} width={180} height={180} style={{ imageRendering: 'pixelated', alignSelf: 'center', background: '#fff', padding: 8, borderRadius: 8 }} />
      )}
      <div className="stack-sm">
        <span className="text-small text-muted">{t('mfa.secretHelp')}</span>
        <code className="mono" style={{ overflowWrap: 'anywhere', userSelect: 'all' }}>{setup.secret?.replace(/(.{4})/g, '$1 ').trim()}</code>
      </div>
      <p className="text-small text-muted">{t('mfa.confirmHelp')}</p>
    </div>
  );
}

/** Recovery codes are shown once, right after set-up or when they are replaced. */
export function RecoveryCodes({ codes, onDone, doneLabel }: { codes: string[]; onDone: () => void; doneLabel?: string }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  const text = codes.join('\n');
  return (
    <div className="stack">
      <h2>{t('mfa.recoveryTitle')}</h2>
      <p className="text-muted">{t('mfa.recoveryHelp')}</p>
      <ol className="mono" style={{ columns: 2, margin: 0, paddingInlineStart: '1.5rem' }} aria-label={t('mfa.recoveryTitle')}>
        {codes.map((c) => <li key={c}>{c}</li>)}
      </ol>
      <div className="cluster">
        <Button
          variant="secondary"
          icon={<Copy size={16} aria-hidden="true" />}
          onClick={() => void navigator.clipboard?.writeText(text).then(() => setCopied(true))}
        >
          {copied ? t('actions.copied') : t('mfa.copyCodes')}
        </Button>
        <Button variant="secondary" icon={<Download size={16} aria-hidden="true" />} onClick={() => saveBlob(new Blob([text + '\n'], { type: 'text/plain' }), 'recovery-codes.txt')}>
          {t('mfa.downloadCodes')}
        </Button>
      </div>
      <Button variant="primary" onClick={onDone}>{doneLabel ?? t('mfa.savedCodes')}</Button>
    </div>
  );
}

export function methodHelp(t: TFunction, method: MfaMethod | 'recovery', hints: { emailHint: string; phoneHint: string }) {
  return t(`mfa.codeHelp.${method}`, { destination: method === 'email' ? hints.emailHint : hints.phoneHint });
}
