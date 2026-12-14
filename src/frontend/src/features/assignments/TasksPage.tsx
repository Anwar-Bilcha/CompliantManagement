import { useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../../core/auth/AuthProvider';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { TaskInbox, type TaskScope } from '../../shared/components/workflow/TaskInbox';

/** "My Work" — the workflow-centric starting point for staff (spec §6.2). */
export function TasksPage() {
  const { t } = useTranslation();
  const { hasPermission } = useAuth();
  const [params, setParams] = useSearchParams();
  useDocumentTitle(t('tasks.title'));
  const scopes: TaskScope[] = ['mine', ...(hasPermission('tasks.view.team') ? (['team'] as const) : []), ...(hasPermission('tasks.view.all') ? (['all'] as const) : [])];
  const requested = params.get('scope') as TaskScope | null;
  const scope: TaskScope = requested && scopes.includes(requested) ? requested : 'mine';

  return (
    <>
      <PageHeader title={t('tasks.title')} description={t('tasks.description')} />
      {scopes.length > 1 && (
        <div className="tabs" role="tablist" aria-label={t('tasks.title')}>
          {scopes.map((s) => (
            <button
              key={s}
              type="button"
              role="tab"
              className="tab"
              aria-selected={s === scope}
              onClick={() => setParams(s === 'mine' ? {} : { scope: s }, { replace: true })}
            >
              {t(`tasks.scopes.${s}`)}
            </button>
          ))}
        </div>
      )}
      <TaskInbox scope={scope} />
    </>
  );
}
