import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { ChevronLeft, ChevronRight, Pencil, Save, Send } from 'lucide-react';
import { ensureCitizenToken } from '../public-portal/citizen/citizenSession';
import { api, newIdempotencyKey } from '../../core/api/client';
import type {
  ComplaintFormDefinition, ComplaintSubmission, ComplaintSubmissionResult, ComplaintTypeDefinition, Confidentiality, DraftContent,
  DraftSaveResult, EscalationPrefill, FieldGroup, Option,
} from '../../core/api/contracts';
import { describeError, mapFieldErrors } from '../../core/error-handling/errors';
import { useLocale } from '../../core/localization/LocaleProvider';
import { useFormatters } from '../../core/localization/format';
import { useTenant } from '../../core/configuration/TenantProvider';
import { useToast } from '../../core/notifications/ToastProvider';
import { useOnlineStatus } from '../../core/offline/useOnlineStatus';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { Dialog } from '../../design-system/components/Dialog';
import { FormField } from '../../design-system/components/forms/FormField';
import { Checkbox, ChoiceCards, TextInput } from '../../design-system/components/forms/controls';
import { KeyValueList } from '../../design-system/components/KeyValue';
import { ErrorState, LoadingState } from '../../design-system/patterns/States';
import { FormBuilder } from '../../shared/components/forms/FormBuilder';
import { ErrorSummary, type SummaryError } from '../../shared/components/forms/ErrorSummary';
import { FileUploader, type UploadItem } from '../../shared/components/FileUploader';
import { focusFirstError, useFormState, type FieldErrors } from '../../shared/hooks/useFormState';
import { collectSubmittableValues, isFieldVisible, type UiFieldDefinition } from '../../shared/validation/engine';
import { FileSlot } from './form/FileSlot';
import { Instructions } from './form/Instructions';
import { stageFile, type StagedFile } from './form/staging';

export interface ComplaintFormResult {
  result: ComplaintSubmissionResult;
  uploads: UploadItem[];
}

export interface EscalationContext { referenceNumber: string; trackingCode: string }
export interface DraftReference { draftNumber: string; resumeCode: string }

type Step = 'service' | 'instructions' | 'category' | 'about' | 'details' | 'attachments' | 'review';
type FormStep = 'about' | 'details' | 'attachments';

/** General documents: chosen in the uploader, staged before submission (token). */
type GenericItem = UploadItem & { token?: string };

/** What a saved draft holds. The server stores it as opaque JSON; the escalation's tracking code is never saved. */
export interface DraftData {
  version: 1;
  step: Step;
  main: Record<string, unknown>;
  dyn: Record<string, unknown>;
  files: { token: string; fileName: string; sizeBytes: number; evidenceType: string | null; description: string }[];
  escalationReference: string | null;
}

const ID = 'cf-';
const DYN_ID = 'cf-fields-';
export const draftStorageKey = (tenant: string | null | undefined) => `gcmp.draft.${tenant ?? 'default'}`;

/**
 * Application wizard shared by the public portal and assisted (staff) registration. The steps follow the service
 * (complaint type) chosen: its instructions, the applicant profile, the case details and prior decisions, and the
 * documents, each in the groups the tenant configures. Files are uploaded as they are chosen and attached when the
 * application is submitted, so the server checks the required documents. Public applicants can save a draft and resume
 * it later, and a decided case can be taken to the next tier with its details and decision letter carried over.
 */
export function ComplaintForm({ mode, onSubmitted, escalation, draft }: {
  mode: 'public' | 'staff';
  onSubmitted: (result: ComplaintFormResult) => void;
  escalation?: EscalationContext | null;
  draft?: (DraftContent<DraftData> & { resumeCode: string }) | null;
}) {
  const { t } = useTranslation();
  const { languages } = useLocale();
  const { tenantId } = useTenant();
  const fmt = useFormatters();
  const toast = useToast();
  const online = useOnlineStatus();
  const formQuery = useQuery({
    queryKey: ['complaint-form', mode],
    queryFn: () => api.get<ComplaintFormDefinition>(mode === 'public' ? '/public/complaint-form' : '/complaints/form', undefined, { auth: mode === 'staff' }),
    staleTime: 5 * 60_000,
  });

  const main = useFormState<Record<string, unknown>>({ confidentiality: 'public', declaration: false, acknowledged: false });
  const dyn = useFormState<Record<string, unknown>>({});
  const [files, setFiles] = useState<GenericItem[]>([]);
  const filesRef = useRef<GenericItem[]>([]);
  filesRef.current = files;
  const [filesError, setFilesError] = useState<string | null>(null);
  const [step, setStep] = useState<Step>('service');
  const [submitting, setSubmitting] = useState(false);
  const [phase, setPhase] = useState<'idle' | 'uploading' | 'submitting'>('idle');
  const [busySlots, setBusySlots] = useState(0);
  const [formError, setFormError] = useState<string | null>(null);
  const [summary, setSummary] = useState<SummaryError[]>([]);
  const idempotencyKey = useMemo(() => newIdempotencyKey(), []);

  // Escalation: the next-tier application, pre-filled from the decided case.
  const [escalationRef, setEscalationRef] = useState<string | null>(escalation?.referenceNumber ?? draft?.data.escalationReference ?? null);
  const [escalationCode, setEscalationCode] = useState(escalation?.trackingCode ?? '');
  const [prefill, setPrefill] = useState<EscalationPrefill | null>(null);
  const [prefillError, setPrefillError] = useState<string | null>(null);

  // Drafts
  const [draftRef, setDraftRef] = useState<DraftReference | null>(draft ? { draftNumber: draft.draftNumber, resumeCode: draft.resumeCode } : null);
  const [draftDialog, setDraftDialog] = useState(false);
  const [draftSaved, setDraftSaved] = useState<DraftSaveResult | null>(null);
  const [draftContact, setDraftContact] = useState({ email: '', phone: '' });
  const [savingDraft, setSavingDraft] = useState(false);

  const def = formQuery.data;
  const v = main.values;
  const type: ComplaintTypeDefinition | undefined = def?.complaintTypes.find((x) => x.value === v.complaintType);
  const categoriesOfType = useMemo(() => (def && type ? def.categories.filter((c) => c.parent === type.value) : []), [def, type]);
  const category = def?.categories.find((c) => c.value === v.category);
  const anonymous = v.confidentiality === 'anonymous';
  const autoFilled = useMemo(() => new Set(prefill?.autoAttachedFields ?? []), [prefill]);

  const scope = useMemo(
    () => ({ fields: dyn.values, subcategory: v.subcategory ?? null, category: v.category ?? null, complaintType: v.complaintType ?? null, confidentiality: v.confidentiality }),
    [dyn.values, v.subcategory, v.category, v.complaintType, v.confidentiality],
  );

  // ---- loading an escalation or a draft ---------------------------------------------------------------------------
  const restored = useRef(false);
  useEffect(() => {
    if (!def || restored.current) return;
    restored.current = true;
    if (draft) {
      const d = draft.data;
      main.reset({ ...d.main });
      dyn.reset({ ...d.dyn });
      setFiles(d.files.map((f, i) => ({
        id: `draft-${i}-${f.token.slice(0, 6)}`, file: new File([], f.fileName), token: f.token, evidenceType: f.evidenceType,
        description: f.description, status: 'done', progress: 100,
      })));
      setStep(d.step);
      toast.success(t('apply.draftResumed', { number: draft.draftNumber }));
    }
    if (escalation) {
      api.post<EscalationPrefill>('/public/complaints/escalation', escalation, { auth: false })
        .then((p) => {
          setPrefill(p);
          setEscalationRef(p.parentReference);
          const target = def.complaintTypes.find((x) => x.value === p.target.code);
          const cats = def.categories.filter((c) => c.parent === p.target.code);
          main.setValues((prev) => ({
            ...prev, complaintType: p.target.code, category: cats.length === 1 ? cats[0].value : prev.category ?? null,
            confidentiality: target?.identityModes.includes(p.confidentiality) ? p.confidentiality : 'public',
            fullName: p.complainant?.fullName ?? prev.fullName, phone: p.complainant?.phone ?? prev.phone,
            email: p.complainant?.email ?? prev.email, preferredLanguage: p.complainant?.preferredLanguage ?? prev.preferredLanguage,
          }));
          dyn.setValues((prev) => ({ ...p.fields, ...prev }));
          setStep(target?.instructions ? 'instructions' : 'about');
        })
        .catch((err) => setPrefillError(describeError(err, t)));
    }
    // restoration runs once, when the form definition is available
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [def]);

  // A service with a single category (and no subcategories) needs no category step.
  useEffect(() => {
    if (categoriesOfType.length === 1 && v.category !== categoriesOfType[0].value) main.setValue('category', categoriesOfType[0].value);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [categoriesOfType]);

  // Identity modes offered by the service.
  const confidentialityOptions = useMemo<Option[]>(
    () => (def?.confidentialityOptions ?? [])
      .filter((o) => !type || type.identityModes.includes(o.value as Confidentiality))
      .map((o) => ({ ...o, description: o.description ?? t(`portal.confidentialityDescriptions.${o.value}`, { defaultValue: '' }) })),
    [def, type, t],
  );
  useEffect(() => {
    if (confidentialityOptions.length && !confidentialityOptions.some((o) => o.value === v.confidentiality)) main.setValue('confidentiality', confidentialityOptions[0].value);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [confidentialityOptions]);

  // ---- field definitions --------------------------------------------------------------------------------------------
  const groups: FieldGroup[] = def?.fieldGroups ?? [];
  const dynamicDefs = useMemo<UiFieldDefinition[]>(
    () => (def ? [...def.commonFields, ...(category?.fields ?? [])] : [])
      .map((d) => (d.type === 'file' && autoFilled.has(d.key) ? { ...d, required: false } : d)),
    [def, category, autoFilled],
  );
  const stepOf = (d: UiFieldDefinition): FormStep => {
    const g = d.group ? groups.find((x) => x.code === d.group) : undefined;
    if (g) return g.step;
    return d.type === 'file' ? 'attachments' : 'details';
  };
  const defsFor = (s: FormStep) => dynamicDefs.filter((d) => stepOf(d) === s);
  const visibleDefsFor = (s: FormStep) => defsFor(s).filter((d) => isFieldVisible(d, scope));

  const subjectMode = type?.subjectMode ?? 'required';
  const descriptionMode = type?.descriptionMode ?? 'required';
  const contactRule = type?.contactRule ?? 'phone-or-email';
  const detailDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def) return [];
    const list: UiFieldDefinition[] = [];
    if (subjectMode !== 'hidden') list.push({ key: 'subject', type: 'text', label: t('portal.subject'), help: t('portal.subjectHelp'), required: subjectMode === 'required', minLength: def.subject.minLength, maxLength: def.subject.maxLength });
    if (descriptionMode !== 'hidden') list.push({ key: 'description', type: 'textarea', label: t('portal.description'), help: t('portal.descriptionHelp'), required: descriptionMode === 'required', minLength: def.description.minLength, maxLength: def.description.maxLength });
    return list;
  }, [def, subjectMode, descriptionMode, t]);

  const categoryDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def) return [];
    const cats: Option[] = categoriesOfType.map((c) => ({ value: c.value, label: c.label, description: c.description }));
    return [
      ...(cats.length > 1 ? [{ key: 'category', type: 'select' as const, label: t('portal.category'), required: true, staticOptions: cats, help: category?.description ?? null }] : []),
      ...(category?.subcategories.length ? [{ key: 'subcategory', type: 'select' as const, label: t('portal.subcategory'), required: true, staticOptions: category.subcategories }] : []),
    ];
  }, [def, categoriesOfType, category, t]);

  const identityDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def) return [];
    const list: UiFieldDefinition[] = [];
    if (mode === 'staff' && def.intakeChannels?.length) list.push({ key: 'intakeChannel', type: 'select', label: t('complaints.intakeChannel'), required: true, staticOptions: def.intakeChannels });
    if (!anonymous) list.push({ key: 'fullName', type: 'text', label: type?.nameLabel ?? t('portal.fullName'), required: true, minLength: 2, maxLength: 200, autoComplete: 'name' });
    return list;
  }, [def, mode, anonymous, type, t]);

  const contactDefs = useMemo<UiFieldDefinition[]>(() => {
    if (!def || anonymous) return [];
    const staffMode = mode === 'staff';
    return [
      { key: 'phone', type: 'phone', label: t('portal.phone'), required: !staffMode && (contactRule === 'phone' || contactRule === 'phone-and-email'), maxLength: 20, autoComplete: 'tel' },
      { key: 'email', type: 'email', label: t('portal.email'), required: !staffMode && (contactRule === 'email' || contactRule === 'phone-and-email'), maxLength: 200, autoComplete: 'email' },
      { key: 'preferredLanguage', type: 'select', label: t('portal.preferredLanguage'), required: false, staticOptions: languages.map((l) => ({ value: l.code, label: l.nativeName })) },
    ];
  }, [def, anonymous, mode, contactRule, languages, t]);

  const needsCategoryStep = !!type && (categoriesOfType.length !== 1 || !!categoriesOfType[0]?.subcategories.length);
  const hasDetails = detailDefs.length > 0 || defsFor('details').length > 0;
  const hasAttachments = defsFor('attachments').length > 0 || type?.additionalEvidence !== false;
  const steps = useMemo<Step[]>(() => {
    const s: Step[] = [];
    if (!escalationRef) s.push('service');
    if (type?.instructions) s.push('instructions');
    if (!type || needsCategoryStep) s.push('category');
    s.push('about');
    if (hasDetails) s.push('details');
    if (hasAttachments) s.push('attachments');
    s.push('review');
    return s;
  }, [escalationRef, type, needsCategoryStep, hasDetails, hasAttachments]);
  const stepIndex = Math.max(0, steps.indexOf(step));
  const currentStep = steps[stepIndex];

  if (formQuery.isPending) return <LoadingState variant="detail" rows={3} />;
  if (formQuery.isError || !def) return <ErrorState message={describeError(formQuery.error, t)} onRetry={() => void formQuery.refetch()} />;

  const allLabelled = [...categoryDefs, ...detailDefs, ...identityDefs, ...contactDefs, ...dynamicDefs];
  const labelFor = (key: string): string =>
    allLabelled.find((d) => d.key === key)?.label
    ?? (key === 'complaintType' ? t('apply.serviceQuestion') : key === 'confidentiality' ? t('portal.confidentiality') : key === 'acknowledged' ? t('apply.steps.instructions') : key);

  const buildSummary = (mainErrors: FieldErrors, dynErrors: FieldErrors = {}, extra: SummaryError[] = []) => {
    const list: SummaryError[] = [
      ...Object.entries(mainErrors).filter(([, m]) => m).map(([key, message]) => ({ key, label: labelFor(key), message: message as string })),
      ...Object.entries(dynErrors).filter(([, m]) => m).map(([key, message]) => ({ key: `fields-${key}`, label: labelFor(key), message: message as string })),
      ...extra,
    ];
    setSummary(list);
    return list;
  };

  const presentEvidenceTypes = () => {
    const present = new Set<string>();
    for (const d of dynamicDefs.filter((x) => x.type === 'file' && isFieldVisible(x, scope))) {
      const value = dyn.values[d.key] as StagedFile[] | undefined;
      if ((value?.length || autoFilled.has(d.key)) && d.evidenceType) present.add(d.evidenceType);
    }
    for (const f of files) if (f.evidenceType) present.add(f.evidenceType);
    return present;
  };

  const validateStep = (s: Step): boolean => {
    setFormError(null);
    if (s === 'service') {
      const errs = main.validate([], scope, v.complaintType ? {} : { complaintType: t('validation.requiredSelect') });
      const list = buildSummary(errs);
      if (list.length) focusFirstError(errs, ID, ['complaintType']);
      return !list.length;
    }
    if (s === 'instructions') {
      const errs = main.validate([], scope, type?.acknowledgeInstructions && v.acknowledged !== true ? { acknowledged: t('apply.acknowledgeRequired') } : {});
      const list = buildSummary(errs);
      if (list.length) focusFirstError(errs, ID, ['acknowledged']);
      return !list.length;
    }
    if (s === 'category') {
      const extra: FieldErrors = v.complaintType ? {} : { complaintType: t('validation.requiredSelect') };
      const errs = main.validate(categoryDefs, scope, extra);
      const list = buildSummary(errs);
      if (list.length) focusFirstError(errs, ID, ['complaintType', 'category', 'subcategory']);
      return !list.length;
    }
    if (s === 'about') {
      const extra: FieldErrors = {};
      if (!v.confidentiality) extra.confidentiality = t('validation.requiredSelect');
      if (mode === 'public' && !anonymous && contactRule === 'phone-or-email' && !String(v.phone ?? '').trim() && !String(v.email ?? '').trim()) extra.phone = t('portal.contactRequired');
      const errs = main.validate([...identityDefs, ...contactDefs], scope, extra);
      const dynErrs = dyn.validate(defsFor('about'), scope);
      const list = buildSummary(errs, dynErrs);
      if (Object.values(errs).some(Boolean)) focusFirstError(errs, ID, ['confidentiality', 'intakeChannel', 'fullName', 'phone', 'email']);
      else if (list.length) focusFirstError(dynErrs, DYN_ID, defsFor('about').map((d) => d.key));
      return !list.length;
    }
    if (s === 'details') {
      const errs = main.validate(detailDefs, scope);
      const dynErrs = dyn.validate(defsFor('details'), scope);
      const list = buildSummary(errs, dynErrs);
      if (Object.values(errs).some(Boolean)) focusFirstError(errs, ID, detailDefs.map((d) => d.key));
      else if (list.length) focusFirstError(dynErrs, DYN_ID, defsFor('details').map((d) => d.key));
      return !list.length;
    }
    if (s === 'attachments') {
      const dynErrs = dyn.validate(defsFor('attachments'), scope);
      const present = presentEvidenceTypes();
      const missing = (category?.requiredAttachments ?? []).filter((req) => !present.has(req.value));
      const messages: string[] = [];
      if (files.some((f) => !f.evidenceType)) messages.push(`${t('evidence.type')}: ${t('validation.requiredSelect')}`);
      if (missing.length) messages.push(`${t('portal.requiredAttachments')}: ${missing.map((m) => m.label).join(', ')}`);
      if (busySlots > 0) messages.push(t('apply.fileSlot.stillUploading'));
      setFilesError(messages.length ? messages.join(' ') : null);
      const list = buildSummary({}, dynErrs, messages.map((m, i) => ({ key: `attachments-${i}`, label: t('portal.steps.attachments'), message: m })));
      if (Object.values(dynErrs).some(Boolean)) focusFirstError(dynErrs, DYN_ID, defsFor('attachments').map((d) => d.key));
      return !list.length;
    }
    return true;
  };

  const goTo = (target: Step) => {
    setSummary([]);
    setStep(target);
    window.scrollTo({ top: 0, behavior: 'smooth' });
    window.setTimeout(() => document.getElementById('cf-step-heading')?.focus(), 50);
  };
  const goNext = () => {
    if (!validateStep(currentStep)) return;
    goTo(steps[Math.min(steps.length - 1, stepIndex + 1)]);
  };

  /** Uploads general documents that are not staged yet; returns the staged list, or null when one failed. */
  const stageGeneric = async (): Promise<GenericItem[] | null> => {
    const patch = (id: string, p: Partial<GenericItem>) => setFiles((prev) => prev.map((i) => (i.id === id ? { ...i, ...p } : i)));
    const result: GenericItem[] = [];
    let failed = false;
    for (const item of filesRef.current) {
      if (item.token) { result.push(item); continue; }
      patch(item.id, { status: 'uploading', progress: 0, error: undefined });
      try {
        const staged = await stageFile(item.file, mode, (p) => patch(item.id, { progress: p.total ? (p.loaded / p.total) * 100 : 50 }));
        patch(item.id, { status: 'done', progress: 100, token: staged.token });
        result.push({ ...item, status: 'done', progress: 100, token: staged.token });
      } catch (err) {
        patch(item.id, { status: 'error', error: describeError(err, t) });
        failed = true;
      }
    }
    return failed ? null : result;
  };

  const fileValues = (): Record<string, string[]> => {
    const out: Record<string, string[]> = {};
    for (const d of dynamicDefs.filter((x) => x.type === 'file' && isFieldVisible(x, scope))) {
      const staged = (dyn.values[d.key] as StagedFile[] | undefined) ?? [];
      if (staged.length) out[d.key] = staged.map((f) => f.token);
    }
    return out;
  };

  // ---- drafts ---------------------------------------------------------------------------------------------------------
  const saveDraft = async (withContact: boolean) => {
    setSavingDraft(true);
    try {
      const staged = (await stageGeneric()) ?? filesRef.current.filter((f) => f.token);
      const data: DraftData = {
        version: 1, step: currentStep, main: { ...v, declaration: false }, dyn: dyn.values,
        files: staged.filter((f) => f.token).map((f) => ({ token: f.token!, fileName: f.file.name, sizeBytes: f.file.size, evidenceType: f.evidenceType, description: f.description })),
        escalationReference: escalationRef,
      };
      const uploads = [...Object.values(fileValues()).flat(), ...data.files.map((f) => f.token)];
      const saved = await api.post<DraftSaveResult>('/public/drafts', {
        draftNumber: draftRef?.draftNumber, resumeCode: draftRef?.resumeCode, complaintType: v.complaintType ?? null, data, uploads,
        sendToEmail: withContact ? draftContact.email.trim() || null : null, sendToPhone: withContact ? draftContact.phone.trim() || null : null,
      }, { auth: false });
      if (saved.resumeCode) {
        const ref = { draftNumber: saved.draftNumber, resumeCode: saved.resumeCode };
        setDraftRef(ref);
        try { window.localStorage.setItem(draftStorageKey(tenantId), JSON.stringify(ref)); } catch { /* storage unavailable */ }
        setDraftSaved(saved);
        setDraftDialog(true);
      } else {
        toast.success(t('apply.draftUpdated'));
      }
    } catch (err) {
      toast.error(describeError(err, t));
    } finally {
      setSavingDraft(false);
    }
  };

  // ---- submission ---------------------------------------------------------------------------------------------------
  const submit = async () => {
    if (submitting) return;
    for (const s of steps.filter((x) => x !== 'review')) {
      if (!validateStep(s)) {
        setStep(s);
        return;
      }
    }
    if (!v.declaration) {
      main.setErrors({ declaration: t('validation.declarationRequired') });
      return;
    }
    if (escalationRef && !escalationCode.trim()) {
      setFormError(t('apply.trackingCodeForHelp'));
      document.getElementById(`${ID}escalationCode`)?.focus();
      return;
    }
    if (!online) {
      setFormError(t('errors.offline'));
      return;
    }
    setSubmitting(true);
    setFormError(null);
    try {
      setPhase('uploading');
      const staged = await stageGeneric();
      if (!staged) {
        setFormError(t('apply.fileSlot.uploadFailed'));
        setStep('attachments');
        return;
      }
      setPhase('submitting');
      const nonFile = dynamicDefs.filter((d) => d.type !== 'file');
      const payload: ComplaintSubmission = {
        complaintType: String(v.complaintType),
        category: String(v.category),
        subcategory: (v.subcategory as string) || null,
        confidentiality: v.confidentiality as Confidentiality,
        subject: subjectMode === 'hidden' ? '' : String(v.subject ?? '').trim(),
        description: descriptionMode === 'hidden' ? '' : String(v.description ?? '').trim(),
        fields: { ...collectSubmittableValues(nonFile, dyn.values, scope), ...fileValues() },
        complainant: anonymous ? null : {
          fullName: String(v.fullName ?? '').trim(),
          phone: String(v.phone ?? '').trim() || null,
          email: String(v.email ?? '').trim() || null,
          preferredLanguage: (v.preferredLanguage as string) || null,
        },
        intakeChannel: mode === 'staff' ? ((v.intakeChannel as string) || null) : undefined,
        attachments: staged.map((f) => ({ upload: f.token!, evidenceType: f.evidenceType ?? '', description: f.description || null })),
        escalation: escalationRef ? { referenceNumber: escalationRef, trackingCode: escalationCode.trim() } : null,
        draft: draftRef,
      };
      // A signed-in citizen's submission is linked to their account (the public endpoint reads the citizen token).
      const citizenToken = mode === 'public' ? await ensureCitizenToken().catch(() => null) : null;
      const result = await api.post<ComplaintSubmissionResult>(mode === 'public' ? '/public/complaints' : '/complaints', payload,
        { idempotencyKey, auth: mode === 'staff', headers: citizenToken ? { Authorization: `Bearer ${citizenToken}` } : undefined });
      if (draftRef) try { window.localStorage.removeItem(draftStorageKey(tenantId)); } catch { /* storage unavailable */ }
      onSubmitted({ result, uploads: [] });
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

  // ---- rendering --------------------------------------------------------------------------------------------------------
  const renderFileSlot = (d: UiFieldDefinition) => (
    <FileSlot
      key={d.key}
      id={`${DYN_ID}${d.key}`}
      label={d.label}
      help={d.help}
      required={d.required}
      error={dyn.errors[d.key]}
      files={(dyn.values[d.key] as StagedFile[] | undefined) ?? []}
      onChange={(next) => dyn.setValue(d.key, next)}
      maxFiles={d.maxFiles ?? 1}
      policy={def.upload}
      mode={mode}
      autoAttachedFrom={autoFilled.has(d.key) ? escalationRef : null}
      disabled={submitting}
      onBusyChange={(busy) => setBusySlots((n) => Math.max(0, n + (busy ? 1 : -1)))}
    />
  );

  /** Fields of one wizard step, under their configured group headings. */
  const renderDynamic = (s: FormStep, headings: boolean) => {
    const defs = visibleDefsFor(s);
    const blocks: { group: FieldGroup | null; defs: UiFieldDefinition[] }[] = [];
    for (const d of defs) {
      const group = d.group ? groups.find((g) => g.code === d.group) ?? null : null;
      const last = blocks[blocks.length - 1];
      if (last && last.group?.code === group?.code) last.defs.push(d);
      else blocks.push({ group, defs: [d] });
    }
    return blocks.map((b, i) => (
      <section key={b.group?.code ?? `ungrouped-${i}`} className="stack" aria-label={b.group?.label}>
        {headings && b.group && <h3 className="form-group-heading">{b.group.label}</h3>}
        {b.defs.some((d) => d.type !== 'file') && (
          <FormBuilder fields={b.defs.filter((d) => d.type !== 'file')} values={dyn.values} onChange={dyn.setValue} errors={dyn.errors} scope={scope}
            idPrefix={DYN_ID} lookupScope={mode === 'public' ? 'public' : 'staff'} onOptions={dyn.registerOptions} />
        )}
        {b.defs.filter((d) => d.type === 'file').map(renderFileSlot)}
      </section>
    ));
  };

  const stepTitle = (s: Step) => (s === 'service' || s === 'instructions' ? t(`apply.steps.${s}`) : t(`portal.steps.${s}`));
  const subLabel = category?.subcategories.find((s) => s.value === v.subcategory)?.label;
  const confLabel = confidentialityOptions.find((o) => o.value === v.confidentiality)?.label;
  const displayValue = (d: UiFieldDefinition, value: unknown): string => {
    if (d.type === 'checkbox') return value ? t('common.yes') : t('common.no');
    if (d.type === 'date') return fmt.date(String(value));
    if (d.type === 'file') return ((value as StagedFile[] | undefined) ?? []).map((f) => f.fileName).join(', ') || (autoFilled.has(d.key) ? t('apply.autoAttachedShort') : '');
    if (Array.isArray(value)) return value.join(', ');
    return String(value);
  };
  const reviewItems = (s: FormStep) => visibleDefsFor(s)
    .filter((d) => (d.type === 'file' ? ((dyn.values[d.key] as StagedFile[] | undefined)?.length || autoFilled.has(d.key)) : dyn.values[d.key] !== undefined && dyn.values[d.key] !== null && dyn.values[d.key] !== ''))
    .map((d) => ({ key: d.key, term: d.label, value: <DynamicValue def={d} value={dyn.values[d.key]} parent={d.options?.dependsOn ? (dyn.values[d.options.dependsOn] as string | null) ?? null : null} fallback={displayValue(d, dyn.values[d.key])} /> }));

  return (
    <div className="stack-lg">
      {escalationRef && (
        <Alert tone="info" title={t('apply.escalationTitle', { reference: escalationRef })}>
          <div className="stack-sm">
            {prefill && <span>{t('apply.escalationBanner', { reference: prefill.parentReference, target: prefill.target.label })}</span>}
            {prefill?.decisionNumber && <span>{t('apply.escalationDecision', { number: prefill.decisionNumber, date: prefill.decisionDate ? fmt.date(prefill.decisionDate) : '' })}</span>}
            {!prefill && !prefillError && escalation && <span>{t('apply.escalationLoading')}</span>}
            {!escalation && (
              <FormField id={`${ID}escalationCode`} label={t('apply.trackingCodeFor', { reference: escalationRef })} help={t('apply.trackingCodeForHelp')} required>
                {(aria) => <TextInput {...aria} value={escalationCode} onChange={(e) => setEscalationCode(e.target.value)} autoComplete="off" spellCheck={false} maxLength={40} />}
              </FormField>
            )}
          </div>
        </Alert>
      )}
      {prefillError && <Alert tone="danger" role="alert" title={t('apply.escalationFailed')}>{prefillError}</Alert>}

      <ol className="stepper" aria-label={t('portal.stepOf', { current: stepIndex + 1, total: steps.length })}>
        {steps.map((s, i) => (
          <li key={s} className={`stepper__item${i < stepIndex ? ' stepper__item--done' : ''}${i === stepIndex ? ' stepper__item--current' : ''}`} aria-current={i === stepIndex ? 'step' : undefined}>
            {stepTitle(s)}
          </li>
        ))}
      </ol>

      <Card>
        <div className="stack-lg">
          <div className="stack-sm">
            <span className="text-small text-muted">{t('portal.stepOf', { current: stepIndex + 1, total: steps.length })}</span>
            <h2 id="cf-step-heading" tabIndex={-1}>{stepTitle(currentStep)}</h2>
          </div>

          {formError && <Alert tone="danger" role="alert">{formError}</Alert>}
          <ErrorSummary errors={summary} idPrefix={ID} />

          {currentStep === 'service' && (
            <FormField id={`${ID}complaintType`} label={t('apply.serviceQuestion')} required group error={main.errors.complaintType}>
              {() => (
                <ChoiceCards
                  name="complaintType"
                  options={def.complaintTypes.map((x) => ({ value: x.value, label: x.label, description: x.description }))}
                  value={v.complaintType as string | null}
                  onChange={(value) => {
                    main.setValues((prev) => ({ ...prev, complaintType: value, category: null, subcategory: null, acknowledged: false }));
                    dyn.reset({});
                  }}
                />
              )}
            </FormField>
          )}

          {currentStep === 'instructions' && type?.instructions && (
            <div className="stack">
              <h3 className="form-group-heading">{type.label}</h3>
              <Instructions text={type.instructions} />
              {type.escalatesFrom.length > 0 && !escalationRef && <Alert tone="info">{t('apply.escalateHint', { services: type.escalatesFrom.map((x) => x.label).join(', ') })}</Alert>}
              {type.acknowledgeInstructions && (
                <div className="stack-sm">
                  <Checkbox id={`${ID}acknowledged`} label={t('apply.acknowledge')} checked={v.acknowledged === true} onChange={(c) => main.setValue('acknowledged', c)}
                    aria-invalid={main.errors.acknowledged ? true : undefined} aria-describedby={main.errors.acknowledged ? `${ID}acknowledged-error` : undefined} />
                  {main.errors.acknowledged && <span id={`${ID}acknowledged-error`} className="field__error">{main.errors.acknowledged}</span>}
                </div>
              )}
            </div>
          )}

          {currentStep === 'category' && (
            <div className="stack">
              {!type && <Alert tone="info">{t('apply.chooseServiceFirst')}</Alert>}
              {type && <FormBuilder fields={categoryDefs} values={v} onChange={(key, value) => { main.setValue(key, value); if (key === 'category') { main.setValue('subcategory', null); dyn.reset({}); } }} errors={main.errors} scope={scope} idPrefix={ID} />}
            </div>
          )}

          {currentStep === 'about' && (
            <div className="stack">
              {confidentialityOptions.length > 1 && (
                <FormField id={`${ID}confidentiality`} label={t('portal.confidentiality')} required group error={main.errors.confidentiality}>
                  {() => <ChoiceCards name="confidentiality" options={confidentialityOptions} value={v.confidentiality as string} onChange={(value) => main.setValue('confidentiality', value)} />}
                </FormField>
              )}
              {anonymous && <Alert tone="warning">{t('portal.anonymousNotice')}</Alert>}
              <FormBuilder fields={identityDefs} values={v} onChange={main.setValue} errors={main.errors} scope={scope} idPrefix={ID} />
              {renderDynamic('about', false)}
              {!anonymous && mode === 'public' && <p className="text-muted text-small">{contactRule === 'phone-or-email' ? t('portal.contactHelp') : t('apply.contactHelpPhone')}</p>}
              <FormBuilder fields={contactDefs} values={v} onChange={main.setValue} errors={main.errors} scope={scope} idPrefix={ID} />
            </div>
          )}

          {currentStep === 'details' && (
            <div className="stack">
              {detailDefs.length > 0 && <FormBuilder fields={detailDefs} values={v} onChange={main.setValue} errors={main.errors} scope={scope} idPrefix={ID} />}
              {renderDynamic('details', true)}
            </div>
          )}

          {currentStep === 'attachments' && (
            <div className="stack">
              <p className="text-muted">{t('apply.attachmentsIntro', { size: def.upload.maxFileSizeMb })}</p>
              {!!category?.requiredAttachments.length && (
                <Alert tone="info" title={t('portal.requiredAttachments')}>
                  <ul>{category.requiredAttachments.map((r) => <li key={r.value}>{r.label}</li>)}</ul>
                </Alert>
              )}
              {renderDynamic('attachments', true)}
              {type?.additionalEvidence !== false && (
                <section className="stack">
                  {defsFor('attachments').length > 0 && <h3 className="form-group-heading">{t('apply.otherDocuments')}</h3>}
                  <FileUploader items={files} onItemsChange={(items) => { setFiles(items); setFilesError(null); }} policy={def.upload} evidenceTypes={def.evidenceTypes} showDescription error={filesError} />
                </section>
              )}
              {type?.additionalEvidence === false && filesError && <Alert tone="danger" role="alert">{filesError}</Alert>}
            </div>
          )}

          {currentStep === 'review' && (
            <div className="stack-lg">
              <p className="text-muted">{t('portal.reviewIntro')}</p>
              <ReviewSection title={t('apply.steps.service')} onEdit={steps.includes('service') ? () => goTo('service') : undefined}>
                <KeyValueList items={[
                  { key: 'type', term: t('apply.serviceQuestion'), value: type?.label },
                  { key: 'category', term: t('portal.category'), value: category?.label, hidden: !needsCategoryStep },
                  { key: 'sub', term: t('portal.subcategory'), value: subLabel, hidden: !subLabel },
                  { key: 'escalation', term: t('apply.escalatedFrom'), value: escalationRef, hidden: !escalationRef },
                ]} />
              </ReviewSection>
              <ReviewSection title={t('portal.steps.about')} onEdit={() => goTo('about')}>
                <KeyValueList items={[
                  { key: 'conf', term: t('portal.confidentiality'), value: confLabel },
                  { key: 'channel', term: t('complaints.intakeChannel'), value: def.intakeChannels?.find((c) => c.value === v.intakeChannel)?.label, hidden: mode !== 'staff' },
                  { key: 'name', term: type?.nameLabel ?? t('portal.fullName'), value: String(v.fullName ?? ''), hidden: anonymous },
                  ...reviewItems('about'),
                  { key: 'phone', term: t('portal.phone'), value: String(v.phone ?? ''), hidden: anonymous },
                  { key: 'email', term: t('portal.email'), value: String(v.email ?? ''), hidden: anonymous },
                ]} />
              </ReviewSection>
              {hasDetails && (
                <ReviewSection title={t('portal.steps.details')} onEdit={() => goTo('details')}>
                  <div className="stack">
                    {subjectMode !== 'hidden' && <KeyValueList items={[{ key: 'subject', term: t('portal.subject'), value: String(v.subject ?? '') }]} />}
                    {descriptionMode !== 'hidden' && (
                      <div className="stack-sm">
                        <span className="kv__term">{t('portal.description')}</span>
                        <p className="preline">{String(v.description ?? '')}</p>
                      </div>
                    )}
                    {reviewItems('details').length > 0 && <KeyValueList items={reviewItems('details')} />}
                  </div>
                </ReviewSection>
              )}
              {hasAttachments && (
                <ReviewSection title={t('portal.steps.attachments')} onEdit={() => goTo('attachments')}>
                  <div className="stack-sm">
                    {reviewItems('attachments').length > 0 && <KeyValueList items={reviewItems('attachments')} />}
                    {files.length > 0 && (
                      <ul>{files.map((f) => <li key={f.id}>{f.file.name} — {def.evidenceTypes.find((e) => e.value === f.evidenceType)?.label}</li>)}</ul>
                    )}
                    {!files.length && !reviewItems('attachments').length && <p className="text-muted">{t('portal.noAttachments')}</p>}
                  </div>
                </ReviewSection>
              )}
              <div className="stack-sm">
                <Checkbox id={`${ID}declaration`} label={t('portal.declaration')} checked={v.declaration === true} onChange={(c) => main.setValue('declaration', c)}
                  aria-invalid={main.errors.declaration ? true : undefined} aria-describedby={main.errors.declaration ? `${ID}declaration-error` : `${ID}declaration-hint`} />
                {main.errors.declaration
                  ? <span id={`${ID}declaration-error`} className="field__error">{main.errors.declaration}</span>
                  : !v.declaration && <span id={`${ID}declaration-hint`} className="field__help">{t('portal.submitHint')}</span>}
              </div>
            </div>
          )}

          <div className="spread">
            <div className="cluster">
              {stepIndex > 0 && (
                <Button variant="secondary" icon={<ChevronLeft size={18} className="flip-rtl" aria-hidden="true" />} onClick={() => goTo(steps[stepIndex - 1])} disabled={submitting}>
                  {t('actions.back')}
                </Button>
              )}
              {mode === 'public' && def.drafts && !!v.complaintType && (
                <Button variant="ghost" icon={<Save size={18} aria-hidden="true" />} loading={savingDraft} disabled={submitting}
                  onClick={() => (draftRef ? void saveDraft(false) : setDraftDialog(true))}>
                  {t('apply.saveDraft')}
                </Button>
              )}
            </div>
            {currentStep !== 'review' ? (
              <Button variant="primary" onClick={goNext} disabled={!!prefillError}>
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

      <Dialog
        open={draftDialog}
        onClose={() => { setDraftDialog(false); setDraftSaved(null); }}
        title={draftSaved ? t('apply.draftSaved') : t('apply.draftTitle')}
        busy={savingDraft}
        footer={draftSaved
          ? <Button variant="primary" onClick={() => { setDraftDialog(false); setDraftSaved(null); }}>{t('actions.close')}</Button>
          : (
            <>
              <Button variant="secondary" onClick={() => setDraftDialog(false)}>{t('actions.cancel')}</Button>
              <Button variant="primary" icon={<Save size={18} aria-hidden="true" />} loading={savingDraft} onClick={() => void saveDraft(true)}>{t('apply.saveDraft')}</Button>
            </>
          )}
      >
        {draftSaved ? (
          <div className="stack">
            <p>{t('apply.draftSavedMessage', { date: fmt.date(draftSaved.expiresAt) })}</p>
            <KeyValueList items={[
              { key: 'number', term: t('apply.draftNumber'), value: <strong>{draftSaved.draftNumber}</strong> },
              { key: 'code', term: t('apply.resumeCode'), value: <strong>{draftSaved.resumeCode}</strong> },
            ]} />
            <Alert tone="warning">{t('apply.resumeCodeWarning')}</Alert>
            {draftSaved.codeSent && <Alert tone="success">{t('apply.draftCodeSent')}</Alert>}
          </div>
        ) : (
          <div className="stack">
            <p>{t('apply.draftIntro', { days: 30 })}</p>
            <p className="text-muted text-small">{t('apply.draftSendTo')}</p>
            <FormField id={`${ID}draft-email`} label={t('apply.draftEmail')}>
              {(aria) => <TextInput {...aria} type="email" autoComplete="email" value={draftContact.email} onChange={(e) => setDraftContact((c) => ({ ...c, email: e.target.value }))} maxLength={200} />}
            </FormField>
            <FormField id={`${ID}draft-phone`} label={t('apply.draftPhone')}>
              {(aria) => <TextInput {...aria} type="tel" autoComplete="tel" value={draftContact.phone} onChange={(e) => setDraftContact((c) => ({ ...c, phone: e.target.value }))} maxLength={20} />}
            </FormField>
          </div>
        )}
      </Dialog>
    </div>
  );
}

function ReviewSection({ title, onEdit, children }: { title: string; onEdit?: () => void; children: React.ReactNode }) {
  const { t } = useTranslation();
  return (
    <section className="stack-sm" style={{ borderBlockEnd: '1px solid var(--color-border)', paddingBlockEnd: 'var(--space-4)' }}>
      <div className="spread">
        <h3>{title}</h3>
        {onEdit && (
          <Button variant="link" size="sm" icon={<Pencil size={14} aria-hidden="true" />} onClick={onEdit} aria-label={`${t('actions.edit')}: ${title}`}>
            {t('actions.edit')}
          </Button>
        )}
      </div>
      {children}
    </section>
  );
}

/** Shows the human-readable label of a categorical answer (looked up from the cached option list). */
function DynamicValue({ def, value, parent, fallback }: { def: UiFieldDefinition; value: unknown; parent: string | null; fallback: string }) {
  const list = def.options?.list;
  const role = def.options?.role ?? null;
  const types = def.options?.unitTypes?.length ? [def.options.unitTypes.join(',')] : [];
  const { data } = useQuery<{ items: Option[] }>({ queryKey: ['lookup', 'public', list, parent, role, '', ...types], enabled: false });
  const { data: staffData } = useQuery<{ items: Option[] }>({ queryKey: ['lookup', 'staff', list, parent, role, '', ...types], enabled: false });
  if ((def.type === 'select' || def.type === 'radio') && list) {
    const items = [...(data?.items ?? []), ...(staffData?.items ?? [])];
    return <>{items.find((o) => o.value === value)?.label ?? fallback}</>;
  }
  return <>{fallback}</>;
}
