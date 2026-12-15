import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { LogOut, Menu as MenuIcon, ShieldCheck } from 'lucide-react';
import { api } from '../../core/api/client';
import type { NavItem, TaskSummary } from '../../core/api/contracts';
import { useAuth } from '../../core/auth/AuthProvider';
import { useTenant } from '../../core/configuration/TenantProvider';
import { OfflineBanner } from '../../core/offline/OfflineBanner';
import { Button } from '../../design-system/components/Button';
import { Dialog } from '../../design-system/components/Dialog';
import { Icon } from '../../design-system/components/Icon';
import { Menu } from '../../design-system/components/Menu';
import { NotificationCenter } from '../../shared/components/NotificationCenter';
import { LanguageSwitcher } from './LanguageSwitcher';

/** Permission-aware sidebar navigation built from the tenant's client configuration (spec §15). */
export function SidebarNavigation({ items, onNavigate }: { items: NavItem[]; onNavigate?: () => void }) {
  const { t } = useTranslation();
  const taskSummary = useQuery({
    queryKey: ['task-summary'],
    queryFn: () => api.get<TaskSummary>('/tasks/summary'),
    enabled: items.some((i) => i.badge === 'tasks'),
    refetchInterval: 120_000,
  });
  const groups = useMemo(() => {
    const order: NavItem['group'][] = ['main', 'admin', 'platform'];
    return order
      .map((g) => ({ group: g, items: items.filter((i) => (i.group ?? 'main') === g).sort((a, b) => a.order - b.order) }))
      .filter((g) => g.items.length);
  }, [items]);

  return (
    <nav className="nav" aria-label={t('nav.main')}>
      {groups.map(({ group, items: groupItems }) => (
        <div key={group} className="stack-sm" style={{ gap: 'var(--space-1)' }}>
          {groups.length > 1 && <div className="nav__group-label">{t(`nav.groups.${group}`)}</div>}
          {groupItems.map((item) => {
            const badge = item.badge === 'tasks' ? taskSummary.data?.open ?? 0 : 0;
            return (
              <NavLink key={item.key} to={item.path} className="nav__link" onClick={onNavigate}>
                <Icon iconName={item.icon} size={20} />
                <span className="nav__link-label">{item.label}</span>
                {badge > 0 && <span className="count-badge" style={{ background: 'var(--brand-primary)' }} aria-label={`${badge}`}>{badge > 99 ? '99+' : badge}</span>}
              </NavLink>
            );
          })}
        </div>
      ))}
    </nav>
  );
}

function UserMenu() {
  const { t } = useTranslation();
  const { user, logout } = useAuth();
  const navigate = useNavigate();
  if (!user) return null;
  const initials = user.fullName
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((p) => [...p][0])
    .join('');
  return (
    <Menu
      label={t('auth.account')}
      trigger={(props) => (
        <Button {...props} variant="ghost" aria-label={`${t('auth.account')}: ${user.fullName}`}>
          <span className="user-chip">
            <span className="user-chip__avatar" aria-hidden="true">{initials}</span>
            <span className="user-chip__name">{user.fullName}</span>
          </span>
        </Button>
      )}
      items={[
        ...(user.roles.length ? [{ key: 'roles', label: `${t('auth.roles')}: ${user.roles.map((r) => r.label).join(', ')}`, disabled: true }] : []),
        ...(user.unit ? [{ key: 'unit', label: `${t('auth.unit')}: ${user.unit.label}`, disabled: true }] : []),
        { key: 'security', label: t('security.title'), icon: <ShieldCheck size={16} aria-hidden="true" />, to: user.isPlatformAdmin ? '/platform/account/security' : '/account/security' },
        {
          key: 'logout',
          label: t('actions.signOut'),
          icon: <LogOut size={18} aria-hidden="true" />,
          separatorBefore: true,
          onSelect: async () => {
            const platform = user.isPlatformAdmin;
            await logout();
            navigate(platform ? '/platform/login' : '/login', { replace: true, state: { signedOut: true } });
          },
        },
      ]}
    />
  );
}

/** Main authenticated application layout (spec §3.2, §8.1): header, responsive navigation, content. */
export function AppShell({ navigation, children, homePath = '/dashboard' }: { navigation: NavItem[]; children: ReactNode; homePath?: string }) {
  const { t } = useTranslation();
  const { profile } = useTenant();
  const { user } = useAuth();
  const [drawerOpen, setDrawerOpen] = useState(false);
  const location = useLocation();

  useEffect(() => setDrawerOpen(false), [location.pathname]);

  const brandTitle = user?.isPlatformAdmin ? t('platform.title') : profile?.branding.headerTitle ?? t('app.name');
  const brandSubtitle = user?.isPlatformAdmin ? t('app.poweredBy') : profile?.branding.headerSubtitle ?? profile?.name;

  return (
    <div className="app-shell">
      <a href="#main-content" className="skip-link">{t('app.skipToContent')}</a>
      <header className="app-header">
        <Button variant="ghost" iconOnly className="app-header__menu-toggle" aria-label={t('nav.openMenu')} aria-expanded={drawerOpen} onClick={() => setDrawerOpen(true)} icon={<MenuIcon size={22} aria-hidden="true" />} />
        <Link to={homePath} className="app-header__brand">
          {!user?.isPlatformAdmin && profile?.branding.logoUrl && <img src={profile.branding.logoUrl} alt="" className="app-header__logo" />}
          <span className="app-header__titles">
            <span className="app-header__title">{brandTitle}</span>
            {brandSubtitle && <span className="app-header__subtitle">{brandSubtitle}</span>}
          </span>
        </Link>
        <div className="app-header__actions">
          <LanguageSwitcher compact />
          {!user?.isPlatformAdmin && <NotificationCenter />}
          <UserMenu />
        </div>
      </header>
      <div className="app-body">
        <aside className="app-sidebar">
          <SidebarNavigation items={navigation} />
        </aside>
        <main id="main-content" className="app-main" tabIndex={-1}>
          <OfflineBanner />
          <div className="app-main__inner">{children}</div>
        </main>
      </div>
      <Dialog open={drawerOpen} onClose={() => setDrawerOpen(false)} variant="drawer-start" title={brandTitle}>
        <SidebarNavigation items={navigation} onNavigate={() => setDrawerOpen(false)} />
      </Dialog>
    </div>
  );
}
