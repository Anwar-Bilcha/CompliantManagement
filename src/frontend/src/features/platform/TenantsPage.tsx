import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Plus, Power, PowerOff } from 'lucide-react';
import { api } from '../../core/api/client';
import type { ConfigurationTemplate, TenantSummary, ValidationReport } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { PLATFORM_LANGUAGES } from '../../core/localization/languages';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { ConfirmationDialog, Dialog } from '../../design-system/components/Dialog';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import { StandardListing } from '../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../shared/components/listing/DataTable';
import { focusFirstError, useFormState } from '../../shared/hooks/useFormState';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import type { UiFieldDefinition } from '../../shared/validation/engine';
import { PASSWORD_PATTERN } from '../administration/users/UsersPage';
import { AuditIntegrity } from '../administration/audit/AuditIntegrity';

function CreateTenantDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const queryClient = useQueryClient();
  const templates = useQuery({ queryKey: ['platform-templates'], queryFn: () => api.get<ConfigurationTemplate[]>('/platform/templates') });
  const form = useFormState<Record<string, unknown>>({ deploymentMode: 'SharedDatabase', defaultLanguage: 'en' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fields = useMemo<UiFieldDefinition[]>(
    () => [
      { key: 'tenantId', type: 'text', label: t('platform.fields.tenantId'), help: t('platform.fields.tenantIdHelp'), required: true, minLength: 3, maxLength: 40, pattern: '^[a-z0-9][a-z0-9-]*[a-z0-9]$', patternMessage: t('validation.codeFormat'), autoComplete: 'off' },
      { key: 'name', type: 'text', label: t('platform.fields.name'), required: true, minLength: 3, maxLength: 200 },
      { key: 'defaultLanguage', type: 'select', label: t('platform.fields.defaultLanguage'), required: true, staticOptions: PLATFORM_LANGUAGES.map((l) => ({ value: l.code, label: `${l.nativeName} (${l.name})` })) },
      { key: 'deploymentMode', type: 'radio', label: t('platform.fields.deploymentMode'), required: true, staticOptions: [{ value: 'SharedDatabase', label: t('platform.deployment.SharedDatabase') }, { value: 'DedicatedDatabase', label: t('platform.deployment.DedicatedDatabase') }] },
      { key: 'connectionStringName', type: 'text', label: t('platform.fields.connectionStringName'), help: t('platform.fields.connectionStringHelp'), required: true, maxLength: 100, pattern: '^[A-Za-z0-9_.-]+$', visibleWhen: { field: 'deploymentMode', op: 'eq', value: 'DedicatedDatabase' } },
      { key: 'templateCode', type: 'select', label: t('platform.fields.templateCode'), required: true, staticOptions: templates.data?.map((x) => ({ value: x.code, label: x.name, description: x.description })) ?? [] },
      { key: 'adminUserName', type: 'text', label: t('platform.fields.adminUserName'), required: true, minLength: 3, maxLength: 50, pattern: '^[A-Za-z0-9._-]+$', autoComplete: 'off' },
      { key: 'adminFullName', type: 'text', label: t('platform.fields.adminFullName'), required: true, minLength: 2, maxLength: 150 },
      { key: 'adminEmail', type: 'email', label: t('platform.fields.adminEmail'), required: true, maxLength: 200 },
      { key: 'adminPassword', type: 'password', label: t('platform.fields.adminPassword'), required: true, pattern: PASSWORD_PATTERN, patternMessage: t('validation.passwordPolicy'), help: t('validation.passwordPolicy') },
    ],
    [t, templates.data],
  );

  const scope = { deploymentMode: form.values.deploymentMode };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    const errors = form.validate(fields, scope);
    if (Object.values(errors).some(Boolean)) return focusFirstError(errors, 'tenant-', fields.map((f) => f.key));
    setBusy(true);
    setError(null);
    const v = form.values;
    try {
      const created = await api.post<TenantSummary>(
        '/platform/tenants',
        {
          tenantId: v.tenantId,
          name: String(v.name).trim(),
          defaultLanguage: v.defaultLanguage,
          deploymentMode: v.deploymentMode,
          connectionStringName: v.deploymentMode === 'DedicatedDatabase' ? v.connectionStringName : null,
          templateCode: v.templateCode,
          admin: { userName: v.adminUserName, fullName: v.adminFullName, email: v.adminEmail, password: v.adminPassword },
        },
        { tenant: false },
      );
      toast.success(t('platform.created', { name: created.name }));
      void queryClient.invalidateQueries({ queryKey: ['listing', '/platform/tenants'] });
      onClose();
    } catch (err) {
      const fe = mapFieldErrors(err);
      const mapped: Record<string, string> = {};
      for (const [k, m] of Object.entries(fe)) mapped[k.startsWith('admin.') ? `admin${k[6].toUpperCase()}${k.slice(7)}` : k] = m;
      form.setErrors(mapped);
      setError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog
      open
      wide
      onClose={onClose}
      busy={busy}
      title={t('platform.createTitle')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" form="tenant-form" variant="primary" loading={busy}>{t('actions.create')}</Button>
        </>
      }
    >
      <form id="tenant-form" className="stack" noValidate onSubmit={submit}>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={scope} idPrefix="tenant-" disabled={busy} />
      </form>
    </Dialog>
  );
}

export function TenantsPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const queryClient = useQueryClient();
  const [creating, setCreating] = useState(false);
  const [pending, setPending] = useState<{ tenant: TenantSummary; action: 'activate' | 'suspend' } | null>(null);
  const [busy, setBusy] = useState(false);
  useDocumentTitle(t('platform.tenants'));

  const columns = useMemo<ListingColumn<TenantSummary>[]>(
    () => [
      { key: 'name', header: t('platform.columns.name'), sortKey: 'name', primary: true, render: (r) => r.name },
      { key: 'tenantId', header: t('platform.columns.tenantId'), sortKey: 'tenantId', render: (r) => <span className="mono">{r.tenantId}</span>, essential: true },
      { key: 'status', header: t('platform.columns.status'), sortKey: 'status', render: (r) => <Badge tone={r.status === 'Active' ? 'success' : r.status === 'Suspended' ? 'danger' : 'warning'}>{t(`platform.statuses.${r.status}`)}</Badge>, essential: true },
      { key: 'deployment', header: t('platform.columns.deployment'), render: (r) => t(`platform.deployment.${r.deploymentMode}`) },
      { key: 'config', header: t('platform.columns.configVersion'), render: (r) => (r.activeConfigurationVersion ? t('common.version', { version: r.activeConfigurationVersion }) : '—') },
      { key: 'created', header: t('platform.columns.created'), sortKey: 'createdAt', render: (r) => fmt.date(r.createdAt) },
    ],
    [t, fmt],
  );

  const validateConfig = useCallback(
    async (tenant: TenantSummary) => {
      try {
        const report = await api.post<ValidationReport>(`/platform/tenants/${tenant.tenantId}/configuration/validate`, undefined, { tenant: false });
        if (report.isValid) toast.success(t('platform.configValid'));
        else toast.error(t('platform.configInvalid', { count: report.errors.length }));
      } catch (err) {
        toast.error(describeError(err, t));
      }
    },
    [t, toast],
  );

  const rowActions = useMemo<RowAction<TenantSummary>[]>(
    () => [
      { key: 'activate', label: t('actions.activate'), icon: <Power size={16} aria-hidden="true" />, visible: (r) => r.status !== 'Active', onSelect: (r) => setPending({ tenant: r, action: 'activate' }) },
      { key: 'suspend', label: t('actions.suspend'), icon: <PowerOff size={16} aria-hidden="true" />, tone: 'danger', visible: (r) => r.status === 'Active', onSelect: (r) => setPending({ tenant: r, action: 'suspend' }) },
      { key: 'validate', label: t('platform.validateConfig'), icon: <CircleCheck size={16} aria-hidden="true" />, onSelect: (r) => void validateConfig(r) },
    ],
    [t, validateConfig],
  );

  const confirm = async () => {
    if (!pending) return;
    setBusy(true);
    try {
      await api.post<TenantSummary>(`/platform/tenants/${pending.tenant.tenantId}/${pending.action}`, undefined, { tenant: false });
      toast.success(pending.action === 'activate' ? t('platform.activated') : t('platform.suspended'));
      void queryClient.invalidateQueries({ queryKey: ['listing', '/platform/tenants'] });
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
      setPending(null);
    }
  };

  return (
    <>
      <PageHeader
        title={t('platform.tenants')}
        description={t('platform.tenantsDescription')}
        actions={<Button variant="primary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => setCreating(true)}>{t('platform.newTenant')}</Button>}
      />
      <AuditIntegrity endpoint="/platform/audit/verify" platform />
      <StandardListing<TenantSummary> id="tenants" endpoint="/platform/tenants" exportEndpoint={null} columns={columns} rowKey={(r) => r.tenantId} rowLabel={(r) => r.name} rowActions={rowActions} defaultSort="name:asc" caption={t('platform.tenants')} />
      {creating && <CreateTenantDialog onClose={() => setCreating(false)} />}
      <ConfirmationDialog
        open={pending !== null}
        title={pending ? (pending.action === 'activate' ? t('actions.activate') : t('actions.suspend')) : ''}
        message={pending ? (pending.action === 'activate' ? t('platform.confirmActivate', { name: pending.tenant.name }) : t('platform.confirmSuspend', { name: pending.tenant.name })) : ''}
        tone={pending?.action === 'suspend' ? 'danger' : 'primary'}
        busy={busy}
        onConfirm={() => void confirm()}
        onCancel={() => setPending(null)}
      />
    </>
  );
}
