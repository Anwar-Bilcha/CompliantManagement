import { useMemo, useState } from 'react';
import { Navigate, useSearchParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { FolderOpen } from 'lucide-react';
import { api } from '../../core/api/client';
import type { DraftContent } from '../../core/api/contracts';
import { useTenant } from '../../core/configuration/TenantProvider';
import { describeError } from '../../core/error-handling/errors';
import { Alert } from '../../design-system/components/Alert';
import { Button } from '../../design-system/components/Button';
import { Card } from '../../design-system/components/Card';
import { FormField } from '../../design-system/components/forms/FormField';
import { TextInput } from '../../design-system/components/forms/controls';
import { PageHeader } from '../../design-system/patterns/PageHeader';
import { useDocumentTitle } from '../../shared/hooks/useDocumentTitle';
import { ComplaintForm, draftStorageKey, type ComplaintFormResult, type DraftData, type DraftReference, type EscalationContext } from '../complaints/ComplaintForm';
import { SubmissionConfirmation } from './SubmissionConfirmation';

/** Key under which the tracking page hands an escalation (reference + tracking code) to this page, for this tab only. */
export const ESCALATION_SESSION_KEY = 'gcmp.escalation';

function readEscalation(reference: string | null): EscalationContext | null {
  if (!reference) return null;
  try {
    const stored = JSON.parse(sessionStorage.getItem(ESCALATION_SESSION_KEY) ?? 'null') as EscalationContext | null;
    return stored && stored.referenceNumber === reference ? stored : null;
  } catch {
    return null;
  }
}

function readSavedDraft(tenantId: string | null): DraftReference | null {
  try {
    return JSON.parse(localStorage.getItem(draftStorageKey(tenantId)) ?? 'null') as DraftReference | null;
  } catch {
    return null;
  }
}

export function SubmitComplaintPage() {
  const { t } = useTranslation();
  const { profile, tenantId } = useTenant();
  const [params] = useSearchParams();
  const escalation = useMemo(() => readEscalation(params.get('escalate')), [params]);
  const [submission, setSubmission] = useState<ComplaintFormResult | null>(null);
  const [formKey, setFormKey] = useState(0);
  const [draft, setDraft] = useState<(DraftContent<DraftData> & { resumeCode: string }) | null>(null);
  const saved = useMemo(() => readSavedDraft(tenantId), [tenantId, formKey]);
  const [resume, setResume] = useState<DraftReference>({ draftNumber: saved?.draftNumber ?? '', resumeCode: saved?.resumeCode ?? '' });
  const [resumeError, setResumeError] = useState<string | null>(null);
  const [resuming, setResuming] = useState(false);
  const [showResume, setShowResume] = useState(false);
  useDocumentTitle(t('portal.submitTitle'));
  if (profile && !profile.publicPortal.enabled) return <Navigate to="/portal" replace />;

  const reset = () => {
    setSubmission(null);
    setDraft(null);
    setFormKey((k) => k + 1);
  };

  if (submission) return <SubmissionConfirmation submission={submission} onReset={reset} />;

  const openDraft = async (ref: DraftReference) => {
    if (!ref.draftNumber.trim() || !ref.resumeCode.trim()) {
      setResumeError(t('validation.required'));
      return;
    }
    setResuming(true);
    setResumeError(null);
    try {
      const content = await api.post<DraftContent<DraftData>>('/public/drafts/open', { draftNumber: ref.draftNumber.trim(), resumeCode: ref.resumeCode.trim() }, { auth: false });
      if (content.data?.version !== 1) throw new Error('unsupported draft');
      setDraft({ ...content, resumeCode: ref.resumeCode.trim().toUpperCase() });
      setShowResume(false);
      setFormKey((k) => k + 1);
    } catch (err) {
      setResumeError(err instanceof Error && err.message === 'unsupported draft' ? t('apply.resumeFailed') : describeError(err, t) || t('apply.resumeFailed'));
    } finally {
      setResuming(false);
    }
  };

  const draftsEnabled = !!profile?.publicPortal.drafts;
  return (
    <>
      <PageHeader title={t('portal.submitTitle')} description={t('portal.submitDescription')} breadcrumbs={[{ label: t('portal.title'), to: '/portal' }, { label: t('portal.submitTitle') }]} />
      {draftsEnabled && !draft && !escalation && (
        saved && !showResume ? (
          <Alert tone="info" actions={(
            <div className="cluster">
              <Button size="sm" variant="primary" icon={<FolderOpen size={16} aria-hidden="true" />} loading={resuming} onClick={() => void openDraft(saved)}>{t('apply.resume')}</Button>
              <Button size="sm" variant="ghost" onClick={() => setShowResume(true)}>{t('apply.resumeOther')}</Button>
            </div>
          )}>
            {t('apply.resumeSaved', { number: saved.draftNumber })}
            {resumeError && <div className="field__error" role="alert">{resumeError}</div>}
          </Alert>
        ) : (
          <details className="card" open={showResume} onToggle={(e) => setShowResume((e.target as HTMLDetailsElement).open)}>
            <summary className="card__body">{t('apply.resumeTitle')}</summary>
            <div className="card__body stack">
              <p className="text-muted">{t('apply.resumeIntro')}</p>
              <div className="grid-2">
                <FormField id="resume-number" label={t('apply.draftNumber')} required showOptional={false}>
                  {(aria) => <TextInput {...aria} value={resume.draftNumber} onChange={(e) => setResume((r) => ({ ...r, draftNumber: e.target.value }))} autoCapitalize="characters" spellCheck={false} maxLength={40} />}
                </FormField>
                <FormField id="resume-code" label={t('apply.resumeCode')} required showOptional={false}>
                  {(aria) => <TextInput {...aria} value={resume.resumeCode} onChange={(e) => setResume((r) => ({ ...r, resumeCode: e.target.value }))} autoComplete="off" spellCheck={false} maxLength={40} />}
                </FormField>
              </div>
              {resumeError && <Alert tone="danger" role="alert">{resumeError}</Alert>}
              <Button variant="secondary" icon={<FolderOpen size={18} aria-hidden="true" />} loading={resuming} onClick={() => void openDraft(resume)} style={{ alignSelf: 'flex-start' }}>
                {t('apply.resume')}
              </Button>
            </div>
          </details>
        )
      )}
      {draft && (
        <Card>
          <div className="spread">
            <span>{t('apply.draftLoaded', { number: draft.draftNumber })}</span>
            <Button variant="ghost" size="sm" onClick={reset}>{t('apply.discardDraft')}</Button>
          </div>
        </Card>
      )}
      <ComplaintForm key={formKey} mode="public" escalation={escalation} draft={draft}
        onSubmitted={(r) => { setSubmission(r); window.scrollTo({ top: 0 }); }} />
    </>
  );
}
