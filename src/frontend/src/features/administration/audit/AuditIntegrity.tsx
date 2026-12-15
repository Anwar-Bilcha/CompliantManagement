import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ShieldCheck } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { AuditVerification } from '../../../core/api/contracts';
import { describeError } from '../../../core/error-handling/errors';
import { Alert } from '../../../design-system/components/Alert';
import { Button } from '../../../design-system/components/Button';

/** Re-computes the audit hash chain on the server and shows whether any record was changed, removed or inserted. */
export function AuditIntegrity({ endpoint, platform = false }: { endpoint: string; platform?: boolean }) {
  const { t } = useTranslation();
  const [result, setResult] = useState<AuditVerification | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const verify = async () => {
    setBusy(true);
    setError(null);
    try {
      setResult(await api.get<AuditVerification>(endpoint, undefined, platform ? { tenant: false } : undefined));
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="stack-sm">
      <Button variant="secondary" icon={<ShieldCheck size={16} aria-hidden="true" />} loading={busy} onClick={() => void verify()} style={{ alignSelf: 'flex-start' }}>
        {t('audit.verify')}
      </Button>
      {error && <Alert tone="danger" role="alert">{error}</Alert>}
      {result && (
        <Alert tone={result.intact ? 'success' : 'danger'} role="status" title={result.intact ? t('audit.intact') : t('audit.broken')}>
          {result.intact
            ? t('audit.intactDetail', { count: result.checked })
            : t('audit.brokenDetail', { sequence: result.brokenAtSequence ?? '?', problem: result.problem ?? '' })}
          {result.unchained > 0 && <> {t('audit.unchained', { count: result.unchained })}</>}
        </Alert>
      )}
    </div>
  );
}
