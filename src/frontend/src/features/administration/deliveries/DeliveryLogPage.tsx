import { useMemo, useState } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { RotateCcw } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { DeliveryItem, DeliverySummary } from '../../../core/api/contracts';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { ConfirmationDialog } from '../../../design-system/components/Dialog';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';

const ENDPOINT = '/admin/notification-deliveries';

/** Email and SMS delivery log: what was sent, what failed and why, and sending failed messages again. */
export function DeliveryLogPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [confirmAll, setConfirmAll] = useState(false);
  const [busy, setBusy] = useState(false);
  useDocumentTitle(t('deliveries.title'));
  const summary = useQuery({ queryKey: ['delivery-summary'], queryFn: () => api.get<DeliverySummary>(`${ENDPOINT}/summary`) });

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['listing', ENDPOINT] });
    void queryClient.invalidateQueries({ queryKey: ['delivery-summary'] });
  };

  const retry = async (path: string) => {
    setBusy(true);
    try {
      const result = await api.post<{ requeued: number }>(path);
      toast.success(t('deliveries.requeued', { count: result.requeued }));
      refresh();
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
      setConfirmAll(false);
    }
  };

  const columns = useMemo<ListingColumn<DeliveryItem>[]>(
    () => [
      { key: 'createdAt', header: t('deliveries.columns.created'), primary: true, render: (d) => <time dateTime={d.createdAt}>{fmt.dateTime(d.createdAt)}</time> },
      { key: 'channel', header: t('deliveries.columns.channel'), essential: true, render: (d) => t(`platform.integrations.channels.${d.channel}`) },
      { key: 'recipient', header: t('deliveries.columns.recipient'), render: (d) => <span className="mono text-small">{d.recipient ?? '—'}</span> },
      { key: 'event', header: t('deliveries.columns.event'), render: (d) => <span className="mono text-small">{d.eventCode}</span> },
      {
        key: 'status', header: t('deliveries.columns.status'), essential: true,
        render: (d) => <Badge tone={d.status === 'Sent' ? 'success' : d.status === 'Failed' ? 'danger' : 'warning'}>{t(`deliveries.statuses.${d.status}`)}</Badge>,
      },
      { key: 'attempts', header: t('deliveries.columns.attempts'), render: (d) => d.attempts },
      { key: 'reference', header: t('deliveries.columns.reference'), render: (d) => (d.complaintId && d.referenceNumber ? <Link to={`/complaints/${d.complaintId}`} className="mono">{d.referenceNumber}</Link> : '—') },
      { key: 'error', header: t('deliveries.columns.error'), render: (d) => <span className="text-small" style={{ overflowWrap: 'anywhere' }}>{d.lastError ?? '—'}</span> },
      { key: 'provider', header: t('deliveries.columns.provider'), defaultHidden: true, render: (d) => (d.provider ? `${d.provider}${d.providerMessageId ? ` · ${d.providerMessageId}` : ''}` : '—') },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'status', label: t('deliveries.columns.status'), type: 'select', options: ['Pending', 'Sent', 'Failed'].map((s) => ({ value: s, label: t(`deliveries.statuses.${s}`) })) },
      { key: 'channel', label: t('deliveries.columns.channel'), type: 'select', options: ['email', 'sms'].map((c) => ({ value: c, label: t(`platform.integrations.channels.${c}`) })) },
    ],
    [t],
  );

  const rowActions = useMemo<RowAction<DeliveryItem>[]>(
    () => [{ key: 'retry', label: t('deliveries.retry'), icon: <RotateCcw size={16} aria-hidden="true" />, visible: (d) => d.status === 'Failed', onSelect: (d) => void retry(`${ENDPOINT}/${d.id}/retry`) }],
    [t],
  );

  const s = summary.data;
  return (
    <>
      <PageHeader
        title={t('deliveries.title')}
        description={t('deliveries.description')}
        meta={s && (
          <>
            <Badge tone="warning">{t('deliveries.summary.pending', { count: s.pending })}</Badge>
            <Badge tone={s.failed > 0 ? 'danger' : 'neutral'}>{t('deliveries.summary.failed', { count: s.failed })}</Badge>
            <Badge tone="success">{t('deliveries.summary.sent', { count: s.sentLast24Hours })}</Badge>
          </>
        )}
        actions={s && s.failed > 0 ? <Button variant="secondary" icon={<RotateCcw size={16} aria-hidden="true" />} onClick={() => setConfirmAll(true)}>{t('deliveries.retryAll')}</Button> : undefined}
      />
      <StandardListing<DeliveryItem>
        id="deliveries"
        endpoint={ENDPOINT}
        exportEndpoint={null}
        columns={columns}
        filters={filters}
        rowKey={(d) => d.id}
        rowLabel={(d) => `${d.eventCode} ${d.recipient ?? ''}`}
        rowActions={rowActions}
        searchPlaceholder={t('deliveries.search')}
        caption={t('deliveries.title')}
      />
      <ConfirmationDialog
        open={confirmAll}
        title={t('deliveries.retryAll')}
        message={t('deliveries.confirmRetryAll', { count: s?.failed ?? 0 })}
        confirmLabel={t('deliveries.retryAll')}
        busy={busy}
        onConfirm={() => void retry(`${ENDPOINT}/retry-failed`)}
        onCancel={() => setConfirmAll(false)}
      />
    </>
  );
}
