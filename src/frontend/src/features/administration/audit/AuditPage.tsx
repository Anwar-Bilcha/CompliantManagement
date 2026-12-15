import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { AuditEntry } from '../../../core/api/contracts';
import { useFormatters } from '../../../core/localization/format';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import { AuditIntegrity } from './AuditIntegrity';

export function AuditPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  useDocumentTitle(t('admin.audit.title'));
  const columns = useMemo<ListingColumn<AuditEntry>[]>(
    () => [
      { key: 'at', header: t('admin.audit.columns.at'), sortKey: 'at', primary: true, render: (a) => <time dateTime={a.at}>{fmt.dateTime(a.at)}</time> },
      { key: 'user', header: t('admin.audit.columns.user'), sortKey: 'user', render: (a) => a.user ?? '—', essential: true },
      { key: 'action', header: t('admin.audit.columns.action'), sortKey: 'action', render: (a) => <span className="mono">{a.action}</span>, essential: true },
      { key: 'entity', header: t('admin.audit.columns.entity'), sortKey: 'entityType', render: (a) => a.entityType },
      { key: 'entityId', header: t('admin.audit.columns.entityId'), render: (a) => <span className="mono text-small">{a.entityId ?? '—'}</span>, defaultHidden: true },
      { key: 'details', header: t('admin.audit.columns.details'), render: (a) => <span className="text-small">{a.details ?? '—'}</span> },
      { key: 'ip', header: t('admin.audit.columns.ip'), render: (a) => <span className="mono text-small">{a.ipAddress ?? '—'}</span>, defaultHidden: true },
    ],
    [t, fmt],
  );
  const filters = useMemo<ListingFilter[]>(() => [{ key: 'period', label: t('admin.audit.filters.period'), type: 'daterange', fromKey: 'from', toKey: 'to' }], [t]);
  return (
    <>
      <PageHeader title={t('admin.audit.title')} description={t('admin.audit.description')} />
      <AuditIntegrity endpoint="/admin/audit/verify" />
      <StandardListing<AuditEntry> id="audit" endpoint="/admin/audit" exportEndpoint="/admin/audit/export" columns={columns} filters={filters} rowKey={(a) => a.id} defaultSort="at:desc" caption={t('admin.audit.title')} />
    </>
  );
}
