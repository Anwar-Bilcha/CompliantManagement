import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../core/api/client';
import type { DashboardWidget } from '../../core/api/contracts';
import { useAuth } from '../../core/auth/AuthProvider';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { OverdueBadge, StatusBadge } from '../../design-system/components/Badge';
import { Card } from '../../design-system/components/Card';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function BarChart({ series, label }: { series: { code: string; label: string; value: number }[]; label: string }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const max = Math.max(1, ...series.map((s) => s.value));
  if (!series.length) return <p className="text-muted">{t('dashboard.noItems')}</p>;
  return (
    <ul className="bar-chart" aria-label={label}>
      {series.map((s) => (
        <li key={s.code} className="bar-chart__row">
          <span className="bar-chart__label">{s.label}</span>
          <span className="bar-chart__track" role="img" aria-label={t('dashboard.chartLabel', { label: s.label, value: fmt.number(s.value) })}>
            <span className="bar-chart__bar" style={{ display: 'block', inlineSize: `${(s.value / max) * 100}%` }} />
          </span>
          <span className="bar-chart__value" aria-hidden="true">{fmt.number(s.value)}</span>
        </li>
      ))}
    </ul>
  );
}

function Widget({ widget }: { widget: DashboardWidget }) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  if (widget.type === 'stat') {
    const body = (
      <div className={`card stat-card stat-card--${widget.tone ?? 'info'}`}>
        <span className="stat-card__title">{widget.title}</span>
        <span className="stat-card__value">{fmt.number(widget.value ?? 0)}</span>
      </div>
    );
    return widget.link ? (
      <Link to={widget.link} className="card--interactive" style={{ textDecoration: 'none', color: 'inherit', borderRadius: 'var(--radius-lg)' }}>
        {body}
      </Link>
    ) : (
      body
    );
  }
  if (widget.type === 'bar') {
    return (
      <div className="widget-grid__wide">
        <Card title={widget.title} headingLevel={2}>
          <BarChart series={widget.series ?? []} label={widget.title} />
        </Card>
      </div>
    );
  }
  return (
    <div className="widget-grid__wide">
      <Card title={widget.title} actions={widget.link ? <Link to={widget.link}>{t('actions.viewAll')}</Link> : undefined}>
        {!widget.items?.length ? (
          <p className="text-muted">{t('dashboard.noItems')}</p>
        ) : (
          <ul className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
            {widget.items.map((item) => (
              <li key={item.id} className="spread">
                <span className="stack-sm" style={{ gap: 0, minInlineSize: 0 }}>
                  <Link to={item.link}>{item.title}</Link>
                  {item.subtitle && <span className="text-small text-muted">{item.subtitle}</span>}
                </span>
                <span className="cluster">
                  <StatusBadge status={item.status} />
                  {item.dueAt && <span className="text-small text-muted">{t('common.dueOn', { date: fmt.date(item.dueAt) })}</span>}
                  {item.isOverdue && <OverdueBadge />}
                </span>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </div>
  );
}

/** Role-based, configuration-driven dashboard (spec §6.1). */
export function DashboardPage() {
  const { t } = useTranslation();
  const { user } = useAuth();
  useDocumentTitle(t('dashboard.title'));
  const query = useQuery({ queryKey: ['dashboard'], queryFn: () => api.get<DashboardWidget[]>('/dashboard') });
  return (
    <>
      <PageHeader title={t('dashboard.greeting', { name: user?.fullName ?? '' })} description={t('dashboard.description')} />
      {query.isPending ? (
        <LoadingState variant="cards" rows={4} />
      ) : query.isError ? (
        <ErrorState message={describeError(query.error, t)} onRetry={() => void query.refetch()} />
      ) : query.data.length === 0 ? (
        <EmptyState title={t('dashboard.empty')} />
      ) : (
        <div className="widget-grid">
          {query.data.map((w) => (
            <Widget key={w.code} widget={w} />
          ))}
        </div>
      )}
    </>
  );
}
