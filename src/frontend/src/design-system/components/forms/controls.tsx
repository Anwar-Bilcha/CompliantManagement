import { forwardRef, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react';
import { useTranslation } from 'react-i18next';
import type { Option } from '../../../core/api/contracts';

export const TextInput = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(function TextInput({ className, ...props }, ref) {
  return <input ref={ref} className={['input', className].filter(Boolean).join(' ')} {...props} />;
});

export const TextArea = forwardRef<HTMLTextAreaElement, TextareaHTMLAttributes<HTMLTextAreaElement>>(function TextArea({ className, ...props }, ref) {
  return <textarea ref={ref} className={['textarea', className].filter(Boolean).join(' ')} {...props} />;
});

interface NativeSelectProps extends Omit<SelectHTMLAttributes<HTMLSelectElement>, 'value' | 'onChange'> {
  options: Option[];
  value: string | null | undefined;
  onChange: (value: string | null) => void;
  placeholder?: string;
}

/** Controlled select: only values from the authorized option set can be chosen (spec §5.2). */
export const NativeSelect = forwardRef<HTMLSelectElement, NativeSelectProps>(function NativeSelect({ options, value, onChange, placeholder, className, ...props }, ref) {
  const { t } = useTranslation();
  return (
    <select
      ref={ref}
      className={['select', className].filter(Boolean).join(' ')}
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? null : e.target.value)}
      {...props}
    >
      <option value="">{placeholder ?? t('common.selectPlaceholder')}</option>
      {options.map((o) => (
        <option key={o.value} value={o.value}>
          {o.label}
        </option>
      ))}
    </select>
  );
});

export function Checkbox({ label, description, checked, onChange, disabled, id, ...aria }: {
  label: ReactNode;
  description?: ReactNode;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  id?: string;
  'aria-describedby'?: string;
  'aria-invalid'?: boolean;
}) {
  return (
    <label className={`check${disabled ? ' check--disabled' : ''}`}>
      <input type="checkbox" id={id} checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} {...aria} />
      <span className="check__text">
        <span>{label}</span>
        {description && <span className="check__description">{description}</span>}
      </span>
    </label>
  );
}

export function RadioGroup({ name, options, value, onChange, disabled, inline, describedBy }: {
  name: string;
  options: (Option & { hint?: ReactNode })[];
  value: string | null | undefined;
  onChange: (value: string) => void;
  disabled?: boolean;
  inline?: boolean;
  describedBy?: string;
}) {
  return (
    <div className={`radio-group${inline ? ' radio-group--inline' : ''}`} role="radiogroup" aria-describedby={describedBy}>
      {options.map((o) => (
        <label key={o.value} className={`check${disabled ? ' check--disabled' : ''}`}>
          <input type="radio" name={name} value={o.value} checked={value === o.value} disabled={disabled} onChange={() => onChange(o.value)} />
          <span className="check__text">
            <span>{o.label}</span>
            {(o.description || o.hint) && <span className="check__description">{o.hint ?? o.description}</span>}
          </span>
        </label>
      ))}
    </div>
  );
}

export function CheckboxGroup({ options, values, onChange, disabled, describedBy }: {
  options: Option[];
  values: string[];
  onChange: (values: string[]) => void;
  disabled?: boolean;
  describedBy?: string;
}) {
  return (
    <div className="checkbox-group" aria-describedby={describedBy}>
      {options.map((o) => (
        <label key={o.value} className={`check${disabled ? ' check--disabled' : ''}`}>
          <input
            type="checkbox"
            checked={values.includes(o.value)}
            disabled={disabled}
            onChange={(e) => onChange(e.target.checked ? [...values, o.value] : values.filter((v) => v !== o.value))}
          />
          <span className="check__text">
            <span>{o.label}</span>
            {o.description && <span className="check__description">{o.description}</span>}
          </span>
        </label>
      ))}
    </div>
  );
}

export function ChoiceCards({ name, options, value, onChange }: {
  name: string;
  options: Option[];
  value: string | null | undefined;
  onChange: (value: string) => void;
}) {
  return (
    <div className="choice-cards" role="radiogroup">
      {options.map((o) => (
        <label key={o.value} className="choice-card">
          <input type="radio" name={name} value={o.value} checked={value === o.value} onChange={() => onChange(o.value)} />
          <span className="stack-sm">
            <span className="choice-card__title">{o.label}</span>
            {o.description && <span className="choice-card__description">{o.description}</span>}
          </span>
        </label>
      ))}
    </div>
  );
}
