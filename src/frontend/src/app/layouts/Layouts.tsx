import { Suspense } from 'react';
import { Link, Navigate, Outlet } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../../core/auth/AuthProvider';
import { useTenant } from '../../core/configuration/TenantProvider';
import { useClientConfig } from '../../core/configuration/useClientConfig';
import { describeError } from '../../core/error-handling/errors';
import { OfflineBanner } from '../../core/offline/OfflineBanner';
import { ErrorState, FullPageLoading, LoadingState } from '../../design-system/patterns/States';
import type { NavItem } from '../../core/api/contracts';
import { RequireAuth, TenantGate } from '../guards/guards';
import { AppShell } from './AppShell';
import { LanguageSwitcher } from './LanguageSwitcher';
import { LogIn, UserRound } from 'lucide-react';
import { useMediaQuery } from '../../shared/hooks/useMediaQuery';
import { mediaUp } from '../../design-system/tokens/breakpoints';

function PageSuspense() {
  return (
    <Suspense fallback={<LoadingState variant="detail" rows={3} />}>
      <Outlet />
    </Suspense>
  );
}

function TenantShell() {
  const { t } = useTranslation();
  const config = useClientConfig();
  const { profile } = useTenant();
  if (config.isPending) return <FullPageLoading />;
  if (config.isError) {
    return (
      <div className="full-page-state">
        <ErrorState message={describeError(config.error, t)} onRetry={() => void config.refetch()} />
      </div>
    );
  }
  const home = config.data.navigation.find((n) => n.key === 'dashboard')?.path ?? config.data.navigation[0]?.path ?? '/dashboard';
  return (
    <AppShell navigation={config.data.navigation} homePath={profile ? home : '/dashboard'}>
      <PageSuspense />
    </AppShell>
  );
}

/** Layout for authenticated tenant staff. */
export function AuthenticatedLayout() {
  return (
    <TenantGate>
      <RequireAuth kind="tenant">
        <TenantShell />
      </RequireAuth>
    </TenantGate>
  );
}

/** Layout for platform administrators (no tenant case data). */
export function PlatformLayout() {
  const { t } = useTranslation();
  const nav: NavItem[] = [
    { key: 'platform-tenants', label: t('nav.platformTenants'), path: '/platform/tenants', icon: 'building-2', order: 1, group: 'platform' },
    { key: 'platform-integrations', label: t('nav.platformIntegrations'), path: '/platform/integrations', icon: 'plug', order: 2, group: 'platform' },
  ];
  return (
    <RequireAuth kind="platform">
      <AppShell navigation={nav} homePath="/platform/tenants">
        <PageSuspense />
      </AppShell>
    </RequireAuth>
  );
}

/** Public portal layout: tenant branding, language switcher, staff sign-in link, contact footer. */
export function PublicLayout() {
  const { t } = useTranslation();
  const { profile } = useTenant();
  const wide = useMediaQuery(mediaUp('md'));
  return (
    <TenantGate>
      <div className="public-shell">
        <a href="#main-content" className="skip-link">{t('app.skipToContent')}</a>
        <header className="app-header">
          <Link to="/portal" className="app-header__brand">
            {profile?.branding.logoUrl && <img src={profile.branding.logoUrl} alt="" className="app-header__logo" />}
            <span className="app-header__titles">
              <span className="app-header__title">{profile?.branding.headerTitle}</span>
              <span className="app-header__subtitle">{profile?.name}</span>
            </span>
          </Link>
          <div className="app-header__actions">
            <LanguageSwitcher compact={!wide} />
            {profile?.publicPortal.citizenRegistration && (
              <Link to="/portal/account" className={`btn btn--ghost${wide ? '' : ' btn--icon'}`} aria-label={wide ? undefined : t('citizen.myComplaints')}>
                <UserRound size={18} aria-hidden="true" />
                {wide && t('citizen.myComplaints')}
              </Link>
            )}
            <Link to="/login" className={`btn btn--ghost${wide ? '' : ' btn--icon'}`} aria-label={wide ? undefined : t('portal.staffArea')}>
              <LogIn size={18} aria-hidden="true" />
              {wide && t('portal.staffArea')}
            </Link>
          </div>
        </header>
        <OfflineBanner />
        <main id="main-content" className="public-main" tabIndex={-1}>
          <div className="public-main__inner">
            <Suspense fallback={<LoadingState variant="detail" rows={2} />}>
              <Outlet />
            </Suspense>
          </div>
        </main>
        <footer className="public-footer">
          <div className="public-footer__inner">
            <div className="stack-sm">
              <strong>{profile?.name}</strong>
              {profile?.branding.footerText && <span>{profile.branding.footerText}</span>}
            </div>
            {profile && (
              <address className="stack-sm" style={{ fontStyle: 'normal' }}>
                <strong>{t('portal.contact')}</strong>
                {profile.branding.contact.address && <span>{profile.branding.contact.address}</span>}
                {profile.branding.contact.phone && <a href={`tel:${profile.branding.contact.phone.replace(/\s/g, '')}`}>{profile.branding.contact.phone}</a>}
                {profile.branding.contact.email && <a href={`mailto:${profile.branding.contact.email}`}>{profile.branding.contact.email}</a>}
              </address>
            )}
          </div>
        </footer>
      </div>
    </TenantGate>
  );
}

/** Bare layout for sign-in pages. */
export function AuthLayout({ tenant = true }: { tenant?: boolean }) {
  const content = (
    <div className="auth-page">
      <main id="main-content" className="auth-card">
        <OfflineBanner />
        <Suspense fallback={<LoadingState rows={2} />}>
          <Outlet />
        </Suspense>
      </main>
    </div>
  );
  return tenant ? <TenantGate>{content}</TenantGate> : content;
}

/** `/` sends people to the right place for who they are. */
export function RootRedirect() {
  const { status, user } = useAuth();
  const { profile, isLoading } = useTenant();
  if (status === 'loading' || (isLoading && !profile)) return <FullPageLoading />;
  if (status === 'authenticated' && user) return <Navigate to={user.isPlatformAdmin ? '/platform/tenants' : '/dashboard'} replace />;
  if (profile?.publicPortal.enabled) return <Navigate to="/portal" replace />;
  return <Navigate to="/login" replace />;
}
