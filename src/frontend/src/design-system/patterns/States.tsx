import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { CircleX, FolderOpen, RefreshCw } from 'lucide-react';
import { Button } from '../components/Button';
import { Skeleton } from '../components/Feedback';

export function EmptyState({ title, message, icon, action }: { title?: ReactNode; message?: ReactNode; icon?: ReactNode; action?: ReactNode }) {
  return (
    <div className="state" role="status">
      <span className="state__icon">{icon ?? <FolderOpen size={26} aria-hidden="true" />}</span>
      {title && <p className="state__title">{title}</p>}
      {message && <p className="state__message">{message}</p>}
      {action}
    </div>
  );
}

export function ErrorState({ title, message, onRetry }: { title?: ReactNode; message?: ReactNode; onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div className="state state--error" role="alert">
      <span className="state__icon">
        <CircleX size={26} aria-hidden="true" />
      </span>
      <p className="state__title">{title ?? t('errors.loadFailed')}</p>
      {message && <p className="state__message">{message}</p>}
      {onRetry && (
        <Button variant="secondary" icon={<RefreshCw size={18} aria-hidden="true" />} onClick={onRetry}>
          {t('actions.retry')}
        </Button>
      )}
    </div>
  );
}

/** Loading skeletons communicate structure while data loads (spec §18). */
export function LoadingState({ rows = 4, variant = 'list', label }: { rows?: number; variant?: 'list' | 'cards' | 'detail'; label?: string }) {
  const { t } = useTranslation();
  return (
    <div role="status" aria-live="polite" aria-busy="true" className={variant === 'cards' ? 'widget-grid' : 'stack'}>
      <span className="visually-hidden">{label ?? t('app.loading')}</span>
      {Array.from({ length: rows }, (_, i) =>
        variant === 'cards' ? (
          <div key={i} className="card card__body stack-sm">
            <Skeleton width="40%" />
            <Skeleton width="60%" height="2rem" />
          </div>
        ) : variant === 'detail' ? (
          <div key={i} className="card card__body stack-sm">
            <Skeleton width="30%" height="1.25rem" />
            <Skeleton />
            <Skeleton width="85%" />
          </div>
        ) : (
          <div key={i} className="stack-sm">
            <Skeleton width={`${70 - (i % 3) * 12}%`} />
            <Skeleton width="45%" height="0.75rem" />
          </div>
        ),
      )}
    </div>
  );
}

export function FullPageLoading() {
  const { t } = useTranslation();
  return (
    <div className="full-page-state" role="status" aria-live="polite">
      <div className="stack" style={{ inlineSize: 'min(28rem, 100%)' }}>
        <span className="visually-hidden">{t('app.loading')}</span>
        <Skeleton width="50%" height="1.5rem" />
        <Skeleton />
        <Skeleton width="80%" />
      </div>
    </div>
  );
}
