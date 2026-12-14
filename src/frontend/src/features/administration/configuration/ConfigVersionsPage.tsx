import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQueryClient } from '@tanstack/react-query';
import { ExternalLink, Plus } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { ConfigStatus, ConfigVersionDetail, ConfigVersionSummary } from '../../../core/api/contracts';
import { describeError } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Button } from '../../../design-system/components/Button';
import { Dialog } from '../../../design-system/components/Dialog';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { FormBuilder } from '../../../shared/components/forms/FormBuilder';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { focusFirstError, useFormState } from '../../../shared/hooks/useFormState';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import type { UiFieldDefinition } from '../../../shared/validation/engine';
import { ConfigStatusBadge, ValidityBadge } from './configStatus';

const STATUSES: ConfigStatus[] = ['Draft', 'Validated', 'PendingApproval', 'Approved', 'Active', 'Archived'];

function NewDraftDialog({ versions, onClose }: { versions: ConfigVersionSummary[]; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const active = versions.find((v) => v.status === 'Active');
  const form = useFormState<Record<string, unknown>>({ baseVersionId: active?.id ?? null });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fields: UiFieldDefinition[] = [
    { key: 'baseVersionId', type: 'select', label: t('admin.config.baseVersion'), required: false, staticOptions: versions.map((v) => ({ value: v.id, label: `${t('common.version', { version: v.versionNumber })} — ${t(`admin.config.statuses.${v.status}`)}` })) },
    { key: 'changeDescription', type: 'textarea', label: t('admin.config.changeDescription'), required: true, minLength: 5, maxLength: 500 },
  ];
  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    const errors = form.validate(fields, {});
    if (Object.values(errors).some(Boolean)) return focusFirstError(errors, 'draft-');
    setBusy(true);
    try {
      const detail = await api.post<ConfigVersionDetail>('/admin/configuration/drafts', { baseVersionId: form.values.baseVersionId || undefined, changeDescription: String(form.values.changeDescription).trim() });
      toast.success(t('admin.config.draftCreated', { version: detail.versionNumber }));
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/configuration/versions'] });
      navigate(`/admin/configuration/${detail.id}`);
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };
  return (
    <Dialog
      open
      onClose={onClose}
      busy={busy}
      title={t('admin.config.newDraftTitle')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" form="draft-form" variant="primary" loading={busy}>{t('actions.create')}</Button>
        </>
      }
    >
      <form id="draft-form" className="stack" noValidate onSubmit={submit}>
        {error && <Alert tone="danger">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={{}} idPrefix="draft-" />
      </form>
    </Dialog>
  );
}

export function ConfigVersionsPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const [creating, setCreating] = useState(false);
  const [versions, setVersions] = useState<ConfigVersionSummary[]>([]);
  useDocumentTitle(t('admin.config.title'));

  const columns = useMemo<ListingColumn<ConfigVersionSummary>[]>(
    () => [
      { key: 'version', header: t('admin.config.columns.version'), sortKey: 'versionNumber', primary: true, render: (v) => t('common.version', { version: v.versionNumber }) },
      { key: 'status', header: t('admin.config.columns.status'), sortKey: 'status', render: (v) => <ConfigStatusBadge status={v.status} />, essential: true },
      { key: 'change', header: t('admin.config.columns.change'), render: (v) => v.changeDescription ?? '—', essential: true },
      { key: 'valid', header: t('admin.config.columns.valid'), render: (v) => <ValidityBadge isValid={v.isValid} /> },
      { key: 'createdBy', header: t('admin.config.columns.createdBy'), render: (v) => v.createdBy },
      { key: 'createdAt', header: t('admin.config.columns.createdAt'), sortKey: 'createdAt', render: (v) => fmt.dateTime(v.createdAt) },
      { key: 'activatedAt', header: t('admin.config.columns.activatedAt'), render: (v) => (v.activatedAt ? fmt.dateTime(v.activatedAt) : '—'), defaultHidden: true },
    ],
    [t, fmt],
  );
  const filters = useMemo<ListingFilter[]>(() => [{ key: 'status', label: t('admin.config.columns.status'), type: 'select', options: STATUSES.map((s) => ({ value: s, label: t(`admin.config.statuses.${s}`) })) }], [t]);
  const rowActions = useMemo<RowAction<ConfigVersionSummary>[]>(() => [{ key: 'open', label: t('actions.open'), icon: <ExternalLink size={16} aria-hidden="true" />, to: (v) => `/admin/configuration/${v.id}` }], [t]);

  return (
    <>
      <PageHeader
        title={t('admin.config.title')}
        description={t('admin.config.description')}
        actions={<Button variant="primary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => setCreating(true)}>{t('admin.config.newDraft')}</Button>}
      />
      <StandardListing<ConfigVersionSummary>
        id="config-versions"
        endpoint="/admin/configuration/versions"
        exportEndpoint={null}
        columns={columns}
        filters={filters}
        rowKey={(v) => v.id}
        rowLink={(v) => `/admin/configuration/${v.id}`}
        rowLabel={(v) => t('common.version', { version: v.versionNumber })}
        rowActions={rowActions}
        defaultSort="versionNumber:desc"
        caption={t('admin.config.title')}
        onData={(d) => setVersions(d.items)}
      />
      {creating && <NewDraftDialog versions={versions} onClose={() => setCreating(false)} />}
    </>
  );
}
