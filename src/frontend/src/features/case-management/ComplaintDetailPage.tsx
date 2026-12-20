import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, ApiError } from '../../core/api/client';
import type { CaseLink, ComplaintDetail, TimelineEntry } from '../../core/api/contracts';
import { describeError } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { Alert } from '../../design-system/components/Alert';
import { Badge, OverdueBadge, PriorityBadge, StatusBadge } from '../../design-system/components/Badge';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { Tabs } from '../../design-system/components/Tabs';
import { DetailSection } from '../../design-system/patterns/DetailSection';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { useReturnPath } from '../../shared/hooks/useReturnPath';
import { WorkflowActionPanel } from '../../shared/components/workflow/WorkflowActionPanel';
import { WorkflowTimeline } from '../../shared/components/workflow/WorkflowTimeline';
import { NotFoundPage } from '../errors/ErrorPages';
import { EvidencePanel } from '../evidence/EvidencePanel';
import { PanelVoting } from '../reviews/PanelVoting';
import { NotesPanel } from './NotesPanel';
import { DocumentsPanel } from './DocumentsPanel';
import { RecordsPanel } from './RecordsPanel';

/**
 * Case detail / workflow task page (spec §13, §21). Answers: what is this record, what is its status,
 * why is it with me, what am I expected to do, and what happens next.
 */
export function ComplaintDetailPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const fmt = useFormatters();
  const queryClient = useQueryClient();
  const [tab, setTab] = useState('overview');
  const listPath = useReturnPath('/complaints');

  const detail = useQuery({ queryKey: ['complaint', id], queryFn: () => api.get<ComplaintDetail>(`/complaints/${id}`), retry: (count, err) => !(err instanceof ApiError && [403, 404].includes(err.status)) && count < 2 });
  const history = useQuery({ queryKey: ['history', id], queryFn: () => api.get<TimelineEntry[]>(`/complaints/${id}/history`), enabled: !!detail.data });
  useDocumentTitle(detail.data?.referenceNumber ?? t('terms.complaint'));

  if (detail.isPending) return <LoadingState variant="detail" rows={3} />;
  if (detail.isError) {
    if (detail.error instanceof ApiError && detail.error.status === 404) return <NotFoundPage />;
    return <ErrorState message={describeError(detail.error, t)} onRetry={() => void detail.refetch()} />;
  }
  const c = detail.data;

  const applyDetail = (next: ComplaintDetail) => {
    queryClient.setQueryData(['complaint', id], next);
    void queryClient.invalidateQueries({ queryKey: ['history', id] });
    void queryClient.invalidateQueries({ queryKey: ['listing'] });
    void queryClient.invalidateQueries({ queryKey: ['task-summary'] });
    void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
  };

  const caseLink = (link: CaseLink) => (
    <span className="cluster">
      {link.accessible ? <Link to={`/complaints/${link.id}`}>{link.referenceNumber}</Link> : <span>{link.referenceNumber}</span>}
      <span className="text-muted text-small">{link.complaintType.label}</span>
      <StatusBadge status={link.status} />
      {!link.accessible && <span className="text-muted text-small">{t('caseLinks.noAccess')}</span>}
    </span>
  );

  const overview = (
    <div className="stack-lg">
      {c.description && (
        <DetailSection id="summary" title={t('detail.summary')}>
          <p className="preline">{c.description}</p>
        </DetailSection>
      )}
      {(c.escalatedFrom || !!c.escalatedTo?.length) && (
        <DetailSection id="tiers" title={t('caseLinks.title')}>
          <KeyValueList
            items={[
              { key: 'from', term: t('caseLinks.escalatedFrom'), value: c.escalatedFrom ? caseLink(c.escalatedFrom) : null, hidden: !c.escalatedFrom },
              { key: 'to', term: t('caseLinks.escalatedTo'), value: <span className="stack-sm">{(c.escalatedTo ?? []).map((l) => <span key={l.id}>{caseLink(l)}</span>)}</span>, hidden: !c.escalatedTo?.length },
            ]}
          />
        </DetailSection>
      )}
      <DetailSection id="key-info" title={t('detail.keyInformation')}>
        <KeyValueList
          items={[
            { key: 'type', term: t('detail.type'), value: c.complaintType.label },
            { key: 'tier', term: t('caseLinks.tier'), value: c.tier ? t('caseLinks.tierValue', { tier: c.tier }) : null, hidden: !c.tier },
            { key: 'category', term: t('detail.category'), value: c.category.label },
            { key: 'subcategory', term: t('detail.subcategory'), value: c.subcategory?.label, hidden: !c.subcategory },
            { key: 'priority', term: t('detail.priority'), value: <PriorityBadge priority={c.priority} /> },
            { key: 'confidentiality', term: t('detail.confidentiality'), value: t(`confidentiality.${c.confidentiality}`) },
            { key: 'channel', term: t('detail.intakeChannel'), value: c.intakeChannel?.label, hidden: !c.intakeChannel },
            { key: 'submitted', term: t('detail.submitted'), value: fmt.dateTime(c.submittedAt) },
            { key: 'registered', term: t('detail.registered'), value: c.registeredAt ? fmt.dateTime(c.registeredAt) : null, hidden: !c.registeredAt },
            { key: 'closed', term: t('detail.closed'), value: c.closedAt ? fmt.dateTime(c.closedAt) : null, hidden: !c.closedAt },
            { key: 'appeal', term: t('detail.appealLevel'), value: t('detail.appealLevelValue', { level: c.appealLevel }), hidden: !c.appealLevel },
          ]}
        />
      </DetailSection>
      <DetailSection id="complainant" title={t('terms.complainant')}>
        {!c.complainant || c.complainant.isAnonymous ? (
          <p className="text-muted">{t('detail.anonymous')}</p>
        ) : (
          <div className="stack">
            {c.complainant.masked && <Alert tone="info">{t('detail.masked')}</Alert>}
            <KeyValueList
              items={[
                { key: 'name', term: t('portal.fullName'), value: c.complainant.name },
                { key: 'phone', term: t('detail.phone'), value: c.complainant.phone },
                { key: 'email', term: t('detail.email'), value: c.complainant.email },
                { key: 'lang', term: t('detail.preferredLanguage'), value: c.complainant.preferredLanguage },
              ]}
            />
          </div>
        )}
      </DetailSection>
      <DetailSection id="fields" title={t('detail.additionalDetails')}>
        {c.fields.length ? <KeyValueList items={c.fields.map((f) => ({ key: f.key, term: f.label, value: f.type === 'date' ? fmt.date(f.value) : f.value }))} /> : <p className="text-muted">{t('detail.noFields')}</p>}
      </DetailSection>
      <DetailSection id="assignment" title={t('detail.assignment')}>
        <KeyValueList
          items={[
            { key: 'unit', term: t('detail.assignedUnit'), value: c.assignedUnit?.label ?? t('detail.notAssigned') },
            { key: 'user', term: t('detail.assignedUser'), value: c.assignedUser?.name ?? t('detail.notAssigned') },
          ]}
        />
      </DetailSection>
      <DetailSection id="decisions" title={t('detail.decisions')}>
        {c.decisions.length === 0 ? (
          <p className="text-muted">{t('detail.noDecisions')}</p>
        ) : (
          <ul className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
            {c.decisions.map((d) => (
              <li key={d.id} className="stack-sm">
                <span className="cluster">
                  <strong>{t('detail.decisionNumber', { number: d.number })}</strong>
                  <Badge tone="info">{d.type.label}</Badge>
                  {d.appealLevel > 0 && <Badge>{t('detail.appealLevelValue', { level: d.appealLevel })}</Badge>}
                </span>
                <span className="text-small text-muted">{t('detail.decidedBy', { name: d.decidedBy, date: fmt.date(d.decidedAt) })}</span>
                <p className="preline">{d.summary}</p>
              </li>
            ))}
          </ul>
        )}
      </DetailSection>
      {!!c.ratings?.length && (
        <DetailSection id="ratings" title={t('caseLinks.ratings')}>
          <KeyValueList
            items={c.ratings.map((r) => ({
              key: r.stage, term: t(`caseLinks.ratingStage.${r.stage}`),
              value: <span className="stack-sm"><span>{t('rating.stars', { count: r.stars })} · {fmt.date(r.ratedAt)}</span>{r.comment && <span className="preline">{r.comment}</span>}</span>,
            }))}
          />
        </DetailSection>
      )}
    </div>
  );

  return (
    <>
      <PageHeader
        title={c.subject}
        breadcrumbs={[{ label: t('terms.complaints'), to: listPath }, { label: c.referenceNumber }]}
        meta={
          <>
            <span className="mono text-muted">{c.referenceNumber}</span>
            <StatusBadge status={c.status} />
            <PriorityBadge priority={c.priority} />
            {c.isOverdue && <OverdueBadge />}
          </>
        }
      />
      <div className="detail-layout">
        <div className="detail-layout__main">
          <Tabs
            label={t('terms.case')}
            active={tab}
            onChange={setTab}
            items={[
              { key: 'overview', label: t('detail.overview'), content: overview },
              {
                key: 'history',
                label: t('detail.history'),
                content: history.isPending ? <LoadingState rows={4} /> : history.isError ? <ErrorState onRetry={() => void history.refetch()} /> : <WorkflowTimeline entries={history.data} />,
              },
              { key: 'evidence', label: t('detail.evidence'), content: <EvidencePanel complaintId={c.id} canView={c.capabilities.canViewEvidence} canUpload={c.capabilities.canUploadEvidence} /> },
              { key: 'notes', label: t('detail.notes'), content: <NotesPanel complaintId={c.id} canAdd={c.capabilities.canAddNote} canAddInternal={c.capabilities.canAddInternalNote} /> },
              { key: 'documents', label: t('documents.title'), content: <DocumentsPanel complaintId={c.id} /> },
            ]}
          />
        </div>
        <aside className="detail-layout__aside" aria-label={t('workflow.panelTitle')}>
          <WorkflowActionPanel complaintId={c.id} workflow={c.workflow} onCompleted={applyDetail} onStale={() => void detail.refetch()}>
            {c.workflow.panel && <PanelVoting panel={c.workflow.panel} onUpdated={applyDetail} />}
          </WorkflowActionPanel>
          <RecordsPanel complaintId={c.id} />
        </aside>
      </div>
    </>
  );
}
