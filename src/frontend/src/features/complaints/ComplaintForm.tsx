import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { ChevronLeft, ChevronRight, Pencil, Send } from 'lucide-react';
import { ensureCitizenToken } from '../public-portal/citizen/citizenSession';
import { api, newIdempotencyKey } from '../../core/api/client';
import { uploadWithProgress } from '../../core/api/transfer';
import type { ComplaintFormDefinition, ComplaintSubmission, ComplaintSubmissionResult, Confidentiality, EvidenceItem, Option } from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useLocale } from '../../core/localization/LocaleProvider';
import { useFormatters } from '../../core/localization/format';
import { useOnlineStatus } from '../../core/offline/useOnlineStatus';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { FormField } from '../../design-system/components/forms/FormField';
import { Checkbox, ChoiceCards } from '../../design-system/components/forms/controls';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import { ErrorSummary, type SummaryError } from '../../shared/components/forms/ErrorSummary';
import { FileUploader, type UploadItem } from '../../shared/components/FileUploader';
import { focusFirstError, useFormState, type FieldErrors } from '../../shared/hooks/useFormState';
import { collectSubmittableValues, isFieldVisible, type UiFieldDefinition } from '../../shared/validation/engine';
import { uploadSequentially } from '../../shared/utilities/uploads';

export interface ComplaintFormResult {
  result: ComplaintSubmissionResult;
  uploads: UploadItem[];
}

type Step = 'category' | 'details' | 'about' | 'attachments' | 'review';
const STEPS: Step[] = ['category', 'details', 'about', 'attachments', 'review'];

const ID = 'cf-';
const DYN_ID = 'cf-fields-';

/**
 * Complaint submission wizard shared by the public portal and assisted (staff) registration.
 * Every categorical value comes from the tenant's form definition or lookups (spec §5.1); category
 * fields are rendered by the shared FormBuilder; attachments are uploaded after submission.
 */
export function ComplaintForm({ mode, onSubmitted }: { mode: 'public' | 'staff'; onSubmitted: (result: ComplaintFormResult) => void }) {
  const { t } = useTranslation();
  const { languages } = useLocale();
  const fmt = useFormatters();
  const online = useOnlineStatus();
  const formQuery = useQuery({
    queryKey: ['complaint-form', mode],
    queryFn: () => api.get<ComplaintFormDefinition>(mode === 'public' ? '/public/complaint-form' : '/complaints/form', undefined, { auth: mode === 'staff' }),
    staleTime: 5 * 60_000,
  });

  const main = useFormState<Record<string, unknown>>({ confidentiality: 'public', declaration: false });
  const dyn = useFormState<Record<string, unknown>>({});
  const [files, setFiles] = useState<UploadItem[]>([]);
  const [filesError, setFilesError] = useState<string | null>(null);
  const [stepIndex, setStepIndex] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [phase, setPhase] = useState<'idle' | 'submitting' | 'uploading'>('idle');
  const [formError, setFormError] = useState<string | null>(null);
  const [summary, setSummary] = useState<SummaryError[]>([]);
  const idempotencyKey = useMemo(() => newIdempotencyKey(), []);

  const def = formQuery.data;
  const step = STEPS[stepIndex];
  const v = main.values;
  const category = def?.categories.find((c) => c.value === v.category);
  const anonymous = v.confidentiality === 'anonymous';

  const scope = useMemo(
    () => ({ fields: dyn.values, subcategory: v.subcategory ?? null, category: v.category ?? null, complaintType: v.complaintType ?? null, confidentiality: v.confidentiality }),
    [dyn.values, v.subcategory, v.category, v.complaintType, v.confidentiality],
  );

  const categoryDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def) return [];
    const cats: Option[] = def.categories.filter((c) => c.parent === v.complaintType).map((c) => ({ value: c.value, label: c.label, description: c.description }));
    return [
      { key: 'category', type: 'select', label: t('portal.category'), required: true, staticOptions: cats, help: category?.description ?? null },
      ...(category?.subcategories.length ? [{ key: 'subcategory', type: 'select' as const, label: t('portal.subcategory'), required: true, staticOptions: category.subcategories }] : []),
    ];
  }, [def, v.complaintType, category, t]);

  const detailDefs = useMemo<UiFieldDefinition[]>(
    () =>
      def
        ? [
            { key: 'subject', type: 'text', label: t('portal.subject'), help: t('portal.subjectHelp'), required: true, minLength: def.subject.minLength, maxLength: def.subject.maxLength },
            { key: 'description', type: 'textarea', label: t('portal.description'), help: t('portal.descriptionHelp'), required: true, minLength: def.description.minLength, maxLength: def.description.maxLength },
          ]
        : [],
    [def, t],
  );

  const dynamicDefs = useMemo<UiFieldDefinition[]>(() => (def ? [...def.commonFields, ...(category?.fields ?? [])] : []), [def, category]);

  const aboutDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def) return [];
    const defsList: UiFieldDefinition[] = [];
    if (mode === 'staff' && def.intakeChannels?.length) {
      defsList.push({ key: 'intakeChannel', type: 'select', label: t('complaints.intakeChannel'), required: true, staticOptions: def.intakeChannels });
    }
    if (!anonymous) {
      defsList.push(
        { key: 'fullName', type: 'text', label: t('portal.fullName'), required: true, minLength: 2, maxLength: 150, autoComplete: 'name' },
        { key: 'phone', type: 'phone', label: t('portal.phone'), required: false, maxLength: 20 },
        { key: 'email', type: 'email', label: t('portal.email'), required: false, maxLength: 200 },
        { key: 'preferredLanguage', type: 'select', label: t('portal.preferredLanguage'), required: false, staticOptions: languages.map((l) => ({ value: l.code, label: l.nativeName })) },
      );
    }
    return defsList;
  }, [def, mode, anonymous, languages, t]);

  const confidentialityOptions = useMemo<Option[]>(
    () => (def?.confidentialityOptions ?? []).map((o) => ({ ...o, description: o.description ?? t(`portal.confidentialityDescriptions.${o.value}`, { defaultValue: '' }) })),
    [def, t],
  );

  if (formQuery.isPending) return <LoadingState variant="detail" rows={3} />;
  if (formQuery.isError || !def) return <ErrorState message={describeError(formQuery.error, t)} onRetry={() => void formQuery.refetch()} />;

  const labelFor = (key: string): string =>
    [...categoryDefs, ...detailDefs, ...aboutDefs, ...dynamicDefs].find((d) => d.key === key)?.label ?? (key === 'complaintType' ? t('portal.complaintType') : key === 'confidentiality' ? t('portal.confidentiality') : key);

  const buildSummary = (mainErrors: FieldErrors, dynErrors: FieldErrors = {}, extra: SummaryError[] = []) => {
    const list: SummaryError[] = [
      ...Object.entries(mainErrors).filter(([, m]) => m).map(([key, message]) => ({ key, label: labelFor(key), message: message as string })),
      ...Object.entries(dynErrors).filter(([, m]) => m).map(([key, message]) => ({ key: `fields-${key}`, label: labelFor(key), message: message as string })),
      ...extra,
    ];
    setSummary(list);
    return list;
  };

  const validateStep = (s: Step): boolean => {
    setFormError(null);
    if (s === 'category') {
      const extra: FieldErrors = v.complaintType ? {} : { complaintType: t('validation.requiredSelect') };
      const errs = main.validate(categoryDefs, scope, extra);
      const list = buildSummary(errs);
      if (list.length) focusFirstError(errs, ID, ['complaintType', 'category', 'subcategory']);
      return !list.length;
    }
    if (s === 'details') {
      const errs = main.validate(detailDefs, scope);
      const dynErrs = dyn.validate(dynamicDefs, scope);
      const list = buildSummary(errs, dynErrs);
      if (Object.values(errs).some(Boolean)) focusFirstError(errs, ID, detailDefs.map((d) => d.key));
      else if (list.length) focusFirstError(dynErrs, DYN_ID, dynamicDefs.map((d) => d.key));
      return !list.length;
    }
    if (s === 'about') {
      const extra: FieldErrors = {};
      if (!v.confidentiality) extra.confidentiality = t('validation.requiredSelect');
      if (mode === 'public' && !anonymous && !String(v.phone ?? '').trim() && !String(v.email ?? '').trim()) extra.phone = t('portal.contactRequired');
      const errs = main.validate(aboutDefs, scope, extra);
      const list = buildSummary(errs);
      if (list.length) focusFirstError(errs, ID, ['confidentiality', 'intakeChannel', 'fullName', 'phone', 'email']);
      return !list.length;
    }
    if (s === 'attachments') {
      const missing = (category?.requiredAttachments ?? []).filter((req) => !files.some((f) => f.evidenceType === req.value));
      const untyped = files.some((f) => !f.evidenceType);
      const messages: string[] = [];
      if (untyped) messages.push(`${t('evidence.type')}: ${t('validation.requiredSelect')}`);
      if (missing.length) messages.push(`${t('portal.requiredAttachments')}: ${missing.map((m) => m.label).join(', ')}`);
      setFilesError(messages.length ? messages.join(' ') : null);
      const list = buildSummary({}, {}, messages.map((m, i) => ({ key: `attachments-${i}`, label: t('portal.steps.attachments'), message: m })));
      return !list.length;
    }
    return true;
  };

  const goNext = () => {
    if (!validateStep(step)) return;
    setSummary([]);
    setStepIndex((i) => Math.min(STEPS.length - 1, i + 1));
    window.scrollTo({ top: 0, behavior: 'smooth' });
    window.setTimeout(() => document.getElementById('cf-step-heading')?.focus(), 50);
  };

  const goTo = (target: number) => {
    setSummary([]);
    setStepIndex(target);
    window.setTimeout(() => document.getElementById('cf-step-heading')?.focus(), 50);
  };

  const submit = async () => {
    if (submitting) return;
    for (let i = 0; i < STEPS.length - 1; i++) {
      if (!validateStep(STEPS[i])) {
        setStepIndex(i);
        return;
      }
    }
    if (!v.declaration) {
      main.setErrors({ declaration: t('validation.declarationRequired') });
      return;
    }
    if (!online) {
      setFormError(t('errors.offline'));
      return;
    }
    setSubmitting(true);
    setPhase('submitting');
    setFormError(null);
    const payload: ComplaintSubmission = {
      complaintType: String(v.complaintType),
      category: String(v.category),
      subcategory: (v.subcategory as string) || null,
      confidentiality: v.confidentiality as Confidentiality,
      subject: String(v.subject ?? '').trim(),
      description: String(v.description ?? '').trim(),
      fields: collectSubmittableValues(dynamicDefs, dyn.values, scope),
      complainant: anonymous
        ? null
        : {
            fullName: String(v.fullName ?? '').trim(),
            phone: String(v.phone ?? '').trim() || null,
            email: String(v.email ?? '').trim() || null,
            preferredLanguage: (v.preferredLanguage as string) || null,
          },
      intakeChannel: mode === 'staff' ? ((v.intakeChannel as string) || null) : undefined,
    };
    try {
      // A signed-in citizen's submission is linked to their account (the public endpoint reads the citizen token).
      const citizenToken = mode === 'public' ? await ensureCitizenToken().catch(() => null) : null;
      const result = await api.post<ComplaintSubmissionResult>(mode === 'public' ? '/public/complaints' : '/complaints', payload,
        { idempotencyKey, auth: mode === 'staff', headers: citizenToken ? { Authorization: `Bearer ${citizenToken}` } : undefined });
      let finalItems = files;
      if (files.length) {
        setPhase('uploading');
        await uploadSequentially(
          files,
          (updater) =>
            setFiles((prev) => {
              const next = updater(prev);
              finalItems = next;
              return next;
            }),
          (item, onProgress) => {
            const fd = new FormData();
            fd.append('file', item.file);
            fd.append('evidenceType', item.evidenceType ?? '');
            if (item.description) fd.append('description', item.description);
            return mode === 'public'
              ? uploadWithProgress<EvidenceItem>(`/public/complaints/${encodeURIComponent(result.referenceNumber)}/attachments`, fd, { headers: result.uploadToken ? { 'X-Upload-Token': result.uploadToken } : {}, onProgress, auth: false })
              : uploadWithProgress<EvidenceItem>(`/complaints/${result.id}/evidence`, fd, { onProgress });
          },
          (err) => describeError(err, t),
        );
      }
      onSubmitted({ result, uploads: finalItems });
    } catch (err) {
      const fieldErrors = mapFieldErrors(err);
      const mainErrs: FieldErrors = {};
      const dynErrs: FieldErrors = {};
      for (const [key, message] of Object.entries(fieldErrors)) {
        if (key.startsWith('fields.')) dynErrs[key.slice(7)] = message;
        else if (key.startsWith('complainant.')) mainErrs[key.slice(12)] = message;
        else mainErrs[key] = message;
      }
      main.setErrors(mainErrs);
      dyn.setErrors(dynErrs);
      buildSummary(mainErrs, dynErrs);
      setFormError(describeError(err, t));
    } finally {
      setSubmitting(false);
      setPhase('idle');
    }
  };

  const typeLabel = def.complaintTypes.find((o) => o.value === v.complaintType)?.label;
  const subLabel = category?.subcategories.find((s) => s.value === v.subcategory)?.label;
  const confLabel = confidentialityOptions.find((o) => o.value === v.confidentiality)?.label;
  const visibleDynamic = dynamicDefs.filter((d) => isFieldVisible(d, scope) && dyn.values[d.key] !== undefined && dyn.values[d.key] !== null && dyn.values[d.key] !== '');

  const displayValue = (d: UiFieldDefinition, value: unknown): string => {
    if (d.type === 'checkbox') return value ? t('common.yes') : t('common.no');
    if (d.type === 'date') return fmt.date(String(value));
    if (Array.isArray(value)) return value.join(', ');
    return String(value);
  };

  return (
    <div className="stack-lg">
      <ol className="stepper" aria-label={t('portal.stepOf', { current: stepIndex + 1, total: STEPS.length })}>
        {STEPS.map((s, i) => (
          <li key={s} className={`stepper__item${i < stepIndex ? ' stepper__item--done' : ''}${i === stepIndex ? ' stepper__item--current' : ''}`} aria-current={i === stepIndex ? 'step' : undefined}>
            {t(`portal.steps.${s}`)}
          </li>
        ))}
      </ol>

      <Card>
        <div className="stack-lg">
          <div className="stack-sm">
            <span className="text-small text-muted">{t('portal.stepOf', { current: stepIndex + 1, total: STEPS.length })}</span>
            <h2 id="cf-step-heading" tabIndex={-1}>{t(`portal.steps.${step}`)}</h2>
          </div>

          {formError && <Alert tone="danger" role="alert">{formError}</Alert>}
          <ErrorSummary errors={summary} idPrefix={ID} />

          {step === 'category' && (
            <div className="stack">
              <FormField id={`${ID}complaintType`} label={t('portal.complaintType')} required group error={main.errors.complaintType}>
                {() => (
                  <ChoiceCards
                    name="complaintType"
                    options={def.complaintTypes}
                    value={v.complaintType as string | null}
                    onChange={(value) => {
                      main.setValue('complaintType', value);
                      main.setValue('category', null);
                      main.setValue('subcategory', null);
                      dyn.reset({});
                    }}
                  />
                )}
              </FormField>
              {!!v.complaintType && (
                <FormBuilder
                  fields={categoryDefs}
                  values={v}
                  onChange={(key, value) => {
                    main.setValue(key, value);
                    if (key === 'category') {
                      main.setValue('subcategory', null);
                      dyn.reset({});
                    }
                  }}
                  errors={main.errors}
                  scope={scope}
                  idPrefix={ID}
                />
              )}
            </div>
          )}

          {step === 'details' && (
            <div className="stack">
              <FormBuilder fields={detailDefs} values={v} onChange={main.setValue} errors={main.errors} scope={scope} idPrefix={ID} />
              {dynamicDefs.length > 0 && (
                <FormBuilder fields={dynamicDefs} values={dyn.values} onChange={dyn.setValue} errors={dyn.errors} scope={scope} idPrefix={DYN_ID} lookupScope={mode === 'public' ? 'public' : 'staff'} onOptions={dyn.registerOptions} />
              )}
            </div>
          )}

          {step === 'about' && (
            <div className="stack">
              <FormField id={`${ID}confidentiality`} label={t('portal.confidentiality')} required group error={main.errors.confidentiality}>
                {() => <ChoiceCards name="confidentiality" options={confidentialityOptions} value={v.confidentiality as string} onChange={(value) => main.setValue('confidentiality', value)} />}
              </FormField>
              {anonymous && <Alert tone="warning">{t('portal.anonymousNotice')}</Alert>}
              {!anonymous && mode === 'public' && <p className="text-muted text-small">{t('portal.contactHelp')}</p>}
              <FormBuilder fields={aboutDefs} values={v} onChange={main.setValue} errors={main.errors} scope={scope} idPrefix={ID} />
            </div>
          )}

          {step === 'attachments' && (
            <div className="stack">
              <p className="text-muted">{t('portal.attachmentsIntro')}</p>
              {!!category?.requiredAttachments.length && (
                <Alert tone="info" title={t('portal.requiredAttachments')}>
                  <ul>
                    {category.requiredAttachments.map((r) => (
                      <li key={r.value}>{r.label}</li>
                    ))}
                  </ul>
                </Alert>
              )}
              <FileUploader items={files} onItemsChange={(items) => { setFiles(items); setFilesError(null); }} policy={def.upload} evidenceTypes={def.evidenceTypes} showDescription error={filesError} />
            </div>
          )}

          {step === 'review' && (
            <div className="stack-lg">
              <p className="text-muted">{t('portal.reviewIntro')}</p>
              <ReviewSection title={t('portal.steps.category')} onEdit={() => goTo(0)}>
                <KeyValueList
                  items={[
                    { key: 'type', term: t('portal.complaintType'), value: typeLabel },
                    { key: 'category', term: t('portal.category'), value: category?.label },
                    { key: 'sub', term: t('portal.subcategory'), value: subLabel, hidden: !subLabel },
                  ]}
                />
              </ReviewSection>
              <ReviewSection title={t('portal.steps.details')} onEdit={() => goTo(1)}>
                <div className="stack">
                  <KeyValueList items={[{ key: 'subject', term: t('portal.subject'), value: String(v.subject ?? '') }]} />
                  <div className="stack-sm">
                    <span className="kv__term">{t('portal.description')}</span>
                    <p className="preline">{String(v.description ?? '')}</p>
                  </div>
                  {visibleDynamic.length > 0 && <KeyValueList items={visibleDynamic.map((d) => ({ key: d.key, term: d.label, value: <DynamicValue def={d} value={dyn.values[d.key]} parent={d.options?.dependsOn ? (dyn.values[d.options.dependsOn] as string | null) ?? null : null} fallback={displayValue(d, dyn.values[d.key])} /> }))} />}
                </div>
              </ReviewSection>
              <ReviewSection title={t('portal.steps.about')} onEdit={() => goTo(2)}>
                <KeyValueList
                  items={[
                    { key: 'conf', term: t('portal.confidentiality'), value: confLabel },
                    { key: 'channel', term: t('complaints.intakeChannel'), value: def.intakeChannels?.find((c) => c.value === v.intakeChannel)?.label, hidden: mode !== 'staff' },
                    { key: 'name', term: t('portal.fullName'), value: String(v.fullName ?? ''), hidden: anonymous },
                    { key: 'phone', term: t('portal.phone'), value: String(v.phone ?? ''), hidden: anonymous },
                    { key: 'email', term: t('portal.email'), value: String(v.email ?? ''), hidden: anonymous },
                  ]}
                />
              </ReviewSection>
              <ReviewSection title={t('portal.steps.attachments')} onEdit={() => goTo(3)}>
                {files.length ? (
                  <ul>
                    {files.map((f) => (
                      <li key={f.id}>
                        {f.file.name} — {def.evidenceTypes.find((e) => e.value === f.evidenceType)?.label}
                      </li>
                    ))}
                  </ul>
                ) : (
                  <p className="text-muted">{t('portal.noAttachments')}</p>
                )}
              </ReviewSection>
              <div className="stack-sm">
                <Checkbox
                  id={`${ID}declaration`}
                  label={t('portal.declaration')}
                  checked={v.declaration === true}
                  onChange={(c) => main.setValue('declaration', c)}
                  aria-invalid={main.errors.declaration ? true : undefined}
                  aria-describedby={main.errors.declaration ? `${ID}declaration-error` : `${ID}declaration-hint`}
                />
                {main.errors.declaration ? (
                  <span id={`${ID}declaration-error`} className="field__error">{main.errors.declaration}</span>
                ) : (
                  !v.declaration && <span id={`${ID}declaration-hint`} className="field__help">{t('portal.submitHint')}</span>
                )}
              </div>
            </div>
          )}

          <div className="spread">
            {stepIndex > 0 ? (
              <Button variant="secondary" icon={<ChevronLeft size={18} className="flip-rtl" aria-hidden="true" />} onClick={() => goTo(stepIndex - 1)} disabled={submitting}>
                {t('actions.back')}
              </Button>
            ) : (
              <span />
            )}
            {step !== 'review' ? (
              <Button variant="primary" onClick={goNext}>
                {t('actions.next')}
                <ChevronRight size={18} className="flip-rtl" aria-hidden="true" />
              </Button>
            ) : (
              <Button variant="primary" icon={<Send size={18} aria-hidden="true" />} onClick={() => void submit()} loading={submitting} disabled={!v.declaration || submitting}>
                {phase === 'uploading' ? t('portal.uploadingFiles') : phase === 'submitting' ? t('portal.submitting') : t('portal.submit')}
              </Button>
            )}
          </div>
        </div>
      </Card>
    </div>
  );
}

function ReviewSection({ title, onEdit, children }: { title: string; onEdit: () => void; children: React.ReactNode }) {
  const { t } = useTranslation();
  return (
    <section className="stack-sm" style={{ borderBlockEnd: '1px solid var(--color-border)', paddingBlockEnd: 'var(--space-4)' }}>
      <div className="spread">
        <h3>{title}</h3>
        <Button variant="link" size="sm" icon={<Pencil size={14} aria-hidden="true" />} onClick={onEdit} aria-label={`${t('actions.edit')}: ${title}`}>
          {t('actions.edit')}
        </Button>
      </div>
      {children}
    </section>
  );
}

/** Shows the human-readable label of a categorical answer (looked up from the cached option list). */
function DynamicValue({ def, value, parent, fallback }: { def: UiFieldDefinition; value: unknown; parent: string | null; fallback: string }) {
  const list = def.options?.list;
  const role = def.options?.role ?? null;
  const { data } = useQuery<{ items: Option[] }>({ queryKey: ['lookup', 'public', list, parent, role, ''], enabled: false });
  const { data: staffData } = useQuery<{ items: Option[] }>({ queryKey: ['lookup', 'staff', list, parent, role, ''], enabled: false });
  if ((def.type === 'select' || def.type === 'radio') && list) {
    const items = [...(data?.items ?? []), ...(staffData?.items ?? [])];
    return <>{items.find((o) => o.value === value)?.label ?? fallback}</>;
  }
  return <>{fallback}</>;
}
