import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Power, PowerOff, Save } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { PermissionGroup, RoleDetail, RoleScope, SaveRoleRequest } from '../../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useLocale } from '../../../core/localization/LocaleProvider';
import { useTenant } from '../../../core/configuration/TenantProvider';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { ConfirmationDialog } from '../../../design-system/components/Dialog';
import { FormField } from '../../../design-system/components/forms/FormField';
import { RadioGroup, TextArea, TextInput } from '../../../design-system/components/forms/controls';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../../design-system/patterns/States';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import { useReturnPath } from '../../../shared/hooks/useReturnPath';
import { PermissionPicker } from './PermissionPicker';

const CODE_PATTERN = /^[a-z][a-z0-9-]{2,49}$/;
const ASSIGNABLE_SCOPES: RoleScope[] = ['assigned', 'unit', 'tenant'];
const NAME_MAX = 100;
const DESCRIPTION_MAX = 300;

type Errors = Record<string, string | undefined>;

/**
 * Create or edit a role: localized names, the case access it grants, and the permissions it contains, picked from
 * the seeded permission catalog grouped by module (names shown in the user's language).
 */
export function RoleEditorPage() {
  const { id } = useParams();
  const isNew = !id || id === 'new';
  const { t } = useTranslation();
  const toast = useToast();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { language, languages } = useLocale();
  const { profile } = useTenant();
  const listPath = useReturnPath('/admin/roles');

  const groups = useQuery({
    queryKey: ['role-permissions', language],
    queryFn: () => api.get<PermissionGroup[]>('/admin/roles/permissions'),
    staleTime: 300_000,
  });
  const role = useQuery({ queryKey: ['role', id, language], queryFn: () => api.get<RoleDetail>(`/admin/roles/${id}`), enabled: !isNew });

  const [code, setCode] = useState('');
  const [names, setNames] = useState<Record<string, string>>({});
  const [descriptions, setDescriptions] = useState<Record<string, string>>({});
  const [scope, setScope] = useState<RoleScope | ''>(isNew ? 'assigned' : '');
  const [permissions, setPermissions] = useState<string[]>([]);
  const [errors, setErrors] = useState<Errors>({});
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDeactivate, setConfirmDeactivate] = useState(false);
  const [busyAction, setBusyAction] = useState<'activate' | 'deactivate' | null>(null);

  // Default language first: a name in it is required; the other languages fall back to it.
  const defaultLanguage = profile?.defaultLanguage ?? languages[0]?.code ?? 'en';
  const orderedLanguages = useMemo(
    () => [...languages].sort((a, b) => (a.code === defaultLanguage ? -1 : b.code === defaultLanguage ? 1 : 0)),
    [languages, defaultLanguage],
  );
  const languageName = (code: string) => languages.find((l) => l.code === code)?.nativeName ?? code;

  // Load the saved role into the form (again after each save, when its concurrency stamp changes).
  const loadedStamp = useRef<string | null>(null);
  useEffect(() => {
    const d = role.data;
    if (!d || loadedStamp.current === d.concurrencyStamp) return;
    loadedStamp.current = d.concurrencyStamp;
    setCode(d.code);
    setNames({ ...d.name });
    setDescriptions({ ...(d.description ?? {}) });
    setScope(d.scope);
    setPermissions([...d.permissions]);
    setErrors({});
  }, [role.data]);

  const d = role.data;
  useDocumentTitle(isNew ? t('admin.roles.newTitle') : d?.displayName ?? t('admin.roles.edit'));

  const scopeOptions = useMemo(() => {
    const scopes = d && !ASSIGNABLE_SCOPES.includes(d.scope) ? [...ASSIGNABLE_SCOPES, d.scope] : ASSIGNABLE_SCOPES;
    return scopes.map((s) => ({ value: s, label: t(`admin.roles.scopes.${s}`), hint: t(`admin.roles.scopeHints.${s}`) }));
  }, [d, t]);
  const totalPermissions = groups.data?.reduce((n, g) => n + g.permissions.length, 0) ?? 0;

  const validate = (): Errors => {
    const e: Errors = {};
    if (isNew) {
      if (!code.trim()) e.code = t('validation.required');
      else if (!CODE_PATTERN.test(code.trim())) e.code = t('admin.roles.invalidCode');
    }
    if ((names[defaultLanguage] ?? '').trim().length < 2) e[`name.${defaultLanguage}`] = t('admin.roles.nameRequired', { language: languageName(defaultLanguage) });
    if (!scope) e.scope = t('admin.roles.scopeRequired');
    if (permissions.length === 0) e.permissions = t('admin.roles.permissionsRequired');
    return e;
  };

  const focusFirst = (e: Errors) => {
    const order = ['code', ...orderedLanguages.map((l) => `name.${l.code}`), ...orderedLanguages.map((l) => `description.${l.code}`), 'scope', 'permissions'];
    const first = order.find((k) => e[k]);
    if (!first) return;
    const target =
      first === 'scope' ? document.querySelector<HTMLInputElement>('#role-scope-group input')
      : first === 'permissions' ? document.querySelector<HTMLInputElement>('.permission-groups input')
      : document.getElementById(`role-${first.replace('.', '-')}`);
    target?.focus();
  };

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    if (saving) return;
    const e = validate();
    setErrors(e);
    if (Object.values(e).some(Boolean)) {
      setError(null);
      focusFirst(e);
      return;
    }
    setSaving(true);
    setError(null);
    const trim = (values: Record<string, string>) =>
      Object.fromEntries(Object.entries(values).map(([k, v]) => [k, v.trim()]).filter(([, v]) => v.length > 0));
    const body: SaveRoleRequest = { name: trim(names), description: trim(descriptions), scope: scope as RoleScope, permissions };
    try {
      const saved = isNew
        ? await api.post<RoleDetail>('/admin/roles', { ...body, code: code.trim() })
        : await api.put<RoleDetail>(`/admin/roles/${id}`, { ...body, concurrencyStamp: d?.concurrencyStamp });
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/roles'] });
      void queryClient.invalidateQueries({ queryKey: ['role', saved.id] });
      toast.success(t(isNew ? 'admin.roles.created' : 'admin.roles.updated', { name: saved.displayName }));
      navigate(listPath);
    } catch (err) {
      const fieldErrors = mapFieldErrors(err);
      setErrors(fieldErrors);
      setError(describeError(err, t));
      focusFirst(fieldErrors);
    } finally {
      setSaving(false);
    }
  };

  const setActive = async (active: boolean) => {
    if (!d) return;
    setBusyAction(active ? 'activate' : 'deactivate');
    setError(null);
    try {
      const saved = await api.post<RoleDetail>(`/admin/roles/${d.id}/${active ? 'activate' : 'deactivate'}`, { concurrencyStamp: d.concurrencyStamp });
      queryClient.setQueryData(['role', id, language], saved);
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/roles'] });
      toast.success(t(active ? 'admin.roles.activated' : 'admin.roles.deactivated', { name: saved.displayName }));
    } catch (err) {
      setError(describeError(err, t));
    } finally {
      setBusyAction(null);
      setConfirmDeactivate(false);
    }
  };

  if (!isNew && role.isPending) return <LoadingState variant="detail" />;
  if (!isNew && role.isError) return <ErrorState message={describeError(role.error, t)} onRetry={() => void role.refetch()} />;

  const title = isNew ? t('admin.roles.newTitle') : d?.displayName ?? '';
  const disabled = saving || busyAction !== null;

  return (
    <>
      <PageHeader
        title={title}
        breadcrumbs={[{ label: t('admin.roles.title'), to: listPath }, { label: title }]}
        meta={
          d && (
            <>
              <Badge tone={d.isSystem ? 'info' : 'neutral'}>{d.isSystem ? t('admin.roles.system') : t('admin.roles.custom')}</Badge>
              <Badge tone={d.isActive ? 'success' : 'neutral'}>{d.isActive ? t('common.active') : t('common.inactive')}</Badge>
            </>
          )
        }
        actions={
          d && !d.isSystem && (d.isActive ? (
            <Button variant="secondary" icon={<PowerOff size={18} aria-hidden="true" />} loading={busyAction === 'deactivate'} disabled={disabled} onClick={() => setConfirmDeactivate(true)}>{t('actions.deactivate')}</Button>
          ) : (
            <Button variant="success" icon={<Power size={18} aria-hidden="true" />} loading={busyAction === 'activate'} disabled={disabled} onClick={() => void setActive(true)}>{t('actions.activate')}</Button>
          ))
        }
      />
      <form className="stack-lg" noValidate onSubmit={(e) => void save(e)}>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        {d?.isSystem && <Alert tone="info">{t('admin.roles.systemNotice')}</Alert>}
        {d && d.userCount > 0 && <Alert tone="warning">{t('admin.roles.usersNotice', { count: d.userCount })}</Alert>}

        <Card title={t('admin.roles.details')}>
          <div className="stack">
            <FormField id="role-code" label={t('admin.roles.fields.code')} required={isNew} showOptional={false} help={isNew ? t('admin.roles.fields.codeHelp') : undefined} error={errors.code}>
              {(aria) => (
                <TextInput {...aria} className="mono" value={code} maxLength={50} autoComplete="off" spellCheck={false}
                  readOnly={!isNew} disabled={disabled && isNew} onChange={(e) => setCode(e.target.value.toLowerCase())} />
              )}
            </FormField>
            <div className="role-names">
              {orderedLanguages.map((l) => (
                <FormField key={l.code} id={`role-name-${l.code}`} label={t('admin.roles.fields.nameIn', { language: l.nativeName })}
                  required={l.code === defaultLanguage} error={errors[`name.${l.code}`]}>
                  {(aria) => (
                    <TextInput {...aria} lang={l.code} dir={l.direction} value={names[l.code] ?? ''} maxLength={NAME_MAX} disabled={disabled}
                      onChange={(e) => setNames((n) => ({ ...n, [l.code]: e.target.value }))} />
                  )}
                </FormField>
              ))}
            </div>
            <div className="role-names">
              {orderedLanguages.map((l) => (
                <FormField key={l.code} id={`role-description-${l.code}`} label={t('admin.roles.fields.descriptionIn', { language: l.nativeName })}
                  error={errors[`description.${l.code}`]}>
                  {(aria) => (
                    <TextArea {...aria} lang={l.code} dir={l.direction} rows={2} value={descriptions[l.code] ?? ''} maxLength={DESCRIPTION_MAX} disabled={disabled}
                      onChange={(e) => setDescriptions((n) => ({ ...n, [l.code]: e.target.value }))} />
                  )}
                </FormField>
              ))}
            </div>
            <FormField id="role-scope" label={t('admin.roles.fields.scope')} help={t('admin.roles.fields.scopeHelp')} required group error={errors.scope}>
              {(aria) => (
                <RadioGroup name="role-scope" options={scopeOptions} value={scope} disabled={disabled} describedBy={aria['aria-describedby']}
                  onChange={(v) => setScope(v as RoleScope)} />
              )}
            </FormField>
          </div>
        </Card>

        <Card title={t('admin.roles.permissions')}>
          <div className="stack">
            <p className="text-small text-muted">{t('admin.roles.permissionsHelp')}</p>
            <p className="text-small" aria-live="polite">
              <strong>{t('admin.roles.selectedTotal', { count: permissions.length })}</strong>
              {totalPermissions > 0 && <span className="text-muted"> · {t('admin.roles.selectedOf', { count: permissions.length, total: totalPermissions })}</span>}
            </p>
            {errors.permissions && <Alert tone="danger" role="alert">{errors.permissions}</Alert>}
            {groups.isPending ? (
              <LoadingState rows={4} />
            ) : groups.isError ? (
              <ErrorState message={describeError(groups.error, t)} onRetry={() => void groups.refetch()} />
            ) : (
              <PermissionPicker groups={groups.data} value={permissions} onChange={setPermissions} disabled={disabled} invalid={Boolean(errors.permissions)} />
            )}
          </div>
        </Card>

        <div className="cluster">
          <Button type="submit" variant="primary" icon={<Save size={18} aria-hidden="true" />} loading={saving} disabled={busyAction !== null}>{t('actions.save')}</Button>
          <Button variant="secondary" onClick={() => navigate(listPath)} disabled={saving}>{t('actions.cancel')}</Button>
        </div>
      </form>
      <ConfirmationDialog
        open={confirmDeactivate}
        title={t('admin.roles.confirmDeactivateTitle')}
        message={t('admin.roles.confirmDeactivate')}
        confirmLabel={t('actions.deactivate')}
        tone="danger"
        busy={busyAction === 'deactivate'}
        onConfirm={() => void setActive(false)}
        onCancel={() => setConfirmDeactivate(false)}
      />
    </>
  );
}
