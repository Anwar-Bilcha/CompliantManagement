import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { ChartColumn } from 'lucide-react';
import { api } from '../../core/api/client';
import type { ReportDefinition } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';

export function ReportsPage() {
  const { t } = useTranslation();
  useDocumentTitle(t('reports.title'));
  const reports = useQuery({ queryKey: ['reports'], queryFn: () => api.get<ReportDefinition[]>('/reports') });
  return (
    <>
      <PageHeader title={t('reports.title')} description={t('reports.description')} />
      {reports.isPending ? (
        <LoadingState variant="cards" rows={4} />
      ) : reports.isError ? (
        <ErrorState message={describeError(reports.error, t)} onRetry={() => void reports.refetch()} />
      ) : reports.data.length === 0 ? (
        <EmptyState title={t('reports.empty')} />
      ) : (
        <div className="grid-3">
          {reports.data.map((r) => (
            <Link key={r.code} to={`/reports/${encodeURIComponent(r.code)}`} className="card card--interactive">
              <div className="card__body stack-sm">
                <ChartColumn size={24} aria-hidden="true" color="var(--brand-primary)" />
                <h2 style={{ fontSize: 'var(--font-size-lg)' }}>{r.title}</h2>
                {r.description && <p className="text-small text-muted">{r.description}</p>}
              </div>
            </Link>
          ))}
        </div>
      )}
    </>
  );
}
