import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useQueryClient } from '@tanstack/react-query';
import { ExternalLink, UserCheck } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { TaskItem } from '../../../core/api/contracts';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { OverdueBadge, PriorityBadge, StatusBadge } from '../../../design-system/components/Badge';
import { StandardListing } from '../listing/StandardListing';
import type { ListingColumn, RowAction } from '../listing/DataTable';
import type { ListingFilter } from '../listing/FilterPanel';
import { useAuth } from '../../../core/auth/AuthProvider';

export type TaskScope = 'mine' | 'team' | 'all';

/**
 * Common task inbox (spec §6.2): what to do, for which record, by when, and how urgent.
 * Opening a task leads straight to the case where the workflow action is completed.
 */
export function TaskInbox({ scope }: { scope: TaskScope }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const { user } = useAuth();

  const columns = useMemo<ListingColumn<TaskItem>[]>(
    () => [
      {
        key: 'task',
        header: t('tasks.columns.task'),
        primary: true,
        sortKey: 'title',
        render: (r) => (
          <span className="stack-sm" style={{ gap: 0 }}>
            <span>{r.title}</span>
            <span className="text-small text-muted mono">{r.referenceNumber}</span>
          </span>
        ),
      },
      { key: 'reference', header: t('tasks.columns.reference'), sortKey: 'referenceNumber', render: (r) => <span>{r.complaintSubject}</span>, defaultHidden: true },
      { key: 'category', header: t('tasks.columns.category'), render: (r) => r.category.label, defaultHidden: true },
      { key: 'stage', header: t('tasks.columns.stage'), render: (r) => r.stage.label, essential: true },
      { key: 'caseStatus', header: t('tasks.columns.caseStatus'), render: (r) => <StatusBadge status={r.caseStatus} /> },
      { key: 'priority', header: t('tasks.columns.priority'), sortKey: 'priority', render: (r) => <PriorityBadge priority={r.priority} />, essential: true },
      {
        key: 'due',
        header: t('tasks.columns.due'),
        sortKey: 'dueAt',
        essential: true,
        render: (r) =>
          r.dueAt ? (
            <span className="cluster">
              <time dateTime={r.dueAt}>{fmt.date(r.dueAt)}</time>
              {r.isOverdue && r.status === 'open' && <OverdueBadge />}
            </span>
          ) : (
            '—'
          ),
      },
      {
        key: 'assignedTo',
        header: t('tasks.columns.assignedTo'),
        render: (r) => r.assignedUser?.name ?? (r.assignedRole ? t('tasks.unassigned', { role: r.assignedRole.label }) : r.assignedUnit?.label ?? '—'),
      },
      { key: 'assigned', header: t('tasks.columns.assigned'), sortKey: 'assignedAt', render: (r) => fmt.date(r.assignedAt), defaultHidden: true },
      { key: 'status', header: t('tasks.columns.status'), render: (r) => t(`tasks.statusOptions.${r.status}`), defaultHidden: true },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'status', label: t('tasks.columns.status'), type: 'select', options: (['open', 'completed'] as const).map((v) => ({ value: v, label: t(`tasks.statusOptions.${v}`) })) },
      { key: 'priority', label: t('tasks.columns.priority'), type: 'select', list: 'priority' },
      { key: 'overdue', label: t('tasks.overdueOnly'), type: 'boolean' },
    ],
    [t],
  );

  const rowActions = useMemo<RowAction<TaskItem>[]>(
    () => [
      { key: 'open', label: t('actions.open'), icon: <ExternalLink size={16} aria-hidden="true" />, to: (r) => `/complaints/${r.complaintId}` },
      {
        key: 'claim',
        label: t('actions.claim'),
        icon: <UserCheck size={16} aria-hidden="true" />,
        visible: (r) => r.status === 'open' && !r.assignedUser && !!user,
        onSelect: async (r) => {
          try {
            await api.post<TaskItem>(`/tasks/${r.id}/claim`);
            toast.success(t('tasks.claimed'));
            void queryClient.invalidateQueries({ queryKey: ['listing', '/tasks'] });
            void queryClient.invalidateQueries({ queryKey: ['task-summary'] });
          } catch (err) {
            toast.error(describeError(err, t));
          }
        },
      },
    ],
    [t, toast, queryClient, user],
  );

  const extraParams = useMemo(() => ({ scope }), [scope]);

  return (
    <StandardListing<TaskItem>
      key={scope}
      id={`tasks-${scope}`}
      endpoint="/tasks"
      exportEndpoint="/tasks/export"
      columns={columns}
      filters={filters}
      rowKey={(r) => r.id}
      rowLink={(r) => `/complaints/${r.complaintId}`}
      rowLabel={(r) => `${r.title} ${r.referenceNumber}`}
      rowActions={rowActions}
      defaultSort="dueAt:asc"
      extraParams={extraParams}
      caption={t(`tasks.scopes.${scope}`)}
      emptyMessage={t('tasks.empty')}
    />
  );
}
