import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { Lock, Search } from 'lucide-react';
import { EmptyState } from '../../design-system/patterns/States';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function NotFoundPage() {
  const { t } = useTranslation();
  useDocumentTitle(t('errors.notFoundPage'));
  return (
    <div className="full-page-state">
      <EmptyState
        icon={<Search size={26} aria-hidden="true" />}
        title={<span role="heading" aria-level={1}>{t('errors.notFoundPage')}</span>}
        message={t('errors.notFoundPageMessage')}
        action={<Link to="/" className="btn btn--primary">{t('actions.goHome')}</Link>}
      />
    </div>
  );
}

export function ForbiddenPage() {
  const { t } = useTranslation();
  useDocumentTitle(t('errors.forbiddenPage'));
  return (
    <div className="full-page-state">
      <EmptyState
        icon={<Lock size={26} aria-hidden="true" />}
        title={<span role="heading" aria-level={1}>{t('errors.forbiddenPage')}</span>}
        message={t('errors.forbiddenPageMessage')}
        action={<Link to="/" className="btn btn--secondary">{t('actions.goHome')}</Link>}
      />
    </div>
  );
}
