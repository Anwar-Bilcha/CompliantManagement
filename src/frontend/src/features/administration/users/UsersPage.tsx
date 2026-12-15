import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQueryClient } from '@tanstack/react-query';
import { KeyRound, Pencil, Plus, ShieldCheck, ShieldOff } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { AdminUser } from '../../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useLocale } from '../../../core/localization/LocaleProvider';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { ConfirmationDialog, Dialog } from '../../../design-system/components/Dialog';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { FormBuilder } from '../../../shared/components/forms/FormBuilder';
import { StandardListing } from '../../../shared/components/listing/StandardListing';
import type { ListingColumn, RowAction } from '../../../shared/components/listing/DataTable';
import type { ListingFilter } from '../../../shared/components/listing/FilterPanel';
import { focusFirstError, useFormState } from '../../../shared/hooks/useFormState';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import type { UiFieldDefinition } from '../../../shared/validation/engine';

export const PASSWORD_PATTERN = '^(?=.*[a-z])(?=.*[A-Z])(?=.*\\d).{10,}$';

function UserDialog({ user, onClose }: { user: AdminUser | null | 'new'; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const queryClient = useQueryClient();
  const { languages } = useLocale();
  const isNew = user === 'new';
  const existing = isNew ? null : user;
  const form = useFormState<Record<string, unknown>>(
    existing
      ? { userName: existing.userName, fullName: existing.fullName, email: existing.email ?? '', phone: existing.phone ?? '', unit: existing.unit?.code ?? null, roles: existing.roles.map((r) => r.code), preferredLanguage: existing.preferredLanguage, isActive: existing.isActive, mfaRequired: existing.mfaRequired }
      : { roles: [], isActive: true },
  );
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fields = useMemo<UiFieldDefinition[]>(
    () => [
      { key: 'userName', type: 'text', label: t('admin.users.fields.userName'), required: true, minLength: 3, maxLength: 50, pattern: '^[A-Za-z0-9._-]+$', readOnly: !isNew, autoComplete: 'off' },
      { key: 'fullName', type: 'text', label: t('admin.users.fields.fullName'), required: true, minLength: 2, maxLength: 150 },
      { key: 'email', type: 'email', label: t('admin.users.fields.email'), required: false, maxLength: 200 },
      { key: 'phone', type: 'phone', label: t('admin.users.fields.phone'), required: false, maxLength: 20 },
      { key: 'unit', type: 'select', label: t('admin.users.fields.unit'), required: false, options: { list: 'organization-units' } },
      { key: 'roles', type: 'multiselect', label: t('admin.users.fields.roles'), required: true, options: { list: 'roles' }, validation: { minItems: 1 } },
      { key: 'preferredLanguage', type: 'select', label: t('admin.users.fields.preferredLanguage'), required: false, staticOptions: languages.map((l) => ({ value: l.code, label: l.nativeName })) },
      ...(isNew
        ? [{ key: 'password', type: 'password' as const, label: t('admin.users.fields.password'), required: true, maxLength: 200, pattern: PASSWORD_PATTERN, patternMessage: t('validation.passwordPolicy'), help: t('validation.passwordPolicy') }]
        : [
            { key: 'isActive', type: 'checkbox' as const, label: t('admin.users.fields.isActive'), required: false },
            { key: 'mfaRequired', type: 'checkbox' as const, label: t('admin.users.fields.mfaRequired'), help: t('admin.users.fields.mfaRequiredHelp'), required: false },
          ]),
    ],
    [t, isNew, languages],
  );

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    if (busy) return;
    const errors = form.validate(fields, {});
    if (Object.values(errors).some(Boolean)) {
      focusFirstError(errors, 'user-', fields.map((f) => f.key));
      return;
    }
    setBusy(true);
    setError(null);
    const v = form.values;
    const body = {
      fullName: String(v.fullName).trim(),
      email: String(v.email ?? '').trim() || null,
      phone: String(v.phone ?? '').trim() || null,
      unit: v.unit || null,
      roles: v.roles,
      preferredLanguage: v.preferredLanguage || null,
    };
    try {
      if (isNew) {
        await api.post<AdminUser>('/admin/users', { ...body, userName: String(v.userName).trim(), password: v.password });
        toast.success(t('admin.users.created', { name: body.fullName }));
      } else if (existing) {
        await api.put<AdminUser>(`/admin/users/${existing.id}`, { ...body, isActive: v.isActive === true, mfaRequired: v.mfaRequired === true });
        toast.success(t('admin.users.updated', { name: body.fullName }));
      }
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/users'] });
      onClose();
    } catch (err) {
      form.setErrors(mapFieldErrors(err));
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
      title={isNew ? t('admin.users.new') : t('admin.users.edit')}
      wide
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" form="user-form" variant="primary" loading={busy}>{t('actions.save')}</Button>
        </>
      }
    >
      <form id="user-form" className="stack" noValidate onSubmit={save}>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={{}} idPrefix="user-" onOptions={form.registerOptions} disabled={busy} />
      </form>
    </Dialog>
  );
}

function ResetPasswordDialog({ user, onClose }: { user: AdminUser; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const form = useFormState<Record<string, unknown>>({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fields: UiFieldDefinition[] = [{ key: 'newPassword', type: 'password', label: t('admin.users.newPassword'), required: true, pattern: PASSWORD_PATTERN, patternMessage: t('validation.passwordPolicy'), help: t('validation.passwordPolicy') }];
  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    const errors = form.validate(fields, {});
    if (Object.values(errors).some(Boolean)) return focusFirstError(errors, 'pwd-');
    setBusy(true);
    try {
      await api.post(`/admin/users/${user.id}/reset-password`, { newPassword: form.values.newPassword });
      toast.success(t('admin.users.passwordReset'));
      onClose();
    } catch (err) {
      form.setErrors(mapFieldErrors(err));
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
      title={t('admin.users.resetPasswordFor', { name: user.fullName })}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" form="pwd-form" variant="primary" loading={busy}>{t('admin.users.resetPassword')}</Button>
        </>
      }
    >
      <form id="pwd-form" className="stack" noValidate onSubmit={save}>
        {error && <Alert tone="danger">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={{}} idPrefix="pwd-" />
      </form>
    </Dialog>
  );
}

export function UsersPage() {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const [editing, setEditing] = useState<AdminUser | 'new' | null>(null);
  const [resetting, setResetting] = useState<AdminUser | null>(null);
  const [resettingMfa, setResettingMfa] = useState<AdminUser | null>(null);
  const [busy, setBusy] = useState(false);
  const toast = useToast();
  const queryClient = useQueryClient();
  useDocumentTitle(t('admin.users.title'));

  const resetMfa = async (u: AdminUser) => {
    setBusy(true);
    try {
      await api.post<AdminUser>(`/admin/users/${u.id}/reset-mfa`);
      toast.success(t('admin.users.mfaReset', { name: u.fullName }));
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/users'] });
      setResettingMfa(null);
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(false);
    }
  };

  const columns = useMemo<ListingColumn<AdminUser>[]>(
    () => [
      {
        key: 'name',
        header: t('admin.users.columns.name'),
        sortKey: 'fullName',
        primary: true,
        render: (u) => (
          <span className="stack-sm" style={{ gap: 0 }}>
            <span>{u.fullName}</span>
            <span className="text-small text-muted mono">{u.userName}</span>
          </span>
        ),
      },
      { key: 'email', header: t('admin.users.columns.email'), sortKey: 'email', render: (u) => u.email ?? '—' },
      { key: 'phone', header: t('admin.users.columns.phone'), render: (u) => u.phone ?? '—', defaultHidden: true },
      { key: 'unit', header: t('admin.users.columns.unit'), sortKey: 'unit', render: (u) => u.unit?.label ?? '—', essential: true },
      {
        key: 'roles',
        header: t('admin.users.columns.roles'),
        essential: true,
        render: (u) => (
          <span className="chips">
            {u.roles.map((r) => (
              <span key={r.code} className="chip chip--static">{r.label}</span>
            ))}
          </span>
        ),
      },
      { key: 'status', header: t('admin.users.columns.status'), sortKey: 'isActive', render: (u) => <Badge tone={u.isActive ? 'success' : 'neutral'}>{u.isActive ? t('common.active') : t('common.inactive')}</Badge> },
      {
        key: 'mfa',
        header: t('admin.users.columns.mfa'),
        render: (u) => (
          <span className="cluster">
            {u.mfaEnabled ? <Badge tone="success" icon={<ShieldCheck size={14} aria-hidden="true" />}>{t(`mfa.methods.${u.mfaMethod ?? 'totp'}`)}</Badge> : <Badge tone="neutral">{t('admin.users.mfaOff')}</Badge>}
            {u.mfaRequired && <Badge tone="warning">{t('admin.users.mfaRequired')}</Badge>}
          </span>
        ),
      },
      { key: 'lastLogin', header: t('admin.users.columns.lastLogin'), sortKey: 'lastLoginAt', render: (u) => (u.lastLoginAt ? fmt.dateTime(u.lastLoginAt) : t('admin.users.never')) },
    ],
    [t, fmt],
  );

  const filters = useMemo<ListingFilter[]>(
    () => [
      { key: 'role', label: t('admin.users.filters.role'), type: 'select', list: 'roles' },
      { key: 'unit', label: t('admin.users.filters.unit'), type: 'select', list: 'organization-units' },
      { key: 'active', label: t('admin.users.filters.active'), type: 'select', options: [{ value: 'true', label: t('common.active') }, { value: 'false', label: t('common.inactive') }] },
    ],
    [t],
  );

  const rowActions = useMemo<RowAction<AdminUser>[]>(
    () => [
      { key: 'edit', label: t('actions.edit'), icon: <Pencil size={16} aria-hidden="true" />, onSelect: (u) => setEditing(u) },
      { key: 'reset', label: t('admin.users.resetPassword'), icon: <KeyRound size={16} aria-hidden="true" />, onSelect: (u) => setResetting(u) },
      { key: 'reset-mfa', label: t('admin.users.resetMfa'), icon: <ShieldOff size={16} aria-hidden="true" />, visible: (u) => u.mfaEnabled, onSelect: (u) => setResettingMfa(u) },
    ],
    [t],
  );

  return (
    <>
      <PageHeader
        title={t('admin.users.title')}
        description={t('admin.users.description')}
        actions={<Button variant="primary" icon={<Plus size={18} aria-hidden="true" />} onClick={() => setEditing('new')}>{t('admin.users.new')}</Button>}
      />
      <StandardListing<AdminUser>
        id="admin-users"
        endpoint="/admin/users"
        exportEndpoint="/admin/users/export"
        columns={columns}
        filters={filters}
        rowKey={(u) => u.id}
        rowLabel={(u) => u.fullName}
        rowActions={rowActions}
        defaultSort="fullName:asc"
        caption={t('admin.users.title')}
      />
      {editing && <UserDialog user={editing} onClose={() => setEditing(null)} />}
      {resetting && <ResetPasswordDialog user={resetting} onClose={() => setResetting(null)} />}
      <ConfirmationDialog
        open={!!resettingMfa}
        title={t('admin.users.resetMfa')}
        message={t('admin.users.confirmResetMfa', { name: resettingMfa?.fullName ?? '' })}
        confirmLabel={t('admin.users.resetMfa')}
        tone="danger"
        busy={busy}
        onConfirm={() => resettingMfa && void resetMfa(resettingMfa)}
        onCancel={() => setResettingMfa(null)}
      />
    </>
  );
}
