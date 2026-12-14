import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { FilePlus, Search } from 'lucide-react';
import { useTenant } from '../../core/configuration/TenantProvider';
import { Alert } from '../../design-system/components/Alert';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function PortalLandingPage() {
  const { t } = useTranslation();
  const { profile } = useTenant();
  useDocumentTitle(t('portal.title'));
  const portal = profile?.publicPortal;
  return (
    <>
      <section className="public-hero">
        <h1>{t('portal.welcome')}</h1>
        {portal?.introText && <p>{portal.introText}</p>}
      </section>
      {!portal?.enabled ? (
        <Alert tone="info">{t('portal.portalDisabled')}</Alert>
      ) : (
        <div className="grid-2">
          <Link to="/portal/submit" className="card card--interactive">
            <div className="card__body stack">
              <FilePlus size={32} aria-hidden="true" color="var(--brand-primary)" />
              <h2>{t('portal.submitTitle')}</h2>
              <p className="text-muted">{t('portal.submitDescription')}</p>
              <span className="btn btn--primary" style={{ alignSelf: 'flex-start' }}>{t('portal.start')}</span>
            </div>
          </Link>
          {portal.tracking && (
            <Link to="/portal/track" className="card card--interactive">
              <div className="card__body stack">
                <Search size={32} aria-hidden="true" color="var(--brand-primary)" />
                <h2>{t('portal.trackTitle')}</h2>
                <p className="text-muted">{t('portal.trackDescription')}</p>
                <span className="btn btn--secondary" style={{ alignSelf: 'flex-start' }}>{t('portal.track')}</span>
              </div>
            </Link>
          )}
        </div>
      )}
    </>
  );
}
