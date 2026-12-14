import { useMemo, useState } from 'react';
import { useParams, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Download, FileSpreadsheet, FileText } from 'lucide-react';
import { api } from '../../core/api/client';
import { downloadFile } from '../../core/api/transfer';
import type { ReportDefinition, ReportResult } from '../../core/api/contracts';
import { useAuth } from '../../core/auth/AuthProvider';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { Menu } from '../../design-system/components/Menu';
import { EmptyState, ErrorState, LoadingState } from '../../design-system/patterns/States';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import type { UiFieldDefinition } from '../../shared/validation/engine';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { BarChart } from '../dashboard/DashboardPage';

export function ReportDetailPage() {
  const { code = '' } = useParams();
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const { hasPermission } = useAuth();
  const [params, setParams] = useSearchParams();
  const [exporting, setExporting] = useState(false);
  const query = { from: params.get('from') ?? undefined, to: params.get('to') ?? undefined, unit: params.get('unit') ?? undefined };

  const defs = useQuery({ queryKey: ['reports'], queryFn: () => api.get<ReportDefinition[]>('/reports') });
  const definition = defs.data?.find((r) => r.code === code);
  const report = useQuery({ queryKey: ['report', code, query], queryFn: () => api.get<ReportResult>(`/reports/${encodeURIComponent(code)}`, query), placeholderData: keepPreviousData });
  useDocumentTitle(report.data?.title ?? definition?.title ?? t('reports.title'));

  const paramFields = useMemo<UiFieldDefinition[]>(
    () => [
      { key: 'period', type: 'daterange', label: `${t('reports.from')} – ${t('reports.to')}`, required: false, validation: { notAfter: 'today' } },
      { key: 'unit', type: 'select', label: t('reports.unit'), required: false, options: { list: 'organization-units' } },
    ],
    [t],
  );
  const values = { period: { from: query.from ?? null, to: query.to ?? null }, unit: query.unit ?? null };

  const onParam = (key: string, value: unknown) => {
    const next = new URLSearchParams(params);
    if (key === 'period') {
      const r = (value as { from?: string | null; to?: string | null }) ?? {};
      if (r.from) next.set('from', r.from); else next.delete('from');
      if (r.to) next.set('to', r.to); else next.delete('to');
    } else if (value) next.set(key, String(value));
    else next.delete(key);
    setParams(next, { replace: true });
  };

  const exportReport = async (format: 'pdf' | 'xlsx') => {
    setExporting(true);
    try {
      await downloadFile(`/reports/${encodeURIComponent(code)}/export`, { ...query, format });
      toast.success(t('export.done'));
    } catch (err) {
      toast.error(`${t('export.failed')} ${describeError(err, t)}`);
    } finally {
      setExporting(false);
    }
  };

  const formatCell = (value: string | number | null, type: string) => {
    if (value === null || value === undefined) return '—';
    if (type === 'number') return fmt.number(Number(value));
    if (type === 'percent') return fmt.percent(Number(value));
    if (type === 'date') return fmt.date(String(value));
    return String(value);
  };

  const chartSeries = report.data?.chart
    ? report.data.rows.map((row, i) => ({ code: String(i), label: String(row[report.data!.chart!.labelKey] ?? ''), value: Number(row[report.data!.chart!.valueKey] ?? 0) }))
    : [];

  return (
    <>
      <PageHeader
        title={report.data?.title ?? definition?.title ?? t('reports.title')}
        description={definition?.description ?? undefined}
        breadcrumbs={[{ label: t('reports.title'), to: '/reports' }, { label: report.data?.title ?? definition?.title ?? code }]}
        actions={
          (definition?.exportable ?? true) && hasPermission('reports.export') ? (
            <Menu
              label={t('export.export')}
              trigger={(p) => <Button {...p} variant="secondary" loading={exporting} icon={<Download size={18} aria-hidden="true" />}>{t('export.export')}</Button>}
              items={[
                { key: 'pdf', label: 'PDF', icon: <FileText size={18} aria-hidden="true" />, onSelect: () => void exportReport('pdf') },
                { key: 'xlsx', label: 'Excel (.xlsx)', icon: <FileSpreadsheet size={18} aria-hidden="true" />, onSelect: () => void exportReport('xlsx') },
              ]}
            />
          ) : undefined
        }
      />
      <div className="filter-panel">
        <FormBuilder fields={paramFields} values={values} onChange={onParam} scope={{}} idPrefix="report-" />
      </div>
      {report.isPending ? (
        <LoadingState rows={5} />
      ) : report.isError ? (
        <ErrorState message={describeError(report.error, t)} onRetry={() => void report.refetch()} />
      ) : report.data.rows.length === 0 ? (
        <EmptyState title={t('reports.noData')} />
      ) : (
        <div className="stack-lg" aria-busy={report.isFetching}>
          <p className="text-small text-muted">{t('reports.generatedAt', { date: fmt.dateTime(report.data.generatedAt) })}</p>
          {report.data.chart && (
            <Card title={t('reports.chart')}>
              <BarChart series={chartSeries} label={report.data.title} />
            </Card>
          )}
          <div className="table-wrap">
            <table className="table">
              <caption className="visually-hidden">{report.data.title}</caption>
              <thead>
                <tr>
                  {report.data.columns.map((c) => (
                    <th key={c.key} scope="col" className={c.type === 'number' || c.type === 'percent' ? 'table__cell--end' : undefined}>{c.label}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {report.data.rows.map((row, i) => (
                  <tr key={i}>
                    {report.data.columns.map((c) => (
                      <td key={c.key} className={c.type === 'number' || c.type === 'percent' ? 'table__cell--end' : undefined}>{formatCell(row[c.key], c.type)}</td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </>
  );
}
