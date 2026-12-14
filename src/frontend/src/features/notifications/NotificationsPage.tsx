import { useCallback, useMemo, useState } from 'react';
import { useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQueryClient } from '@tanstack/react-query';
import { CheckCheck, ExternalLink } from 'lucide-react';
import { api } from '../../core/api/client';
import type { NotificationItem, PagedResult } from '../../core/api/contracts';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { StandardListing } from '../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function NotificationsPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [unread, setUnread] = useState(0);
  useDocumentTitle(t('notifications.title'));

  const refresh = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: ['listing', '/notifications'] });
    void queryClient.invalidateQueries({ queryKey: ['notifications-unread'] });
  }, [queryClient]);

  const open = useCallback(
    async (n: NotificationItem) => {
      if (!n.readAt) {
        try {
          await api.post(`/notifications/${n.id}/read`);
        } catch {
          /* non-blocking */
        }
        refresh();
      }
      if (n.link) navigate(n.link);
    },
    [navigate, refresh],
  );

  const columns = useMemo<ListingColumn<NotificationItem>[]>(
    () => [
      {
        key: 'subject',
        header: t('notifications.columns.subject'),
        primary: true,
        render: (n) => (
          <span className="stack-sm" style={{ gap: 2 }}>
            <span style={{ fontWeight: n.readAt ? 400 : 600 }}>{n.subject}</span>
            <span className="text-small text-muted">{n.body}</span>
          </span>
        ),
      },
      { key: 'received', header: t('notifications.columns.received'), render: (n) => fmt.dateTime(n.createdAt), essential: true },
      { key: 'state', header: t('notifications.columns.state'), render: (n) => (n.readAt ? <Badge>{t('notifications.read')}</Badge> : <Badge tone="info">{t('notifications.unread')}</Badge>), essential: true },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(() => [{ key: 'unreadOnly', label: t('notifications.unreadOnly'), type: 'boolean' }], [t]);
  const rowActions = useMemo<RowAction<NotificationItem>[]>(() => [{ key: 'open', label: t('actions.open'), icon: <ExternalLink size={16} aria-hidden="true" />, onSelect: (n) => void open(n) }], [t, open]);
  const onData = useCallback((data: PagedResult<NotificationItem>) => setUnread((data as PagedResult<NotificationItem> & { unreadCount?: number }).unreadCount ?? 0), []);

  return (
    <>
      <PageHeader
        title={t('notifications.title')}
        description={t('notifications.description')}
        actions={
          unread > 0 ? (
            <Button
              variant="secondary"
              icon={<CheckCheck size={18} aria-hidden="true" />}
              onClick={async () => {
                await api.post('/notifications/read-all');
                toast.success(t('notifications.markedRead'));
                refresh();
              }}
            >
              {t('actions.markAllRead')}
            </Button>
          ) : undefined
        }
      />
      <StandardListing<NotificationItem>
        id="notifications"
        endpoint="/notifications"
        exportEndpoint={null}
        columns={columns}
        filters={filters}
        rowKey={(n) => n.id}
        rowLabel={(n) => n.subject}
        rowActions={rowActions}
        caption={t('notifications.title')}
        emptyMessage={t('notifications.empty')}
        onData={onData}
      />
    </>
  );
}
