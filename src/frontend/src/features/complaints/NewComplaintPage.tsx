import { useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useToast } from '../../core/notifications/ToastProvider';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { ComplaintForm } from './ComplaintForm';

/** Assisted registration of complaints received in person, by phone or letter. */
export function NewComplaintPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const toast = useToast();
  useDocumentTitle(t('complaints.newTitle'));
  return (
    <>
      <PageHeader title={t('complaints.newTitle')} description={t('complaints.newDescription')} breadcrumbs={[{ label: t('terms.complaints'), to: '/complaints' }, { label: t('complaints.newTitle') }]} />
      <ComplaintForm
        mode="staff"
        onSubmitted={({ result }) => {
          toast.success(t('complaints.created', { reference: result.referenceNumber }));
          navigate(`/complaints/${result.id}`, { replace: true });
        }}
      />
    </>
  );
}
