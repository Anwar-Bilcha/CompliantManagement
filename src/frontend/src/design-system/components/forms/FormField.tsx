import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { CircleExclamationPoint } from 'lucide-react';

export interface ControlAria {
  id: string;
  'aria-invalid': boolean | undefined;
  'aria-describedby': string | undefined;
  'aria-required': boolean | undefined;
}

export interface FormFieldProps {
  id: string;
  label: ReactNode;
  required?: boolean;
  /** Show "(optional)" next to labels of non-required fields. */
  showOptional?: boolean;
  help?: ReactNode;
  error?: string | null;
  footer?: ReactNode;
  /** Render as <fieldset>/<legend> for groups of controls (radio/checkbox groups). */
  group?: boolean;
  hideLabel?: boolean;
  children: (aria: ControlAria) => ReactNode;
}

/** Standard field: visible label, required indicator, help text, accessible error message (spec §12.1, §16). */
export function FormField({ id, label, required, showOptional = true, help, error, footer, group, hideLabel, children }: FormFieldProps) {
  const { t } = useTranslation();
  const helpId = help ? `${id}-help` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const describedBy = [errorId, helpId].filter(Boolean).join(' ') || undefined;
  const aria: ControlAria = { id, 'aria-invalid': error ? true : undefined, 'aria-describedby': describedBy, 'aria-required': required || undefined };

  const labelContent = (
    <>
      {label}
      {required ? (
        <span className="field__required" aria-hidden="true">*</span>
      ) : (
        showOptional && <span className="field__optional">({t('common.optional')})</span>
      )}
      {required && <span className="visually-hidden"> ({t('common.required')})</span>}
    </>
  );

  const body = (
    <>
      {help && (
        <span id={helpId} className="field__help">
          {help}
        </span>
      )}
      {children(aria)}
      {error && (
        <span id={errorId} className="field__error">
          <CircleExclamationPoint size={16} aria-hidden="true" />
          <span>{error}</span>
        </span>
      )}
      {footer}
    </>
  );

  if (group) {
    return (
      <fieldset className="field fieldset" id={`${id}-group`} aria-describedby={describedBy} aria-invalid={error ? true : undefined}>
        <legend className={`field__label${hideLabel ? ' visually-hidden' : ''}`}>{labelContent}</legend>
        {body}
      </fieldset>
    );
  }

  return (
    <div className="field" id={`${id}-field`}>
      <label htmlFor={id} className={`field__label${hideLabel ? ' visually-hidden' : ''}`}>
        {labelContent}
      </label>
      {body}
    </div>
  );
}

export function CharacterCounter({ value, max }: { value: string; max?: number | null }) {
  const { t } = useTranslation();
  const count = [...value].length;
  return (
    <span className={`field__counter${max && count > max ? ' field__counter--over' : ''}`} aria-live="polite">
      {max ? t('common.characters', { count, max }) : t('common.charactersNoMax', { count })}
    </span>
  );
}
