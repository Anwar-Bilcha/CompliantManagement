import { useMemo } from 'react';
import { useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { Pencil, Plus } from 'lucide-react';
import type { RoleSummary } from '../../../core/api/contracts';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';

/** Roles of the tenant: the ones seeded from configuration (used by workflows) and the ones administrators created. */
export function RolesPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  useDocumentTitle(t('admin.roles.title'));

  const columns = useMemo<ListingColumn<RoleSummary>[]>(
    () => [
      {
        key: 'name',
        header: t('admin.roles.columns.name'),
        sortKey: 'name',
        primary: true,
        render: (r) => (
          <span className="stack-sm" style={{ gap: 0 }}>
            <span>{r.name}</span>
            <span className="text-small text-muted mono">{r.code}</span>
          </span>
        ),
      },
      { key: 'scope', header: t('admin.roles.columns.scope'), sortKey: 'scope', render: (r) => t(`admin.roles.scopes.${r.scope}`, { defaultValue: r.scope }) },
      { key: 'permissions', header: t('admin.roles.columns.permissions'), sortKey: 'permissionCount', essential: true, render: (r) => r.permissionCount },
      { key: 'users', header: t('admin.roles.columns.users'), sortKey: 'userCount', render: (r) => r.userCount },
      { key: 'type', header: t('admin.roles.columns.type'), sortKey: 'isSystem', render: (r) => <Badge tone={r.isSystem ? 'info' : 'neutral'}>{r.isSystem ? t('admin.roles.system') : t('admin.roles.custom')}</Badge> },
      { key: 'status', header: t('admin.roles.columns.status'), sortKey: 'isActive', render: (r) => <Badge tone={r.isActive ? 'success' : 'neutral'}>{r.isActive ? t('common.active') : t('common.inactive')}</Badge> },
    ],
    [t],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'active', label: t('admin.roles.filters.status'), type: 'select', options: [{ value: 'true', label: t('common.active') }, { value: 'false', label: t('common.inactive') }] },
      { key: 'type', label: t('admin.roles.filters.type'), type: 'select', options: [{ value: 'system', label: t('admin.roles.system') }, { value: 'custom', label: t('admin.roles.custom') }] },
    ],
    [t],
  );

  const rowActions = useMemo<RowAction<RoleSummary>[]>(
    () => [{ key: 'edit', label: t('actions.edit'), icon: <Pencil size={16} aria-hidden="true" />, onSelect: (r) => navigate(`/admin/roles/${r.id}`) }],
    [t, navigate],
  );

  return (
    <>
      <PageHeader
        title={t('admin.roles.title')}
        description={t('admin.roles.description')}
        actions={<Button variant="primary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => navigate('/admin/roles/new')}>{t('admin.roles.new')}</Button>}
      />
      <StandardListing<RoleSummary>
        id="admin-roles"
        endpoint="/admin/roles"
        exportEndpoint="/admin/roles/export"
        columns={columns}
        filters={filters}
        rowKey={(r) => r.id}
        rowLink={(r) => `/admin/roles/${r.id}`}
        rowLabel={(r) => r.name}
        rowActions={rowActions}
        defaultSort="name:asc"
        caption={t('admin.roles.title')}
      />
    </>
  );
}
