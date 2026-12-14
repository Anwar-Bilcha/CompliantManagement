import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../../core/auth/AuthProvider';
import { useTenant } from '../../core/configuration/TenantProvider';
import { useClientConfig } from '../../core/configuration/useClientConfig';
import { describeError } from '../../core/error-handling/errors';
import { ErrorState, FullPageLoading } from '../../design-system/patterns/States';
import { ForbiddenPage } from '../../features/errors/ErrorPages';

/** Blocks rendering until the tenant context is resolved (spec §9.3). */
export function TenantGate({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const { profile, isLoading, isError, error, retry } = useTenant();
  if (isLoading && !profile) return <FullPageLoading />;
  if (isError || !profile) {
    return (
      <div className="full-page-state">
        <ErrorState title={t('app.tenantUnavailable')} message={`${t('app.tenantUnavailableMessage')} ${error ? describeError(error, t) : ''}`} onRetry={retry} />
      </div>
    );
  }
  return <>{children}</>;
}

/** Authentication + session-kind guard. Hiding UI is not authorization — the backend enforces access. */
export function RequireAuth({ kind, children }: { kind: 'tenant' | 'platform'; children: ReactNode }) {
  const { status, user } = useAuth();
  const location = useLocation();
  if (status === 'loading') return <FullPageLoading />;
  const loginPath = kind === 'platform' ? '/platform/login' : '/login';
  if (status !== 'authenticated' || !user) {
    return <Navigate to={`${loginPath}?returnUrl=${encodeURIComponent(location.pathname + location.search)}`} replace />;
  }
  if (kind === 'tenant' && user.isPlatformAdmin) return <Navigate to="/platform/tenants" replace />;
  if (kind === 'platform' && !user.isPlatformAdmin) return <ForbiddenPage />;
  return <>{children}</>;
}

export function RequirePermission({ permission, anyOf, module, children }: { permission?: string; anyOf?: string[]; module?: string; children: ReactNode }) {
  const { hasPermission, hasAnyPermission } = useAuth();
  const { data: config } = useClientConfig();
  const allowed = (!permission || hasPermission(permission)) && (!anyOf || hasAnyPermission(anyOf)) && (!module || !config || config.modules.includes(module));
  return allowed ? <>{children}</> : <ForbiddenPage />;
}
