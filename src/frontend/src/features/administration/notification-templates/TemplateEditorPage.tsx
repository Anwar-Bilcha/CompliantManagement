import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, Power, PowerOff, RotateCcw, Save, Send } from 'lucide-react';
import { api } from '../../../core/api/client';
import type { TemplateDetail, TemplatePreview } from '../../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { Alert } from '../../../design-system/components/Alert';
import { Badge } from '../../../design-system/components/Badge';
import { Button } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { ConfirmationDialog } from '../../../design-system/components/Dialog';
import { CharacterCounter, FormField } from '../../../design-system/components/forms/FormField';
import { TextArea, TextInput } from '../../../design-system/components/forms/controls';
import { PageHeader } from '../../../design-system/patterns/PageHeader';
import { ErrorState, LoadingState } from '../../../design-system/patterns/States';
import { FormBuilder } from '../../../shared/components/forms/FormBuilder';
import { focusFirstError, useFormState } from '../../../shared/hooks/useFormState';
import { useDebouncedValue } from '../../../shared/hooks/useDebouncedValue';
import { useDocumentTitle } from '../../../shared/hooks/useDocumentTitle';
import { useReturnPath } from '../../../shared/hooks/useReturnPath';
import type { UiFieldDefinition } from '../../../shared/validation/engine';
import { useNotificationCatalog } from './TemplatesPage';

type TextTarget = 'subject' | 'body';

/**
 * Plain-language notification template editor (SRS §8): no HTML or code. Placeholders are inserted
 * from a list filtered by event and channel; the backend renders and validates the final message.
 */
export function TemplateEditorPage() {
  const { id } = useParams();
  const isNew = !id || id === 'new';
  const { t } = useTranslation();
  const fmt = useFormatters();
  const toast = useToast();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const catalog = useNotificationCatalog();
  const template = useQuery({ queryKey: ['template', id], queryFn: () => api.get<TemplateDetail>(`/admin/notification-templates/${id}`), enabled: !isNew });
  const form = useFormState<Record<string, unknown>>({ recipients: [] });
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');
  const [changeNote, setChangeNote] = useState('');
  const [textErrors, setTextErrors] = useState<{ subject?: string; body?: string }>({});
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [restoreVersion, setRestoreVersion] = useState<number | null>(null);
  const [busyAction, setBusyAction] = useState<string | null>(null);
  const subjectRef = useRef<HTMLInputElement>(null);
  const bodyRef = useRef<HTMLTextAreaElement>(null);
  const lastTarget = useRef<TextTarget>('body');
  const listPath = useReturnPath('/admin/notification-templates');

  useDocumentTitle(isNew ? t('admin.templates.newTitle') : template.data?.name ?? t('admin.templates.editTitle'));

  // Load the existing template into the form once.
  const loadedVersion = useRef<number | null>(null);
  useEffect(() => {
    const d = template.data;
    if (!d || loadedVersion.current === d.version) return;
    loadedVersion.current = d.version;
    form.reset({ name: d.name, event: d.event.code, channel: d.channel.code, language: d.language.code, recipients: d.recipients.map((r) => r.code) });
    setSubject(d.subject ?? '');
    setBody(d.body);
    setChangeNote('');
  }, [template.data, form]);

  const values = form.values;
  const event = catalog.data?.events.find((e) => e.code === values.event);
  const channel = catalog.data?.channels.find((c) => c.code === values.channel);
  const placeholders = useMemo(() => (event?.placeholders ?? []).filter((p) => !channel || p.channels.includes(channel.code)), [event, channel]);
  const groups = useMemo(() => Array.from(new Set(placeholders.map((p) => p.group))), [placeholders]);

  const metaFields = useMemo<UiFieldDefinition[]>(
    () => [
      { key: 'name', type: 'text', label: t('admin.templates.fields.name'), required: true, minLength: 3, maxLength: 150 },
      { key: 'event', type: 'select', label: t('admin.templates.fields.event'), required: true, readOnly: !isNew, staticOptions: catalog.data?.events.map((e) => ({ value: e.code, label: e.label })) ?? [] },
      { key: 'channel', type: 'select', label: t('admin.templates.fields.channel'), required: true, readOnly: !isNew, staticOptions: catalog.data?.channels.map((c) => ({ value: c.code, label: c.label })) ?? [] },
      { key: 'language', type: 'select', label: t('admin.templates.fields.language'), required: true, readOnly: !isNew, staticOptions: catalog.data?.languages ?? [] },
      { key: 'recipients', type: 'multiselect', label: t('admin.templates.fields.recipients'), required: true, staticOptions: catalog.data?.recipientTypes ?? [], validation: { minItems: 1 } },
    ],
    [t, isNew, catalog.data],
  );

  // Live preview with sample data (debounced).
  const previewInput = useDebouncedValue({ event: values.event, channel: values.channel, language: values.language, subject, body }, 600);
  const preview = useQuery({
    queryKey: ['template-preview', previewInput],
    queryFn: () => api.post<TemplatePreview>('/admin/notification-templates/preview', { ...previewInput, subject: channel?.requiresSubject ? previewInput.subject : null }),
    enabled: !!previewInput.event && !!previewInput.channel && !!previewInput.language && !!previewInput.body.trim(),
  });

  const insertPlaceholder = (key: string) => {
    const token = `{${key}}`;
    const target = channel?.requiresSubject ? lastTarget.current : 'body';
    const el = target === 'subject' ? subjectRef.current : bodyRef.current;
    const current = target === 'subject' ? subject : body;
    const start = el?.selectionStart ?? current.length;
    const end = el?.selectionEnd ?? current.length;
    const next = current.slice(0, start) + token + current.slice(end);
    if (target === 'subject') setSubject(next);
    else setBody(next);
    window.setTimeout(() => {
      el?.focus();
      el?.setSelectionRange(start + token.length, start + token.length);
    }, 0);
  };

  const save = async (event?: React.FormEvent) => {
    event?.preventDefault();
    if (saving) return;
    const tErr: { subject?: string; body?: string } = {};
    if (channel?.requiresSubject && !subject.trim()) tErr.subject = t('validation.required');
    if (!body.trim()) tErr.body = t('validation.required');
    setTextErrors(tErr);
    const errors = form.validate(metaFields, {});
    if (Object.values(errors).some(Boolean)) {
      focusFirstError(errors, 'tpl-', metaFields.map((f) => f.key));
      return;
    }
    if (tErr.subject || tErr.body) {
      (tErr.subject ? subjectRef : bodyRef).current?.focus();
      return;
    }
    setSaving(true);
    setError(null);
    try {
      const subjectValue = channel?.requiresSubject ? subject.trim() : null;
      if (isNew) {
        const created = await api.post<TemplateDetail>('/admin/notification-templates', { name: String(values.name).trim(), event: values.event, channel: values.channel, language: values.language, recipients: values.recipients, subject: subjectValue, body });
        toast.success(t('admin.templates.created'));
        navigate(`/admin/notification-templates/${created.id}`, { replace: true });
      } else {
        const updated = await api.put<TemplateDetail>(`/admin/notification-templates/${id}`, { name: String(values.name).trim(), recipients: values.recipients, subject: subjectValue, body, changeNote: changeNote.trim() || null });
        queryClient.setQueryData(['template', id], updated);
        toast.success(t('admin.templates.saved', { version: updated.version }));
      }
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/notification-templates'] });
    } catch (err) {
      const fe = mapFieldErrors(err);
      form.setErrors(fe);
      setTextErrors({ subject: fe.subject, body: fe.body });
      setError(describeError(err, t));
    } finally {
      setSaving(false);
    }
  };

  const runAction = async (action: 'activate' | 'deactivate' | 'duplicate' | 'test' | 'restore', version?: number) => {
    setBusyAction(action);
    try {
      if (action === 'test') {
        const r = await api.post<{ sentTo: string; channel: string }>(`/admin/notification-templates/${id}/test`);
        toast.success(t('admin.templates.testSent', { channel: r.channel, to: r.sentTo }));
      } else if (action === 'duplicate') {
        const copy = await api.post<TemplateDetail>(`/admin/notification-templates/${id}/duplicate`);
        toast.success(t('admin.templates.duplicated'));
        navigate(`/admin/notification-templates/${copy.id}`);
      } else {
        const path = action === 'restore' ? `restore/${version}` : action;
        const updated = await api.post<TemplateDetail>(`/admin/notification-templates/${id}/${path}`);
        loadedVersion.current = null;
        queryClient.setQueryData(['template', id], updated);
        toast.success(action === 'activate' ? t('admin.templates.activated') : action === 'deactivate' ? t('admin.templates.deactivated') : t('admin.templates.restored', { version }));
      }
      void queryClient.invalidateQueries({ queryKey: ['listing', '/admin/notification-templates'] });
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setBusyAction(null);
      setRestoreVersion(null);
    }
  };

  if (catalog.isPending || (!isNew && template.isPending)) return <LoadingState variant="detail" rows={3} />;
  if (catalog.isError) return <ErrorState message={describeError(catalog.error, t)} onRetry={() => void catalog.refetch()} />;
  if (!isNew && template.isError) return <ErrorState message={describeError(template.error, t)} onRetry={() => void template.refetch()} />;
  const d = template.data;

  return (
    <>
      <PageHeader
        title={isNew ? t('admin.templates.newTitle') : d?.name ?? ''}
        breadcrumbs={[{ label: t('admin.templates.title'), to: listPath }, { label: isNew ? t('admin.templates.newTitle') : d?.name ?? '' }]}
        meta={d && <><Badge tone={d.isActive ? 'success' : 'neutral'}>{d.isActive ? t('common.active') : t('common.inactive')}</Badge><Badge>{t('common.version', { version: d.version })}</Badge></>}
        actions={
          d && (
            <>
              {d.isActive ? (
                <Button variant="secondary" icon={<PowerOff size={18} aria-hidden="true" />} loading={busyAction === 'deactivate'} onClick={() => void runAction('deactivate')}>{t('actions.deactivate')}</Button>
              ) : (
                <Button variant="success" icon={<Power size={18} aria-hidden="true" />} loading={busyAction === 'activate'} disabled={preview.data ? !preview.data.validation.isValid : false} onClick={() => void runAction('activate')}>{t('actions.activate')}</Button>
              )}
              <Button variant="secondary" icon={<Copy size={18} aria-hidden="true" />} loading={busyAction === 'duplicate'} onClick={() => void runAction('duplicate')}>{t('actions.duplicate')}</Button>
              <Button variant="secondary" icon={<Send size={18} aria-hidden="true" />} loading={busyAction === 'test'} onClick={() => void runAction('test')}>{t('actions.sendTest')}</Button>
            </>
          )
        }
      />
      <div className="template-editor">
        <form className="stack-lg" noValidate onSubmit={(e) => void save(e)}>
          {error && <Alert tone="danger" role="alert">{error}</Alert>}
          {!isNew && <Alert tone="info">{t('admin.templates.fixedAfterCreate')}</Alert>}
          <Card>
            <FormBuilder fields={metaFields} values={values} onChange={form.setValue} errors={form.errors} scope={{}} idPrefix="tpl-" disabled={saving} />
          </Card>
          <Card>
            <div className="stack">
              {channel?.requiresSubject && (
                <FormField id="tpl-subject" label={t('admin.templates.fields.subject')} required error={textErrors.subject}>
                  {(aria) => <TextInput {...aria} ref={subjectRef} value={subject} maxLength={300} onFocus={() => (lastTarget.current = 'subject')} onChange={(e) => setSubject(e.target.value)} disabled={saving} />}
                </FormField>
              )}
              <FormField id="tpl-body" label={t('admin.templates.fields.body')} required error={textErrors.body} footer={<CharacterCounter value={body} />}>
                {(aria) => <TextArea {...aria} ref={bodyRef} rows={12} value={body} maxLength={10000} onFocus={() => (lastTarget.current = 'body')} onChange={(e) => setBody(e.target.value)} disabled={saving} />}
              </FormField>
              {!isNew && (
                <FormField id="tpl-note" label={t('admin.templates.fields.changeNote')}>
                  {(aria) => <TextInput {...aria} value={changeNote} maxLength={300} onChange={(e) => setChangeNote(e.target.value)} disabled={saving} />}
                </FormField>
              )}
              <Button type="submit" variant="primary" icon={<Save size={18} aria-hidden="true" />} loading={saving} style={{ alignSelf: 'flex-start' }}>{t('actions.save')}</Button>
            </div>
          </Card>
          <Card title={t('admin.templates.preview')}>
            <div className="stack">
              <p className="text-small text-muted">{t('admin.templates.previewHelp')}</p>
              {!body.trim() ? (
                <p className="text-muted">{t('admin.templates.previewEmpty')}</p>
              ) : preview.isPending || !preview.data ? (
                preview.isError ? <Alert tone="danger">{describeError(preview.error, t)}</Alert> : <LoadingState rows={2} />
              ) : (
                <div className="stack" aria-live="polite">
                  <div className="cluster text-small text-muted">
                    <span>{t('admin.templates.characters', { count: preview.data.characterCount })}</span>
                    {preview.data.smsSegments !== null && <span>· {t('admin.templates.segments', { count: preview.data.smsSegments, encoding: preview.data.encoding ?? '' })}</span>}
                  </div>
                  {preview.data.validation.isValid ? (
                    <Alert tone="success">{t('admin.templates.noIssues')}</Alert>
                  ) : (
                    <Alert tone="danger" title={t('admin.templates.issues')}>
                      <ul>
                        {preview.data.validation.issues.map((i, idx) => (
                          <li key={idx}>{i.message}</li>
                        ))}
                      </ul>
                    </Alert>
                  )}
                  {preview.data.subject && <p><strong>{t('admin.templates.fields.subject')}:</strong> {preview.data.subject}</p>}
                  {preview.data.html ? (
                    <iframe title={t('admin.templates.preview')} className="preview-frame" sandbox="" srcDoc={preview.data.html} />
                  ) : (
                    <div className="sms-preview">{preview.data.body}</div>
                  )}
                </div>
              )}
            </div>
          </Card>
        </form>

        <aside className="stack-lg">
          <Card title={t('admin.templates.placeholders')}>
            <div className="stack">
              <p className="text-small text-muted">{t('admin.templates.placeholdersHelp')}</p>
              {!placeholders.length ? (
                <p className="text-muted text-small">{t('admin.templates.noPlaceholders')}</p>
              ) : (
                groups.map((group) => (
                  <div key={group} className="stack-sm">
                    <strong className="text-small">{group}</strong>
                    <div className="placeholder-list">
                      {placeholders
                        .filter((p) => p.group === group)
                        .map((p) => (
                          <Button key={p.key} size="sm" variant="secondary" onClick={() => insertPlaceholder(p.key)} aria-label={t('admin.templates.insert', { name: p.label })} title={`${p.label} — ${p.sample}`}>
                            {`{${p.key}}`}
                          </Button>
                        ))}
                    </div>
                  </div>
                ))
              )}
              {!!event?.mandatoryPlaceholders.length && <p className="text-small">{t('admin.templates.mandatory', { list: event.mandatoryPlaceholders.map((m) => `{${m}}`).join(', ') })}</p>}
            </div>
          </Card>
          {d && d.versions.length > 0 && (
            <Card title={t('admin.templates.versions')}>
              <ol className="stack" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                {[...d.versions].sort((a, b) => b.version - a.version).map((ver) => (
                  <li key={ver.version} className="spread">
                    <span className="stack-sm" style={{ gap: 0 }}>
                      <strong>{t('common.version', { version: ver.version })}{ver.version === d.version ? ` · ${t('admin.templates.currentVersion')}` : ''}</strong>
                      <span className="text-xs text-muted">{ver.modifiedBy} · {fmt.dateTime(ver.modifiedAt)}</span>
                      {ver.changeNote && <span className="text-xs">{ver.changeNote}</span>}
                    </span>
                    {ver.version !== d.version && (
                      <Button size="sm" variant="ghost" icon={<RotateCcw size={16} aria-hidden="true" />} onClick={() => setRestoreVersion(ver.version)}>{t('actions.restore')}</Button>
                    )}
                  </li>
                ))}
              </ol>
            </Card>
          )}
        </aside>
      </div>
      <ConfirmationDialog
        open={restoreVersion !== null}
        title={t('actions.restore')}
        message={t('admin.templates.restoreConfirm', { version: restoreVersion })}
        busy={busyAction === 'restore'}
        onConfirm={() => void runAction('restore', restoreVersion ?? undefined)}
        onCancel={() => setRestoreVersion(null)}
      />
    </>
  );
}
