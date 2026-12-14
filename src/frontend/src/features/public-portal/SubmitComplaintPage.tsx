import { useState } from 'react';
import { Navigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useTenant } from '../../core/configuration/TenantProvider';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { ComplaintForm, type ComplaintFormResult } from '../complaints/ComplaintForm';
import { SubmissionConfirmation } from './SubmissionConfirmation';

export function SubmitComplaintPage() {
  const { t } = useTranslation();
  const { profile } = useTenant();
  const [submission, setSubmission] = useState<ComplaintFormResult | null>(null);
  const [formKey, setFormKey] = useState(0);
  useDocumentTitle(t('portal.submitTitle'));
  if (profile && !profile.publicPortal.enabled) return <Navigate to="/portal" replace />;
  if (submission) {
    return (
      <SubmissionConfirmation
        submission={submission}
        onReset={() => {
          setSubmission(null);
          setFormKey((k) => k + 1);
        }}
      />
    );
  }
  return (
    <>
      <PageHeader title={t('portal.submitTitle')} description={t('portal.submitDescription')} breadcrumbs={[{ label: t('portal.title'), to: '/portal' }, { label: t('portal.submitTitle') }]} />
      <ComplaintForm key={formKey} mode="public" onSubmitted={(r) => { setSubmission(r); window.scrollTo({ top: 0 }); }} />
    </>
  );
}
