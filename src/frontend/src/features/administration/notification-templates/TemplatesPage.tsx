import { useMemo } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { Pencil, Plus } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { NotificationCatalog, TemplateSummary } from '../../../core/api/contracts';
import { useFormatters } from '../../../core/localization/format';
import { Badge } from '../../../design-system/components/Badge';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';

export function useNotificationCatalog() {
  return useQuery({ queryKey: ['notification-catalog'], queryFn: () => api.get<NotificationCatalog>('/admin/notification-catalog'), staleTime: 300_000 });
}

export function TemplatesPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const catalog = useNotificationCatalog();
  useDocumentTitle(t('admin.templates.title'));

  const columns = useMemo<ListingColumn<TemplateSummary>[]>(
    () => [
      { key: 'name', header: t('admin.templates.columns.name'), sortKey: 'name', primary: true, render: (r) => r.name },
      { key: 'event', header: t('admin.templates.columns.event'), sortKey: 'event', render: (r) => r.event.label, essential: true },
      { key: 'channel', header: t('admin.templates.columns.channel'), sortKey: 'channel', render: (r) => r.channel.label, essential: true },
      { key: 'language', header: t('admin.templates.columns.language'), sortKey: 'language', render: (r) => r.language.label },
      { key: 'recipients', header: t('admin.templates.columns.recipients'), render: (r) => r.recipients.map((x) => x.label).join(', '), defaultHidden: true },
      { key: 'status', header: t('admin.templates.columns.status'), sortKey: 'isActive', render: (r) => <Badge tone={r.isActive ? 'success' : 'neutral'}>{r.isActive ? t('common.active') : t('common.inactive')}</Badge>, essential: true },
      { key: 'version', header: t('admin.templates.columns.version'), render: (r) => r.version },
      { key: 'modified', header: t('admin.templates.columns.modified'), sortKey: 'modifiedAt', render: (r) => (r.modifiedAt ? fmt.dateTime(r.modifiedAt) : '—'), defaultHidden: true },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'event', label: t('admin.templates.filters.event'), type: 'select', options: catalog.data?.events.map((e) => ({ value: e.code, label: e.label })) ?? [] },
      { key: 'channel', label: t('admin.templates.filters.channel'), type: 'select', options: catalog.data?.channels.map((c) => ({ value: c.code, label: c.label })) ?? [] },
      { key: 'language', label: t('admin.templates.filters.language'), type: 'select', options: catalog.data?.languages ?? [] },
      { key: 'active', label: t('admin.templates.filters.active'), type: 'select', options: [{ value: 'true', label: t('common.active') }, { value: 'false', label: t('common.inactive') }] },
    ],
    [t, catalog.data],
  );

  const rowActions = useMemo<RowAction<TemplateSummary>[]>(() => [{ key: 'edit', label: t('actions.edit'), icon: <Pencil size={16} aria-hidden="true" />, to: (r) => `/admin/notification-templates/${r.id}` }], [t]);

  return (
    <>
      <PageHeader
        title={t('admin.templates.title')}
        description={t('admin.templates.description')}
        actions={
          <Link to="/admin/notification-templates/new" className="btn btn--primary">
            <Plus size={18} aria-hidden="true" />
            {t('admin.templates.new')}
          </Link>
        }
      />
      <StandardListing<TemplateSummary>
        id="templates"
        endpoint="/admin/notification-templates"
        exportEndpoint={null}
        columns={columns}
        filters={filters}
        rowKey={(r) => r.id}
        rowLink={(r) => `/admin/notification-templates/${r.id}`}
        rowLabel={(r) => r.name}
        rowActions={rowActions}
        defaultSort="name:asc"
        caption={t('admin.templates.title')}
      />
    </>
  );
}
