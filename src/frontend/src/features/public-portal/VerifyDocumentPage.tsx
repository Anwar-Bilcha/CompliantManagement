import { useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { BadgeCheck, CircleX } from 'lucide-react';
import { api } from '../../core/api/client';
import type { DocumentVerification } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { Alert } from '../../design-system/components/Alert';
import { Card } from '../../design-system/components/Card';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

/** Public check of a letter or receipt from the code (or QR code) printed on it. */
export function VerifyDocumentPage() {
  const { code = '' } = useParams();
  const { t } = useTranslation();
  const fmt = useFormatters();
  useDocumentTitle(t('verify.title'));
  const check = useQuery({ queryKey: ['verify-document', code], queryFn: () => api.get<DocumentVerification>(`/public/documents/verify/${encodeURIComponent(code)}`, undefined, { auth: false }) });

  return (
    <>
      <PageHeader title={t('verify.title')} description={t('verify.description')} />
      {check.isPending && <LoadingState variant="detail" rows={2} />}
      {check.isError && <ErrorState message={describeError(check.error, t)} onRetry={() => void check.refetch()} />}
      {check.data && !check.data.found && <Alert tone="danger" title={t('verify.notFound')}>{t('verify.notFoundHelp', { code })}</Alert>}
      {check.data?.found && (
        <Card>
          <div className="stack">
            {check.data.valid ? (
              <Alert tone="success" title={t('verify.valid')}><BadgeCheck size={16} aria-hidden="true" /> {t('verify.validHelp')}</Alert>
            ) : (
              <Alert tone="danger" title={t('verify.revoked')}><CircleX size={16} aria-hidden="true" /> {t('verify.revokedHelp', { date: fmt.date(check.data.revokedAt), reason: check.data.revokedReason ?? '' })}</Alert>
            )}
            <KeyValueList
              items={[
                { key: 'title', term: t('verify.document'), value: check.data.title },
                { key: 'institution', term: t('verify.institution'), value: check.data.institution },
                { key: 'reference', term: t('verify.reference'), value: <span className="mono">{check.data.referenceNumber}</span> },
                { key: 'issued', term: t('verify.issued'), value: fmt.dateTime(check.data.issuedAt) },
                { key: 'code', term: t('verify.code'), value: <span className="mono">{code.toUpperCase()}</span> },
                { key: 'hash', term: t('verify.fingerprint'), value: <span className="mono text-small" style={{ overflowWrap: 'anywhere' }}>{check.data.sha256}</span> },
              ]}
            />
          </div>
        </Card>
      )}
    </>
  );
}
