import { useEffect, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Save, Trash, Undo2 } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { ConfigDiffEntry, ConfigVersionDetail, ValidationReport } from '../../../core/api/contracts';
import { useAuth } from '../../../core/auth/AuthProvider';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { ConfirmationDialog } from '../../../design-system/components/Dialog';
import { KeyValueList } from '../../../design-system/components/KeyValue';
import { Tabs } from '../../../design-system/components/Tabs';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../../../design-system/patterns/States';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import { useReturnPath } from '../../../shared/hooks/useReturnPath';
import { ConfigStatusBadge, ValidityBadge } from './configStatus';
import { READ_ONLY_SECTIONS, SECTION_EDITORS, useSectionContent } from './editors/SectionEditors';
import type { ConfigRecord } from './editors/RecordEditors';

type LifecycleAction = 'submit' | 'approve' | 'activate' | 'delete';

function ValidationReportView({ report }: { report: ValidationReport | null }) {
  const { t } = useTranslation();
  if (!report) return <p className="text-muted">{t('admin.config.runValidation')}</p>;
  if (report.isValid && !report.warnings.length) return <Alert tone="success">{t('admin.config.noIssues')}</Alert>;
  const list = (title: string, items: ValidationReport['errors'], tone: 'danger' | 'warning') =>
    items.length > 0 && (
      <Alert tone={tone} title={`${title} (${items.length})`}>
        <ul>
          {items.map((i, idx) => (
            <li key={`${i.section}-${i.path}-${idx}`}>
              <strong>{t('admin.config.issueLocation', { section: t(`admin.config.sections.${i.section}`, { defaultValue: i.section }), path: i.path })}</strong>: {i.message}
            </li>
          ))}
        </ul>
      </Alert>
    );
  return (
    <div className="stack">
      {list(t('admin.config.errors'), report.errors, 'danger')}
      {list(t('admin.config.warnings'), report.warnings, 'warning')}
    </div>
  );
}

function DiffView({ versionId }: { versionId: string }) {
  const { t } = useTranslation();
  const diff = useQuery({ queryKey: ['config-diff', versionId], queryFn: () => api.get<ConfigDiffEntry[]>(`/admin/configuration/versions/${versionId}/diff`, { against: 'active' }) });
  if (diff.isPending) return <LoadingState rows={4} />;
  if (diff.isError) return <ErrorState message={describeError(diff.error, t)} onRetry={() => void diff.refetch()} />;
  if (!diff.data.length) return <EmptyState title={t('admin.config.noChanges')} />;
  return (
    <div className="stack">
      <h2>{t('admin.config.diffTitle')}</h2>
      <div className="table-wrap">
        <table className="table">
          <caption className="visually-hidden">{t('admin.config.diffTitle')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('admin.config.diff.section')}</th>
              <th scope="col">{t('admin.config.diff.path')}</th>
              <th scope="col">{t('admin.config.diff.change')}</th>
              <th scope="col">{t('admin.config.diff.before')}</th>
              <th scope="col">{t('admin.config.diff.after')}</th>
            </tr>
          </thead>
          <tbody>
            {diff.data.map((d, i) => (
              <tr key={`${d.section}-${d.path}-${i}`}>
                <td>{t(`admin.config.sections.${d.section}`, { defaultValue: d.section })}</td>
                <td className="mono text-small">{d.path}</td>
                <td><Badge tone={d.change === 'added' ? 'success' : d.change === 'removed' ? 'danger' : 'warning'}>{t(`admin.config.diff.${d.change}`)}</Badge></td>
                <td className="diff-before text-small" style={{ overflowWrap: 'anywhere' }}>{d.before ?? '—'}</td>
                <td className="diff-after text-small" style={{ overflowWrap: 'anywhere' }}>{d.after ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

function SectionHost({ versionId, section, editable, onSaved }: { versionId: string; section: string; editable: boolean; onSaved: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const queryClient = useQueryClient();
  const query = useSectionContent(versionId, section);
  const [draft, setDraft] = useState<ConfigRecord | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const Editor = SECTION_EDITORS[section];
  const readOnly = !editable || READ_ONLY_SECTIONS.has(section);

  useEffect(() => {
    setDraft(null);
    setError(null);
  }, [section, versionId]);

  if (query.isPending) return <LoadingState rows={4} />;
  if (query.isError) return <ErrorState message={describeError(query.error, t)} onRetry={() => void query.refetch()} />;
  const content = draft ?? query.data.content;
  const dirty = draft !== null;

  const save = async () => {
    if (!draft) return;
    setSaving(true);
    setError(null);
    try {
      await api.put<ConfigVersionDetail>(`/admin/configuration/versions/${versionId}/sections/${section}`, { content: draft });
      queryClient.setQueryData(['config-section', versionId, section], { section, content: draft });
      setDraft(null);
      toast.success(t('admin.config.saved'));
      onSaved();
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="stack">
      <div className="spread">
        <div className="stack-sm">
          <h2>{t(`admin.config.sections.${section}`, { defaultValue: section })}</h2>
          <p className="text-small text-muted">{t(`admin.config.sectionDescriptions.${section}`, { defaultValue: '' })}</p>
        </div>
        {!readOnly && (
          <div className="cluster">
            {dirty && <Badge tone="warning">{t('admin.config.unsaved')}</Badge>}
            <Button variant="ghost" icon={<Undo2 size={18} aria-hidden="true" />} onClick={() => setDraft(null)} disabled={!dirty || saving}>{t('admin.config.discard')}</Button>
            <Button variant="primary" icon={<Save size={18} aria-hidden="true" />} onClick={() => void save()} disabled={!dirty} loading={saving}>{t('actions.saveChanges')}</Button>
          </div>
        )}
      </div>
      {error && <Alert tone="danger" role="alert">{error}</Alert>}
      {Editor ? <Editor versionId={versionId} content={content} onChange={setDraft} readOnly={readOnly} /> : null}
    </div>
  );
}

/** Configuration version detail: lifecycle (validate → submit → approve → activate), editors and diff (SRS §5.3–5.4). */
export function ConfigVersionPage() {
  const { id = '' } = useParams();
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { hasPermission } = useAuth();
  const [params, setParams] = useSearchParams();
  const tab = params.get('tab') ?? 'overview';
  const section = params.get('section') ?? 'branding';
  const [pending, setPending] = useState<LifecycleAction | null>(null);
  const [busy, setBusy] = useState(false);
  const [validating, setValidating] = useState(false);
  const listPath = useReturnPath('/admin/configuration');

  const version = useQuery({ queryKey: ['config-version', id], queryFn: () => api.get<ConfigVersionDetail>(`/admin/configuration/versions/${id}`) });
  useDocumentTitle(version.data ? t('admin.config.versionTitle', { version: version.data.versionNumber }) : t('admin.config.title'));

  if (version.isPending) return <LoadingState variant="detail" rows={3} />;
  if (version.isError) return <ErrorState message={describeError(version.error, t)} onRetry={() => void version.refetch()} />;
  const v = version.data;
  const editable = v.status === 'Draft' || v.status === 'Validated';
  const canApprove = hasPermission('admin.configuration.approve');
  const availableSections = Object.keys(SECTION_EDITORS).filter((s) => v.sections.length === 0 || v.sections.includes(s));

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['config-version', id] });
    void queryClient.invalidateQueries({ queryKey: ['config-diff', id] });
    void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/configuration/versions'] });
  };

  const validate = async () => {
    setValidating(true);
    try {
      const report = await api.post<ValidationReport>(`/admin/configuration/versions/${id}/validate`);
      queryClient.setQueryData<ConfigVersionDetail>(['config-version', id], (old) => (old ? { ...old, validation: report, isValid: report.isValid } : old));
      toast.info(t('admin.config.validated'));
      refresh();
      setParams((p) => { const n = new URLSearchParams(p); n.set('tab', 'overview'); return n; }, { replace: true });
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setValidating(false);
    }
  };

  const runLifecycle = async () => {
    if (!pending) return;
    setBusy(true);
    try {
      if (pending === 'delete') {
        await api.delete(`/admin/configuration/versions/${id}`);
        toast.success(t('admin.config.deleted'));
        void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/configuration/versions'] });
        navigate('/admin/configuration', { replace: true });
        return;
      }
      const detail = await api.post<ConfigVersionDetail>(`/admin/configuration/versions/${id}/${pending}`);
      queryClient.setQueryData(['config-version', id], detail);
      const messages: Record<Exclude<LifecycleAction, 'delete'>, string> = {
        submit: t('admin.config.submitted'),
        approve: t('admin.config.approved'),
        activate: t('admin.config.activated', { version: detail.versionNumber }),
      };
      toast.success(messages[pending]);
      refresh();
      if (pending === 'activate') {
        void queryClient.invalidateQueries({ queryKey: ['client-config'] });
        void queryClient.invalidateQueries({ queryKey: ['public-tenant'] });
      }
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
      setPending(null);
    }
  };

  const confirmText: Record<LifecycleAction, string> = {
    submit: t('admin.config.confirmSubmit'),
    approve: t('admin.config.confirmApprove'),
    activate: t('admin.config.confirmActivate'),
    delete: t('admin.config.confirmDelete'),
  };
  const actionLabel: Record<LifecycleAction, string> = {
    submit: t('admin.config.submit'),
    approve: t('admin.config.approve'),
    activate: t('admin.config.activate'),
    delete: t('admin.config.deleteDraft'),
  };

  const setTab = (key: string) => setParams((p) => { const n = new URLSearchParams(p); n.set('tab', key); return n; }, { replace: true });
  const setSection = (key: string) => setParams((p) => { const n = new URLSearchParams(p); n.set('section', key); return n; }, { replace: true });

  return (
    <>
      <PageHeader
        title={t('admin.config.versionTitle', { version: v.versionNumber })}
        breadcrumbs={[{ label: t('admin.config.title'), to: listPath }, { label: t('common.version', { version: v.versionNumber }) }]}
        meta={<><ConfigStatusBadge status={v.status} /><ValidityBadge isValid={v.isValid} /></>}
        description={v.changeDescription ?? undefined}
        actions={
          <>
            {editable && <Button variant="secondary" icon={<CircleCheck size={18} aria-hidden="true" />} onClick={() => void validate()} loading={validating}>{t('admin.config.validate')}</Button>}
            {editable && <Button variant="primary" onClick={() => setPending('submit')} disabled={v.isValid !== true}>{t('admin.config.submit')}</Button>}
            {v.status === 'PendingApproval' && canApprove && <Button variant="primary" onClick={() => setPending('approve')}>{t('admin.config.approve')}</Button>}
            {v.status === 'Approved' && canApprove && <Button variant="success" onClick={() => setPending('activate')}>{t('admin.config.activate')}</Button>}
            {v.status === 'Draft' && <Button variant="ghost" icon={<Trash size={18} aria-hidden="true" />} onClick={() => setPending('delete')}>{t('admin.config.deleteDraft')}</Button>}
          </>
        }
      />
      {!editable && <Alert tone="info">{t('admin.config.readOnly', { status: t(`admin.config.statuses.${v.status}`) })}</Alert>}
      <Tabs
        label={t('admin.config.versionTitle', { version: v.versionNumber })}
        active={tab}
        onChange={setTab}
        items={[
          {
            key: 'overview',
            label: t('admin.config.tabs.overview'),
            content: (
              <div className="stack-lg">
                <Card title={t('common.details')}>
                  <KeyValueList
                    items={[
                      { key: 'createdBy', term: t('admin.config.columns.createdBy'), value: `${v.createdBy} · ${fmt.dateTime(v.createdAt)}` },
                      { key: 'modified', term: t('common.updatedAt'), value: v.modifiedAt ? `${v.modifiedBy ?? ''} · ${fmt.dateTime(v.modifiedAt)}` : null },
                      { key: 'approved', term: t('admin.config.statuses.Approved'), value: v.approvedAt ? `${v.approvedBy ?? ''} · ${fmt.dateTime(v.approvedAt)}` : null },
                      { key: 'activated', term: t('admin.config.columns.activatedAt'), value: v.activatedAt ? fmt.dateTime(v.activatedAt) : null },
                    ]}
                  />
                </Card>
                <Card title={t('admin.config.validationReport')}>
                  <ValidationReportView report={v.validation} />
                </Card>
              </div>
            ),
          },
          {
            key: 'settings',
            label: t('admin.config.tabs.settings'),
            content: (
              <div className="stack-lg">
                <nav aria-label={t('admin.config.tabs.settings')}>
                  <ul className="chips" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                    {availableSections.map((s) => (
                      <li key={s}>
                        <Button variant={s === section ? 'primary' : 'secondary'} size="sm" aria-current={s === section ? 'true' : undefined} onClick={() => setSection(s)}>
                          {t(`admin.config.sections.${s}`)}
                        </Button>
                      </li>
                    ))}
                  </ul>
                </nav>
                <SectionHost versionId={id} section={availableSections.includes(section) ? section : availableSections[0]} editable={editable} onSaved={refresh} />
              </div>
            ),
          },
          { key: 'changes', label: t('admin.config.tabs.changes'), content: <DiffView versionId={id} /> },
        ]}
      />
      <ConfirmationDialog
        open={pending !== null}
        title={pending ? actionLabel[pending] : ''}
        message={pending ? confirmText[pending] : ''}
        confirmLabel={pending ? actionLabel[pending] : undefined}
        tone={pending === 'delete' ? 'danger' : pending === 'activate' ? 'success' : 'primary'}
        busy={busy}
        onConfirm={() => void runLifecycle()}
        onCancel={() => setPending(null)}
      />
    </>
  );
}
