import { useMemo, useState } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, X } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { DisposalItem, DisposalSummary } from '../../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { Dialog } from '../../../design-system/components/Dialog';
import { KeyValueList } from '../../../design-system/components/KeyValue';
import { FormField } from '../../../design-system/components/forms/FormField';
import { TextArea } from '../../../design-system/components/forms/controls';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';

const ENDPOINT = '/admin/retention/disposals';

function DecisionDialog({ item, approve, onClose }: { item: DisposalItem; approve: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    if (!approve && note.trim().length < 5) return setError(t('retention.noteRequired'));
    setBusy(true);
    setError(null);
    try {
      await api.post<DisposalItem>(`${ENDPOINT}/${item.id}/${approve ? 'approve' : 'reject'}`, { note: note.trim() || null });
      toast.success(approve ? t('retention.disposed', { reference: item.referenceNumber }) : t('retention.rejected', { reference: item.referenceNumber }));
      void queryClient.invalidateQueries({ queryKey: ['listing', ENDPOINT] });
      void queryClient.invalidateQueries({ queryKey: ['retention-summary'] });
      onClose();
    } catch (err) {
      setError(mapFieldErrors(err).note ?? describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog
      open
      onClose={onClose}
      busy={busy}
      title={approve ? t('retention.approveTitle', { reference: item.referenceNumber }) : t('retention.rejectTitle', { reference: item.referenceNumber })}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button variant={approve ? 'danger' : 'primary'} loading={busy} onClick={() => void submit()}>{approve ? t('retention.approve') : t('retention.reject')}</Button>
        </>
      }
    >
      <div className="stack">
        {approve && <Alert tone="warning">{t('retention.approveWarning')}</Alert>}
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <FormField id="disposal-note" label={t('retention.note')} required={!approve} help={approve ? t('retention.noteHelpApprove') : t('retention.noteHelpReject')}>
          {(aria) => <TextArea {...aria} rows={3} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />}
        </FormField>
      </div>
    </Dialog>
  );
}

/** Records retention: the policy in force and the complaints whose retention period has ended, for approval of disposal. */
export function RetentionPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const [deciding, setDeciding] = useState<{ item: DisposalItem; approve: boolean } | null>(null);
  useDocumentTitle(t('retention.title'));
  const summary = useQuery({ queryKey: ['retention-summary'], queryFn: () => api.get<DisposalSummary>('/admin/retention') });

  const columns = useMemo<ListingColumn<DisposalItem>[]>(
    () => [
      { key: 'reference', header: t('retention.columns.reference'), primary: true, render: (d) => <Link to={`/complaints/${d.complaintId}`} className="mono">{d.referenceNumber}</Link> },
      { key: 'closed', header: t('retention.columns.closed'), render: (d) => fmt.date(d.closedAt) },
      { key: 'retainUntil', header: t('retention.columns.retainUntil'), essential: true, render: (d) => fmt.date(d.retainUntil) },
      {
        key: 'status', header: t('retention.columns.status'), essential: true,
        render: (d) => (
          <span className="cluster">
            <Badge tone={d.status === 'Pending' ? 'warning' : d.status === 'Rejected' ? 'neutral' : 'success'}>{t(`retention.statuses.${d.status}`)}</Badge>
            {d.legalHold && <Badge tone="danger">{t('records.legalHold')}</Badge>}
          </span>
        ),
      },
      { key: 'decided', header: t('retention.columns.decided'), render: (d) => (d.decidedBy ? `${d.decidedBy} · ${fmt.date(d.decidedAt)}` : '—') },
      { key: 'note', header: t('retention.note'), defaultHidden: true, render: (d) => d.decisionNote ?? '—' },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [{ key: 'status', label: t('retention.columns.status'), type: 'select', options: ['Pending', 'Rejected', 'Completed'].map((s) => ({ value: s, label: t(`retention.statuses.${s}`) })) }],
    [t],
  );

  const rowActions = useMemo<RowAction<DisposalItem>[]>(
    () => [
      { key: 'approve', label: t('retention.approve'), icon: <Check size={16} aria-hidden="true" />, tone: 'danger', visible: (d) => d.status === 'Pending' && !d.legalHold, onSelect: (d) => setDeciding({ item: d, approve: true }) },
      { key: 'reject', label: t('retention.reject'), icon: <X size={16} aria-hidden="true" />, visible: (d) => d.status === 'Pending', onSelect: (d) => setDeciding({ item: d, approve: false }) },
    ],
    [t],
  );

  const s = summary.data;
  return (
    <>
      <PageHeader title={t('retention.title')} description={t('retention.description')} />
      {s && (
        <Card title={t('retention.policy')} id="retention-policy">
          <KeyValueList
            items={[
              { key: 'complaints', term: t('retention.policyComplaints'), value: t('retention.years', { count: s.policy.complaintRetentionYears }) },
              { key: 'evidence', term: t('retention.policyEvidence'), value: t('retention.years', { count: s.policy.evidenceRetentionYears }) },
              { key: 'audit', term: t('retention.policyAudit'), value: t('retention.years', { count: s.policy.auditRetentionYears }) },
              { key: 'archive', term: t('retention.policyArchive'), value: t('retention.months', { count: s.policy.archiveAfterClosureMonths }) },
              { key: 'approval', term: t('retention.policyApproval'), value: s.policy.disposalRequiresApproval ? t('common.yes') : t('common.no') },
              { key: 'counts', term: t('retention.counts'), value: t('retention.countsValue', { pending: s.pending, hold: s.onLegalHold, archived: s.archived, disposed: s.disposed }) },
            ]}
          />
        </Card>
      )}
      <StandardListing<DisposalItem>
        id="disposals"
        endpoint={ENDPOINT}
        exportEndpoint={null}
        columns={columns}
        filters={filters}
        rowKey={(d) => d.id}
        rowLabel={(d) => d.referenceNumber}
        rowActions={rowActions}
        caption={t('retention.title')}
        emptyMessage={t('retention.empty')}
      />
      {deciding && <DecisionDialog item={deciding.item} approve={deciding.approve} onClose={() => setDeciding(null)} />}
    </>
  );
}
