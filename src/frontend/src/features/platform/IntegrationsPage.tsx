import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Mail, MessageSquare, PlugZap, Send, Trash2 } from 'lucide-react';
import { api } from '../../core/api/client';
import type {
  IntegrationChannel, IntegrationFieldDef, IntegrationOverview, IntegrationProvider, IntegrationSetting, IntegrationTestResult,
} from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useFormatters } from '../../core/localization/format';
import { useToast } from '../../core/notifications/ToastProvider';
import { Alert } from '../../design-system/components/Alert';
import { Badge } from '../../design-system/components/Badge';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { ConfirmationDialog, Dialog } from '../../design-system/components/Dialog';
import { Tabs } from '../../design-system/components/Tabs';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import { focusFirstError, useFormState } from '../../shared/hooks/useFormState';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import type { UiFieldDefinition } from '../../shared/validation/engine';

const PLATFORM = 'platform';
const OPTS = { tenant: false } as const;
/** Provider shown first when a scope has no settings yet. */
const SUGGESTED: Record<IntegrationChannel, string> = { email: 'smtp', sms: 'afromessage' };

function visible(field: IntegrationFieldDef, values: Record<string, unknown>) {
  return !field.visibleWhenField || (field.visibleWhenValues ?? []).includes(String(values[field.visibleWhenField] ?? ''));
}

function useProviderLabel() {
  const { t } = useTranslation();
  return (code: string) => (code ? t(`platform.integrations.providers.${code}`, { defaultValue: code }) : t('platform.integrations.notSet'));
}

/** The form values for a provider: stored settings, otherwise the catalog defaults. Secret inputs always start empty. */
function valuesFor(provider: IntegrationProvider | undefined, setting: IntegrationSetting | undefined, previous?: Record<string, unknown>) {
  const values: Record<string, unknown> = {};
  for (const f of provider?.fields ?? []) {
    if (f.secret) values[f.key] = '';
    else values[f.key] = (setting?.provider === provider?.code ? setting?.settings[f.key] : null) ?? (previous?.[f.key] || null) ?? f.default ?? '';
  }
  return values;
}

function TestDialog({ channel, scope, onClose, onDone }: { channel: IntegrationChannel; scope: string; onClose: () => void; onDone: (r: IntegrationTestResult) => void }) {
  const { t } = useTranslation();
  const form = useFormState<Record<string, unknown>>({ recipient: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fields = useMemo<UiFieldDefinition[]>(
    () => [{
      key: 'recipient', type: channel === 'email' ? 'email' : 'phone', required: true, maxLength: 200, autoComplete: channel === 'email' ? 'email' : 'tel',
      label: t(channel === 'email' ? 'platform.integrations.recipientEmail' : 'platform.integrations.recipientSms'),
      help: t('platform.integrations.testHelp'),
    }],
    [channel, t],
  );

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    const errors = form.validate(fields, form.values);
    if (Object.values(errors).some(Boolean)) return focusFirstError(errors, 'test-', ['recipient']);
    setBusy(true);
    setError(null);
    try {
      const result = await api.post<IntegrationTestResult>(`/platform/integrations/${channel}/test`, { mode: 'send', recipient: String(form.values.recipient).trim() }, { ...OPTS, query: { scope } });
      onDone(result);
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
      title={t('platform.integrations.testTitle')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>{t('actions.cancel')}</Button>
          <Button type="submit" form="integration-test-form" variant="primary" loading={busy} icon={<Send size={16} aria-hidden="true" />}>
            {t('platform.integrations.send')}
          </Button>
        </>
      }
    >
      <form id="integration-test-form" className="stack" noValidate onSubmit={submit}>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={form.values} idPrefix="test-" disabled={busy} />
      </form>
    </Dialog>
  );
}

function IntegrationEditor({ channel, scope, scopeName, providers, onChanged }: {
  channel: IntegrationChannel; scope: string; scopeName: string; providers: IntegrationProvider[]; onChanged: () => void;
}) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const providerLabel = useProviderLabel();
  const queryClient = useQueryClient();
  const queryKey = ['platform-integration', channel, scope];
  const setting = useQuery({ queryKey, queryFn: () => api.get<IntegrationSetting>(`/platform/integrations/${channel}`, { scope }, OPTS) });
  const form = useFormState<Record<string, unknown>>({});
  const [initial, setInitial] = useState('');
  const [busy, setBusy] = useState<'save' | 'verify' | 'remove' | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [testing, setTesting] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [result, setResult] = useState<IntegrationTestResult | null>(null);

  const data = setting.data;
  useEffect(() => {
    if (!data) return;
    const code = data.exists ? data.provider : SUGGESTED[channel];
    const next = { provider: code, isEnabled: data.isEnabled, ...valuesFor(providers.find((p) => p.code === code), data) };
    form.reset(next);
    setInitial(JSON.stringify(next));
    setResult(null);
    setError(null);
  }, [data, channel, providers]);

  const provider = providers.find((p) => p.code === form.values.provider);
  const secretsSet = data?.provider === provider?.code ? data?.secrets ?? {} : {};
  const dirty = initial !== '' && JSON.stringify(form.values) !== initial;

  const fields = useMemo<UiFieldDefinition[]>(() => {
    const list: UiFieldDefinition[] = [
      {
        key: 'provider', type: 'select', required: true, label: t('platform.integrations.provider'),
        help: provider ? t(`platform.integrations.providerHelp.${provider.code}`, { defaultValue: '' }) || null : null,
        staticOptions: providers.map((p) => ({ value: p.code, label: providerLabel(p.code) })),
      },
    ];
    for (const f of provider?.fields ?? []) {
      const isSet = f.secret && secretsSet[f.key];
      list.push({
        key: f.key,
        type: f.type === 'password' ? 'password' : f.type,
        label: t(`platform.integrations.fields.${f.key}`, { defaultValue: f.key }),
        help: isSet ? t('platform.integrations.secretSet') : t(`platform.integrations.fieldHelp.${f.key}`, { defaultValue: '' }) || null,
        required: f.secret ? f.required && !isSet : f.required,
        min: f.type === 'number' ? f.min ?? null : null,
        max: f.type === 'number' ? f.max ?? null : null,
        maxLength: f.type === 'textarea' ? 4000 : f.type === 'number' ? null : 500,
        staticOptions: f.options?.map((o) => ({ value: o, label: t(`platform.integrations.options.${f.key}.${o}`, { defaultValue: o }) })) ?? null,
        visibleWhen: f.visibleWhenField ? { field: f.visibleWhenField, op: 'in', value: f.visibleWhenValues ?? [] } : null,
        autoComplete: f.secret ? 'new-password' : 'off',
      });
    }
    list.push({ key: 'isEnabled', type: 'checkbox', required: false, label: t('platform.integrations.enabled'), help: t('platform.integrations.enabledHelp') });
    return list;
  }, [provider, providers, providerLabel, secretsSet, t]);

  const onChange = (key: string, value: unknown) => {
    if (key === 'provider') {
      const next = providers.find((p) => p.code === value);
      form.setValues((prev) => ({ provider: value, isEnabled: prev.isEnabled, ...valuesFor(next, data, prev) }));
      return;
    }
    form.setValue(key, value);
  };

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey });
    onChanged();
  };

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    const errors = form.validate(fields, form.values);
    if (Object.values(errors).some(Boolean)) return focusFirstError(errors, `${channel}-`, fields.map((f) => f.key));
    if (!provider) return;
    setBusy('save');
    setError(null);
    const shown = provider.fields.filter((f) => visible(f, form.values));
    const settings = Object.fromEntries(shown.filter((f) => !f.secret).map((f) => [f.key, String(form.values[f.key] ?? '').trim()]));
    const secrets = Object.fromEntries(shown.filter((f) => f.secret && String(form.values[f.key] ?? '') !== '').map((f) => [f.key, String(form.values[f.key])]));
    try {
      const saved = await api.put<IntegrationSetting>(`/platform/integrations/${channel}`,
        { provider: provider.code, isEnabled: form.values.isEnabled !== false, settings, secrets }, { ...OPTS, query: { scope } });
      queryClient.setQueryData(queryKey, saved);
      onChanged();
      toast.success(t('platform.integrations.saved'));
    } catch (err) {
      form.setErrors(mapFieldErrors(err));
      setError(describeError(err, t));
    } finally {
      setBusy(null);
    }
  };

  const verify = async () => {
    setBusy('verify');
    try {
      setResult(await api.post<IntegrationTestResult>(`/platform/integrations/${channel}/test`, { mode: 'verify' }, { ...OPTS, query: { scope } }));
      refresh();
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(null);
    }
  };

  const remove = async () => {
    setBusy('remove');
    try {
      await api.delete(`/platform/integrations/${channel}`, { ...OPTS, query: { scope } });
      setRemoving(false);
      toast.success(t('platform.integrations.removed'));
      refresh();
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusy(null);
    }
  };

  if (setting.isPending) return <LoadingState variant="detail" rows={4} />;
  if (setting.isError) return <ErrorState message={describeError(setting.error, t)} onRetry={() => void setting.refetch()} />;

  const s = setting.data;
  const lastTest = result
    ? { ok: result.succeeded, message: result.message, at: result.testedAt }
    : s.lastTestedAt ? { ok: !!s.lastTestSucceeded, message: s.lastTestMessage ?? '', at: s.lastTestedAt } : null;
  const usingNow = s.effectiveProvider
    ? t('platform.integrations.usingNow', { provider: providerLabel(s.effectiveProvider), source: t(`platform.integrations.sources.${s.effectiveSource}`, { defaultValue: s.effectiveSource }) })
    : t('platform.integrations.noPlatformDefault');

  return (
    <div className="stack">
      <p className="text-muted">{usingNow}</p>
      {!s.exists && scope !== PLATFORM && <Alert tone="info">{t('platform.integrations.noOverride', { name: scopeName })}</Alert>}
      {lastTest && (
        <Alert tone={lastTest.ok ? 'success' : 'danger'} role="status" title={lastTest.ok ? t('platform.integrations.testSucceeded') : t('platform.integrations.testFailed')}>
          <span style={{ overflowWrap: 'anywhere' }}>{lastTest.message}</span>{' '}
          <span className="text-muted text-small">{t('platform.integrations.lastTest', { time: fmt.dateTime(lastTest.at) })}</span>
        </Alert>
      )}
      <form id={`integration-${channel}`} className="stack" noValidate onSubmit={save}>
        {error && <Alert tone="danger" role="alert">{error}</Alert>}
        <FormBuilder fields={fields} values={form.values} onChange={onChange} errors={form.errors} scope={form.values} idPrefix={`${channel}-`} disabled={busy !== null} />
        {s.updatedAt && <p className="text-muted text-small">{t('platform.integrations.updated', { time: fmt.dateTime(s.updatedAt), user: s.updatedBy ?? '—' })}</p>}
        {dirty && s.exists && <p className="text-muted text-small">{t('platform.integrations.unsaved')}</p>}
        <div className="cluster">
          <Button type="submit" variant="primary" loading={busy === 'save'} disabled={busy !== null && busy !== 'save'}>{t('actions.save')}</Button>
          <Button variant="secondary" icon={<PlugZap size={16} aria-hidden="true" />} onClick={() => void verify()} loading={busy === 'verify'}
            disabled={!s.exists || dirty || (busy !== null && busy !== 'verify')}>
            {t('platform.integrations.verify')}
          </Button>
          <Button variant="secondary" icon={<Send size={16} aria-hidden="true" />} onClick={() => setTesting(true)} disabled={!s.exists || dirty || busy !== null}>
            {t('platform.integrations.sendTest')}
          </Button>
          {s.exists && (
            <Button variant="danger" icon={<Trash2 size={16} aria-hidden="true" />} onClick={() => setRemoving(true)} disabled={busy !== null}>
              {t('platform.integrations.remove')}
            </Button>
          )}
        </div>
      </form>
      {testing && <TestDialog channel={channel} scope={scope} onClose={() => setTesting(false)} onDone={(r) => { setResult(r); refresh(); }} />}
      <ConfirmationDialog
        open={removing}
        title={t('platform.integrations.confirmRemoveTitle')}
        message={t('platform.integrations.confirmRemove', { name: scopeName })}
        confirmLabel={t('platform.integrations.remove')}
        tone="danger"
        busy={busy === 'remove'}
        onConfirm={() => void remove()}
        onCancel={() => setRemoving(false)}
      />
    </div>
  );
}

export function IntegrationsPage() {
  const { t } = useTranslation();
  const providerLabel = useProviderLabel();
  const queryClient = useQueryClient();
  const [scope, setScope] = useState(PLATFORM);
  const [channel, setChannel] = useState<IntegrationChannel>('email');
  useDocumentTitle(t('platform.integrations.title'));
  const overview = useQuery({ queryKey: ['platform-integrations'], queryFn: () => api.get<IntegrationOverview>('/platform/integrations', undefined, OPTS) });
  const scopeForm = useMemo(() => ({ scope }), [scope]);

  if (overview.isPending) return <LoadingState variant="detail" rows={6} />;
  if (overview.isError) return <ErrorState message={describeError(overview.error, t)} onRetry={() => void overview.refetch()} />;

  const { catalog, scopes, items } = overview.data;
  const nameOf = (code: string) => (code === PLATFORM ? t('platform.integrations.platformDefault') : scopes.find((s) => s.scope === code)?.name ?? code);
  const item = (scopeCode: string, ch: IntegrationChannel) => items.find((i) => i.scope === scopeCode && i.channel === ch);
  const onChanged = () => void queryClient.invalidateQueries({ queryKey: ['platform-integrations'] });

  const cell = (scopeCode: string, ch: IntegrationChannel) => {
    const i = item(scopeCode, ch);
    if (!i || !i.provider) return <span className="text-muted">{t('platform.integrations.notSet')}</span>;
    return (
      <div className="stack-sm">
        <span className="cluster">
          <Badge tone={i.provider === 'log' ? 'neutral' : 'info'}>{providerLabel(i.provider)}</Badge>
          {i.lastTestSucceeded != null && (
            <Badge tone={i.lastTestSucceeded ? 'success' : 'danger'}>{t(i.lastTestSucceeded ? 'platform.integrations.testSucceeded' : 'platform.integrations.testFailed')}</Badge>
          )}
        </span>
        <span className="text-muted text-small">{t(`platform.integrations.sources.${i.source}`, { defaultValue: i.source })}</span>
      </div>
    );
  };

  const scopeFields: UiFieldDefinition[] = [{
    key: 'scope', type: 'select', required: true, label: t('platform.integrations.scopeLabel'), help: t('platform.integrations.scopeHelp'),
    staticOptions: scopes.map((s) => ({ value: s.scope, label: nameOf(s.scope) })),
  }];

  return (
    <div className="stack-lg">
      <PageHeader title={t('platform.integrations.title')} description={t('platform.integrations.description')} />
      <Card title={t('platform.integrations.summaryTitle')} id="integration-summary">
        <div className="table-wrap">
          <table className="table">
            <caption className="visually-hidden">{t('platform.integrations.summaryTitle')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('platform.integrations.columns.scope')}</th>
                <th scope="col">{t('platform.integrations.columns.email')}</th>
                <th scope="col">{t('platform.integrations.columns.sms')}</th>
              </tr>
            </thead>
            <tbody>
              {scopes.map((s) => (
                <tr key={s.scope} aria-current={s.scope === scope ? 'true' : undefined}>
                  <th scope="row">
                    <button type="button" className="btn btn--link" onClick={() => setScope(s.scope)}>{nameOf(s.scope)}</button>
                  </th>
                  <td>{cell(s.scope, 'email')}</td>
                  <td>{cell(s.scope, 'sms')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      <Card>
        <div className="stack">
          <FormBuilder fields={scopeFields} values={scopeForm} onChange={(_, v) => v && setScope(String(v))} scope={scopeForm} idPrefix="integration-" />
          <Tabs
            label={t('platform.integrations.title')}
            active={channel}
            onChange={(k) => setChannel(k as IntegrationChannel)}
            items={(['email', 'sms'] as const).map((ch) => ({
              key: ch,
              label: (
                <span className="cluster">
                  {ch === 'email' ? <Mail size={16} aria-hidden="true" /> : <MessageSquare size={16} aria-hidden="true" />}
                  {t(`platform.integrations.channels.${ch}`)}
                </span>
              ),
              content: (
                <IntegrationEditor
                  key={`${ch}-${scope}`}
                  channel={ch}
                  scope={scope}
                  scopeName={nameOf(scope)}
                  providers={catalog.find((c) => c.channel === ch)?.providers ?? []}
                  onChanged={onChanged}
                />
              ),
            }))}
          />
        </div>
      </Card>
    </div>
  );
}
