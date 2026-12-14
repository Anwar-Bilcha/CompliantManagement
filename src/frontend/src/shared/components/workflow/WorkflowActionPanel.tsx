import { useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowRight, Clock, Info, User } from 'lucide-react';
import { api, ApiError, newIdempotencyKey } from '../../../core/api/client';
import type { ChecklistAnswer, ComplaintDetail, WorkflowActionDefinition, WorkflowState } from '../../../core/api/contracts';
import { describeError, isOfflineError, mapFieldErrors } from '../../../core/error-handling/errors';
import { useFormatters } from '../../../core/localization/format';
import { useToast } from '../../../core/notifications/ToastProvider';
import { useOnlineStatus } from '../../../core/offline/useOnlineStatus';
import { Alert } from '../../../design-system/components/Alert';
import { OverdueBadge, StatusBadge } from '../../../design-system/components/Badge';
import { Button, type ButtonVariant } from '../../../design-system/components/Button';
import { Card } from '../../../design-system/components/Card';
import { ConfirmationDialog, Dialog } from '../../../design-system/components/Dialog';
import { collectSubmittableValues } from '../../validation/engine';
import { focusFirstError, useFormState } from '../../hooks/useFormState';
import { FormBuilder } from '../forms/FormBuilder';
import { ErrorSummary } from '../forms/ErrorSummary';
import { ChecklistForm, validateChecklist } from './ChecklistForm';

const TONE_TO_VARIANT: Record<WorkflowActionDefinition['tone'], ButtonVariant> = {
  primary: 'primary',
  secondary: 'secondary',
  danger: 'danger',
  success: 'success',
};

/**
 * Consistent workflow action panel (spec §6.3, §21): current stage, responsible party, pending action,
 * deadline and ONLY the actions the backend says this user may perform now. Status is never edited
 * directly — every change goes through a workflow action (spec §6.5).
 */
export function WorkflowActionPanel({ complaintId, workflow, onCompleted, onStale, children }: {
  complaintId: string;
  workflow: WorkflowState;
  onCompleted: (detail: ComplaintDetail) => void;
  onStale: () => void;
  children?: ReactNode;
}) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const [active, setActive] = useState<WorkflowActionDefinition | null>(null);
  const { responsible } = workflow;
  const responsibleText = [responsible.user?.name, responsible.role?.label, responsible.unit?.label].filter(Boolean).join(' · ');

  return (
    <Card id="workflow-panel" title={t('workflow.panelTitle')}>
      <div className="stack">
        <div className="workflow-panel__stage">
          <span className="workflow-panel__label">{t('workflow.currentStage')}</span>
          <span className="cluster">
            <strong>{workflow.stage.label}</strong>
            <StatusBadge status={workflow.status} />
          </span>
          <span className="text-small text-muted">
            {t('workflow.workflowName')}: {workflow.workflowName}
          </span>
        </div>

        {!workflow.isFinal && (
          <div className="workflow-panel__stage">
            <span className="workflow-panel__label">{t('workflow.responsible')}</span>
            <span className="cluster">
              <User size={16} aria-hidden="true" />
              {responsible.waitingOn === 'complainant' ? t('workflow.waitingOnComplainant') : responsibleText || '—'}
            </span>
          </div>
        )}

        {workflow.pendingAction && !workflow.isFinal && (
          <div className="workflow-panel__pending">
            <span className="workflow-panel__label">{t('workflow.pendingAction')}</span>
            <p>{workflow.pendingAction}</p>
          </div>
        )}

        {workflow.dueAt && !workflow.isFinal && (
          <div className="workflow-panel__stage">
            <span className="workflow-panel__label">{t('workflow.dueDate')}</span>
            <span className="cluster">
              <Clock size={16} aria-hidden="true" />
              <time dateTime={workflow.dueAt}>{fmt.dateTime(workflow.dueAt)}</time>
              {workflow.isOverdue && <OverdueBadge />}
            </span>
          </div>
        )}

        {children}

        <div className="workflow-panel__stage">
          <span className="workflow-panel__label">{t('workflow.availableActions')}</span>
          {workflow.availableActions.length === 0 ? (
            <p className="text-muted">{workflow.isFinal ? t('workflow.finalStage') : t('workflow.noActions')}</p>
          ) : (
            <div className="workflow-panel__actions">
              {workflow.availableActions.map((action) => (
                <Button key={action.code} variant={TONE_TO_VARIANT[action.tone] ?? 'secondary'} block onClick={() => setActive(action)}>
                  {action.label}
                </Button>
              ))}
            </div>
          )}
        </div>
      </div>

      {active && (
        <ActionForm
          key={active.code}
          complaintId={complaintId}
          expectedStage={workflow.stage.code}
          action={active}
          onClose={() => setActive(null)}
          onCompleted={(detail) => {
            setActive(null);
            onCompleted(detail);
          }}
          onStale={() => {
            setActive(null);
            onStale();
          }}
        />
      )}
    </Card>
  );
}

/** Focused action form showing only the fields relevant to the selected action (spec §6.5). */
function ActionForm({ complaintId, expectedStage, action, onClose, onCompleted, onStale }: {
  complaintId: string;
  expectedStage: string;
  action: WorkflowActionDefinition;
  onClose: () => void;
  onCompleted: (detail: ComplaintDetail) => void;
  onStale: () => void;
}) {
  const { t } = useTranslation();
  const toast = useToast();
  const online = useOnlineStatus();
  const form = useFormState<Record<string, unknown>>({});
  const [checklist, setChecklist] = useState<Record<string, ChecklistAnswer>>({});
  const [checklistErrors, setChecklistErrors] = useState<Record<string, string | undefined>>({});
  const [confirming, setConfirming] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  // One idempotency key per opened form: retries of the same submission are de-duplicated server-side.
  const idempotencyKey = useMemo(() => newIdempotencyKey(), []);
  const idPrefix = `action-${action.code}-`;
  const scope = { values: form.values };

  const summary = [
    ...action.fields.filter((f) => form.errors[f.key]).map((f) => ({ key: f.key, label: f.label, message: form.errors[f.key] as string })),
    ...Object.entries(checklistErrors)
      .filter(([, m]) => m)
      .map(([key, message]) => ({ key: `cl-${key}`, label: action.checklist?.questions.find((q) => q.code === key.split('.')[0])?.text ?? key, message: message as string })),
  ];

  const validateAll = (): boolean => {
    const fieldErrors = form.validate(action.fields, scope);
    const clErrors = action.checklist ? validateChecklist(action.checklist, checklist, t) : {};
    setChecklistErrors(clErrors);
    const hasErrors = Object.values(fieldErrors).some(Boolean) || Object.keys(clErrors).length > 0;
    if (hasErrors) {
      if (Object.values(fieldErrors).some(Boolean)) focusFirstError(fieldErrors, idPrefix, action.fields.map((f) => f.key));
      else focusFirstError(clErrors, `${idPrefix}cl-`);
    }
    return !hasErrors;
  };

  const execute = async () => {
    setFormError(null);
    if (!online) {
      setConfirming(false);
      setFormError(t('errors.offline'));
      return;
    }
    setSubmitting(true);
    try {
      const detail = await api.post<ComplaintDetail>(
        `/complaints/${complaintId}/actions/${encodeURIComponent(action.code)}`,
        {
          expectedStage,
          values: collectSubmittableValues(action.fields, form.values, scope),
          checklist: action.checklist ? checklist : undefined,
        },
        { idempotencyKey },
      );
      toast.success(t('workflow.actionSucceeded', { action: action.label }));
      onCompleted(detail);
    } catch (err) {
      setConfirming(false);
      if (err instanceof ApiError && (err.code === 'workflow.stale' || err.status === 409)) {
        toast.warning(t('errors.stale'));
        onStale();
        return;
      }
      if (err instanceof ApiError && err.status === 400) {
        form.setErrors(mapFieldErrors(err, 'values.'));
        const cl: Record<string, string> = {};
        for (const fe of err.fieldErrors) if (fe.field.startsWith('checklist.')) cl[fe.field.slice('checklist.'.length)] = fe.message;
        setChecklistErrors(cl);
      }
      setFormError(isOfflineError(err) ? t('errors.offline') : `${t('workflow.actionFailed', { action: action.label })} ${describeError(err, t)}`);
    } finally {
      setSubmitting(false);
    }
  };

  const onSubmit = (event: React.FormEvent) => {
    event.preventDefault();
    if (submitting) return;
    if (!validateAll()) return;
    if (action.requiresConfirmation) setConfirming(true);
    else void execute();
  };

  return (
    <>
      <Dialog
        open
        variant="drawer"
        onClose={onClose}
        busy={submitting}
        title={action.label}
        footer={
          <>
            <Button variant="secondary" onClick={onClose} disabled={submitting}>
              {t('actions.cancel')}
            </Button>
            <Button type="submit" form={`${idPrefix}form`} variant={TONE_TO_VARIANT[action.tone] ?? 'primary'} loading={submitting}>
              {submitting ? t('workflow.submitting') : action.label}
            </Button>
          </>
        }
      >
        <form id={`${idPrefix}form`} className="stack" noValidate onSubmit={onSubmit}>
          {(action.outcome || action.nextStage) && (
            <div className="outcome-box">
              <Info size={20} aria-hidden="true" style={{ flexShrink: 0, color: 'var(--brand-primary)' }} />
              <div className="stack-sm">
                <strong>{t('workflow.whatNext')}</strong>
                {action.outcome && <p>{action.outcome}</p>}
                {action.nextStage && (
                  <p className="cluster text-small text-muted">
                    <ArrowRight size={14} className="flip-rtl" aria-hidden="true" /> {t('workflow.nextStage', { stage: action.nextStage.label })}
                  </p>
                )}
              </div>
            </div>
          )}
          {formError && <Alert tone="danger" role="alert">{formError}</Alert>}
          <ErrorSummary errors={summary} idPrefix={idPrefix} />
          <FormBuilder fields={action.fields} values={form.values} onChange={form.setValue} errors={form.errors} scope={scope} idPrefix={idPrefix} disabled={submitting} onOptions={form.registerOptions} />
          {action.checklist && (
            <ChecklistForm def={action.checklist} answers={checklist} onChange={(a) => { setChecklist(a); setChecklistErrors({}); }} errors={checklistErrors} idPrefix={`${idPrefix}cl-`} disabled={submitting} />
          )}
        </form>
      </Dialog>
      <ConfirmationDialog
        open={confirming}
        title={t('workflow.confirmTitle', { action: action.label })}
        message={action.confirmationMessage ?? t('workflow.confirmDefault')}
        confirmLabel={action.label}
        tone={action.tone === 'danger' ? 'danger' : action.tone === 'success' ? 'success' : 'primary'}
        busy={submitting}
        onConfirm={() => void execute()}
        onCancel={() => setConfirming(false)}
      />
    </>
  );
}
