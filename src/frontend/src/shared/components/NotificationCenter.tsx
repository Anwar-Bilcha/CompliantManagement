import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell } from 'lucide-react';
import { api } from '../../core/api/client';
import type { NotificationPage } from '../../core/api/contracts';
import { useFormatters } from '../../core/localization/format';
import { useOnlineStatus } from '../../core/offline/useOnlineStatus';
import { Button } from '../../design-system/components/Button';
import { EmptyState, LoadingState } from '../../design-system/patterns/States';

const POLL_MS = 60_000;

export function useUnreadCount(enabled: boolean) {
  const online = useOnlineStatus();
  return useQuery({
    queryKey: ['notifications-unread'],
    queryFn: () => api.get<{ count: number }>('/notifications/unread-count'),
    enabled: enabled && online,
    refetchInterval: POLL_MS,
    refetchIntervalInBackground: false,
  });
}

/** In-app notification center with unread badge (spec §14.1). Polls only while visible and online. */
export function NotificationCenter() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const unread = useUnreadCount(true);
  const count = unread.data?.count ?? 0;

  const list = useQuery({
    queryKey: ['notifications-recent'],
    queryFn: () => api.get<NotificationPage>('/notifications', { page: 1, pageSize: 8 }),
    enabled: open,
  });

  useEffect(() => {
    if (!open) return;
    const onDoc = (e: MouseEvent) => {
      if (!rootRef.current?.contains(e.target as Node)) setOpen(false);
    };
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    document.addEventListener('mousedown', onDoc);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDoc);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['notifications-unread'] });
    void queryClient.invalidateQueries({ queryKey: ['notifications-recent'] });
    void queryClient.invalidateQueries({ queryKey: ['listing', '/notifications'] });
  };

  const markAll = async () => {
    await api.post('/notifications/read-all');
    refresh();
  };

  const openItem = async (id: string, link: string | null, isUnread: boolean) => {
    if (isUnread) {
      try {
        await api.post(`/notifications/${id}/read`);
      } catch {
        /* non-blocking */
      }
      refresh();
    }
    setOpen(false);
    if (link) navigate(link);
  };

  const label = count ? t('notifications.unread', { count }) : t('notifications.open');

  return (
    <div className="menu" ref={rootRef}>
      <Button variant="ghost" iconOnly aria-label={label} aria-expanded={open} aria-haspopup="dialog" onClick={() => setOpen((o) => !o)} style={{ position: 'relative' }}>
        <Bell size={20} aria-hidden="true" />
        {count > 0 && (
          <span className="count-badge" aria-hidden="true" style={{ position: 'absolute', insetBlockStart: 4, insetInlineEnd: 2 }}>
            {count > 99 ? '99+' : count}
          </span>
        )}
      </Button>
      {open && (
        <div role="dialog" aria-label={t('notifications.title')} className="menu__list" style={{ inlineSize: 'min(24rem, calc(100vw - 2rem))', padding: 0 }}>
          <div className="spread" style={{ padding: 'var(--space-3) var(--space-4)', borderBlockEnd: '1px solid var(--color-border)' }}>
            <strong>{t('notifications.title')}</strong>
            {count > 0 && (
              <Button variant="link" size="sm" onClick={() => void markAll()}>
                {t('actions.markAllRead')}
              </Button>
            )}
          </div>
          <div style={{ maxBlockSize: '22rem', overflowY: 'auto' }}>
            {list.isPending ? (
              <div style={{ padding: 'var(--space-4)' }}><LoadingState rows={3} /></div>
            ) : !list.data?.items.length ? (
              <EmptyState title={t('notifications.empty')} />
            ) : (
              <ul style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                {list.data.items.map((n) => (
                  <li key={n.id} style={{ borderBlockEnd: '1px solid var(--color-border)' }}>
                    <button
                      type="button"
                      className="menu__item"
                      style={{ alignItems: 'flex-start', paddingBlock: 'var(--space-3)', borderRadius: 0, background: n.readAt ? undefined : 'var(--brand-primary-soft)' }}
                      onClick={() => void openItem(n.id, n.link, !n.readAt)}
                    >
                      <span className="stack-sm" style={{ gap: 2 }}>
                        <span style={{ fontWeight: n.readAt ? 400 : 600 }}>
                          {!n.readAt && <span className="visually-hidden">{t('notifications.unread', { count: 1 })}: </span>}
                          {n.subject}
                        </span>
                        <span className="text-small text-muted">{n.body}</span>
                        <time className="text-xs text-muted" dateTime={n.createdAt}>{fmt.dateTime(n.createdAt)}</time>
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
          <div style={{ padding: 'var(--space-2) var(--space-4)' }}>
            <Link to="/notifications" onClick={() => setOpen(false)}>{t('actions.viewAll')}</Link>
          </div>
        </div>
      )}
    </div>
  );
}
