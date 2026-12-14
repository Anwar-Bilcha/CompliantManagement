import { useTranslation } from 'react-i18next';
import type { ChecklistAnswer, ChecklistDefinition, ChecklistQuestion } from '../../../core/api/contracts';
import { FormField } from '../../../design-system/components/forms/FormField';
import { RadioGroup, TextArea } from '../../../design-system/components/forms/controls';

export function isCommentRequired(q: ChecklistQuestion, answer: string | undefined): boolean {
  return q.commentRequired === 'always' || (q.commentRequired === 'when-no' && answer === 'no');
}

/** Returns localized errors keyed by question code (answer) or `<code>.comment`. */
export function validateChecklist(def: ChecklistDefinition, answers: Record<string, ChecklistAnswer>, t: (k: string) => string): Record<string, string> {
  const errors: Record<string, string> = {};
  for (const q of def.questions) {
    const a = answers[q.code];
    if (q.required && !a?.answer?.trim()) errors[q.code] = t('validation.answerRequired');
    else if (a?.answer && isCommentRequired(q, a.answer) && !a.comment?.trim()) errors[`${q.code}.comment`] = t('validation.commentRequired');
  }
  return errors;
}

/** Configurable checklist embedded in a workflow action form (legal checklist engine — SRS §10). */
export function ChecklistForm({ def, answers, onChange, errors, idPrefix, disabled }: {
  def: ChecklistDefinition;
  answers: Record<string, ChecklistAnswer>;
  onChange: (answers: Record<string, ChecklistAnswer>) => void;
  errors: Record<string, string | undefined>;
  idPrefix: string;
  disabled?: boolean;
}) {
  const { t } = useTranslation();
  const set = (code: string, patch: Partial<ChecklistAnswer>) => onChange({ ...answers, [code]: { ...(answers[code] ?? { answer: '' }), ...patch } });

  return (
    <fieldset className="fieldset stack card card__body" style={{ background: 'var(--color-surface-muted)' }}>
      <legend className="card__title" style={{ paddingInline: 'var(--space-2)' }}>{def.name}</legend>
      {def.questions.map((q) => {
        const answer = answers[q.code]?.answer;
        const options =
          q.responseType === 'text'
            ? []
            : [
                { value: 'yes', label: t('checklist.yes') },
                { value: 'no', label: t('checklist.no') },
                ...(q.responseType === 'yes-no-na' ? [{ value: 'na', label: t('checklist.na') }] : []),
              ];
        const commentRequired = isCommentRequired(q, answer);
        return (
          <div key={q.code} className="stack-sm">
            <FormField id={`${idPrefix}${q.code}`} label={q.text} required={q.required} error={errors[q.code]} group={q.responseType !== 'text'}>
              {(aria) =>
                q.responseType === 'text' ? (
                  <TextArea {...aria} rows={3} value={answer ?? ''} maxLength={2000} disabled={disabled} onChange={(e) => set(q.code, { answer: e.target.value })} />
                ) : (
                  <RadioGroup name={`${idPrefix}${q.code}`} inline options={options} value={answer ?? null} onChange={(v) => set(q.code, { answer: v })} disabled={disabled} describedBy={aria['aria-describedby']} />
                )
              }
            </FormField>
            {q.commentRequired !== 'never' && q.responseType !== 'text' && (
              <FormField id={`${idPrefix}${q.code}.comment`} label={commentRequired ? t('checklist.comment') : t('checklist.commentOptional')} required={commentRequired} showOptional={false} error={errors[`${q.code}.comment`]}>
                {(aria) => <TextArea {...aria} rows={2} maxLength={2000} disabled={disabled} value={answers[q.code]?.comment ?? ''} onChange={(e) => set(q.code, { comment: e.target.value })} />}
              </FormField>
            )}
          </div>
        );
      })}
    </fieldset>
  );
}
