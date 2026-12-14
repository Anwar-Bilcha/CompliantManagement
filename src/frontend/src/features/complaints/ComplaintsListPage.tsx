import { useMemo } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { ExternalLink, Plus } from 'lucide-react';
import type { ComplaintListItem } from '../../core/api/contracts';
import { PermissionGuard } from '../../core/authorization/PermissionGuard';
import { useFormatters } from '../../core/localization/format';
import { OverdueBadge, PriorityBadge, StatusBadge } from '../../design-system/components/Badge';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { StandardListing } from '../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { useAuth } from '../../core/auth/AuthProvider';

export function ComplaintsListPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const { hasPermission } = useAuth();
  useDocumentTitle(t('terms.complaints'));

  const columns = useMemo<ListingColumn<ComplaintListItem>[]>(
    () => [
      { key: 'reference', header: t('complaints.columns.reference'), sortKey: 'referenceNumber', primary: true, render: (r) => <span className="mono">{r.referenceNumber}</span> },
      { key: 'subject', header: t('complaints.columns.subject'), render: (r) => r.subject, essential: true },
      { key: 'type', header: t('complaints.columns.type'), render: (r) => r.complaintType.label, defaultHidden: true },
      { key: 'category', header: t('complaints.columns.category'), sortKey: 'category', render: (r) => r.category.label },
      { key: 'status', header: t('complaints.columns.status'), sortKey: 'status', render: (r) => <StatusBadge status={r.status} />, essential: true },
      { key: 'priority', header: t('complaints.columns.priority'), sortKey: 'priority', render: (r) => <PriorityBadge priority={r.priority} />, essential: true },
      { key: 'assigned', header: t('complaints.columns.assigned'), sortKey: 'assignedUser', render: (r) => r.assignedUser?.name ?? '—' },
      { key: 'unit', header: t('complaints.columns.unit'), sortKey: 'unit', render: (r) => r.assignedUnit?.label ?? '—', defaultHidden: true },
      { key: 'submitted', header: t('complaints.columns.submitted'), sortKey: 'submittedAt', render: (r) => <time dateTime={r.submittedAt}>{fmt.date(r.submittedAt)}</time> },
      {
        key: 'due',
        header: t('complaints.columns.due'),
        sortKey: 'dueAt',
        render: (r) => (r.dueAt ? <span className="cluster"><time dateTime={r.dueAt}>{fmt.date(r.dueAt)}</time>{r.isOverdue && <OverdueBadge />}</span> : '—'),
      },
      { key: 'updated', header: t('complaints.columns.updated'), sortKey: 'lastUpdatedAt', render: (r) => fmt.dateTime(r.lastUpdatedAt), defaultHidden: true },
      { key: 'complainant', header: t('complaints.columns.complainant'), render: (r) => r.complainantName ?? '—', defaultHidden: true },
      { key: 'confidentiality', header: t('complaints.columns.confidentiality'), render: (r) => t(`confidentiality.${r.confidentiality}`), defaultHidden: true },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'status', label: t('complaints.filters.status'), type: 'select', list: 'statuses' },
      { key: 'complaintType', label: t('complaints.filters.type'), type: 'select', list: 'complaint-types' },
      { key: 'category', label: t('complaints.filters.category'), type: 'select', list: 'categories' },
      { key: 'priority', label: t('complaints.filters.priority'), type: 'select', list: 'priority' },
      { key: 'unit', label: t('complaints.filters.unit'), type: 'select', list: 'organization-units' },
      { key: 'confidentiality', label: t('complaints.filters.confidentiality'), type: 'select', options: (['public', 'confidential', 'anonymous'] as const).map((v) => ({ value: v, label: t(`confidentiality.${v}`) })) },
      { key: 'submitted', label: t('complaints.filters.submitted'), type: 'daterange', fromKey: 'submittedFrom', toKey: 'submittedTo' },
      { key: 'assignedTo', label: t('complaints.filters.assignedToMe'), type: 'select', options: [{ value: 'me', label: t('complaints.filters.assignedToMe') }] },
      { key: 'overdue', label: t('complaints.filters.overdue'), type: 'boolean' },
      { key: 'open', label: t('complaints.filters.open'), type: 'boolean' },
    ],
    [t],
  );

  const rowActions = useMemo<RowAction<ComplaintListItem>[]>(
    () => [{ key: 'open', label: t('actions.open'), icon: <ExternalLink size={16} aria-hidden="true" />, to: (r) => `/complaints/${r.id}` }],
    [t],
  );

  return (
    <>
      <PageHeader
        title={t('terms.complaints')}
        description={t('complaints.description')}
        actions={
          <PermissionGuard permission="complaints.create">
            <Link to="/complaints/new" className="btn btn--primary">
              <Plus size={18} aria-hidden="true" />
              {t('complaints.new')}
            </Link>
          </PermissionGuard>
        }
      />
      <StandardListing<ComplaintListItem>
        id="complaints"
        endpoint="/complaints"
        exportEndpoint={hasPermission('complaints.export') ? '/complaints/export' : null}
        columns={columns}
        filters={filters}
        rowKey={(r) => r.id}
        rowLink={(r) => `/complaints/${r.id}`}
        rowLabel={(r) => r.referenceNumber}
        rowActions={rowActions}
        defaultSort="submittedAt:desc"
        caption={t('terms.complaints')}
        emptyMessage={t('complaints.empty')}
      />
    </>
  );
}
