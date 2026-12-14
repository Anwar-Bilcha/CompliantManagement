import { useCallback, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { CharacterCounter, FormField, type ControlAria } from '../../../design-system/components/forms/FormField';
import { Checkbox, TextArea, TextInput } from '../../../design-system/components/forms/controls';
import { DatePicker } from '../../../design-system/components/forms/DatePicker';
import { useFormatters } from '../../../core/localization/format';
import { useLocale } from '../../../core/localization/LocaleProvider';
import { isFieldVisible, resolveDateLimit, type UiFieldDefinition } from '../../validation/engine';
import type { RuleScope } from '../../utilities/rules';
import { SelectField } from './SelectField';

export interface FormBuilderProps {
  fields: UiFieldDefinition[];
  values: Record<string, unknown>;
  onChange: (key: string, value: unknown) => void;
  errors?: Record<string, string | undefined | null>;
  /** Scope used to evaluate `visibleWhen` rules (e.g. { fields: values, subcategory }). */
  scope: RuleScope;
  lookupScope?: 'public' | 'staff';
  idPrefix?: string;
  disabled?: boolean;
  onOptions?: (key: string, values: string[]) => void;
}

function emptyValueFor(def: UiFieldDefinition): unknown {
  if (def.type === 'multiselect') return [];
  if (def.type === 'checkbox') return false;
  return null;
}

/**
 * The single dynamic form renderer (spec §15.2). Renders configured field definitions with the
 * correct typed control, evaluates conditional visibility and clears dependent selections when
 * a parent value changes (spec §5.3).
 */
export function FormBuilder({ fields, values, onChange, errors = {}, scope, lookupScope = 'staff', idPrefix = 'f-', disabled, onOptions }: FormBuilderProps) {
  const handleChange = useCallback(
    (key: string, value: unknown) => {
      onChange(key, value);
      // Cascade: clear every field that depends on this one (and their dependents).
      const clearDependents = (parentKey: string) => {
        for (const f of fields) {
          if (f.options?.dependsOn === parentKey) {
            onChange(f.key, emptyValueFor(f));
            clearDependents(f.key);
          }
        }
      };
      clearDependents(key);
    },
    [fields, onChange],
  );

  return (
    <div className="stack">
      {fields
        .filter((f) => isFieldVisible(f, scope))
        .map((def) => (
          <FieldRenderer
            key={def.key}
            def={def}
            id={`${idPrefix}${def.key}`}
            value={values[def.key]}
            values={values}
            error={errors[def.key] ?? null}
            onChange={(v) => handleChange(def.key, v)}
            parentDef={def.options?.dependsOn ? fields.find((f) => f.key === def.options?.dependsOn) : undefined}
            lookupScope={lookupScope}
            disabled={disabled}
            onOptions={onOptions}
          />
        ))}
    </div>
  );
}

interface FieldRendererProps {
  def: UiFieldDefinition;
  id: string;
  value: unknown;
  values: Record<string, unknown>;
  error: string | null;
  onChange: (value: unknown) => void;
  parentDef?: UiFieldDefinition;
  lookupScope: 'public' | 'staff';
  disabled?: boolean;
  onOptions?: (key: string, values: string[]) => void;
}

export function FieldRenderer({ def, id, value, values, error, onChange, parentDef, lookupScope, disabled, onOptions }: FieldRendererProps) {
  const isGroup = def.type === 'radio' || def.type === 'daterange' || def.type === 'localized' || (def.type === 'multiselect' && !def.options?.searchable);
  const footer =
    (def.type === 'textarea' || def.type === 'text') && def.maxLength && def.maxLength > 80 ? (
      <CharacterCounter value={typeof value === 'string' ? value : ''} max={def.maxLength} />
    ) : undefined;

  if (def.type === 'checkbox') {
    return (
      <div className="field">
        <Checkbox
          id={id}
          label={
            <>
              {def.label}
              {def.required && <span className="field__required" aria-hidden="true">*</span>}
            </>
          }
          description={def.help}
          checked={value === true}
          onChange={onChange}
          disabled={disabled || def.readOnly}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-error` : undefined}
        />
        {error && (
          <span id={`${id}-error`} className="field__error">
            {error}
          </span>
        )}
      </div>
    );
  }

  return (
    <FormField id={id} label={def.label} required={def.required} help={def.help} error={error} group={isGroup} footer={footer}>
      {(aria) => (
        <Control def={def} aria={aria} value={value} values={values} onChange={onChange} parentDef={parentDef} lookupScope={lookupScope} disabled={disabled} onOptions={onOptions} />
      )}
    </FormField>
  );
}

function Control({ def, aria, value, values, onChange, parentDef, lookupScope, disabled, onOptions }: {
  def: UiFieldDefinition;
  aria: ControlAria;
  value: unknown;
  values: Record<string, unknown>;
  onChange: (value: unknown) => void;
  parentDef?: UiFieldDefinition;
  lookupScope: 'public' | 'staff';
  disabled?: boolean;
  onOptions?: (key: string, values: string[]) => void;
}): ReactNode {
  const fmt = useFormatters();
  const { calendar } = useLocale();
  const { t } = useTranslation();
  const str = typeof value === 'string' || typeof value === 'number' ? String(value) : '';
  const common = { ...aria, disabled: disabled || def.readOnly, readOnly: def.readOnly };

  switch (def.type) {
    case 'textarea':
      return <TextArea {...common} value={str} maxLength={def.maxLength ? def.maxLength + 50 : undefined} placeholder={def.placeholder ?? undefined} onChange={(e) => onChange(e.target.value)} rows={5} />;
    case 'number':
      return (
        <TextInput
          {...common}
          type="number"
          inputMode="decimal"
          value={str}
          min={def.min ?? undefined}
          max={def.max ?? undefined}
          onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
        />
      );
    case 'email':
      return <TextInput {...common} type="email" inputMode="email" autoComplete={def.autoComplete ?? 'email'} value={str} onChange={(e) => onChange(e.target.value)} />;
    case 'phone':
      return <TextInput {...common} type="tel" inputMode="tel" autoComplete={def.autoComplete ?? 'tel'} value={str} onChange={(e) => onChange(e.target.value)} />;
    case 'url':
      return <TextInput {...common} type="url" inputMode="url" value={str} onChange={(e) => onChange(e.target.value)} />;
    case 'password':
      return <TextInput {...common} type="password" autoComplete={def.autoComplete ?? 'new-password'} value={str} onChange={(e) => onChange(e.target.value)} />;
    case 'color':
      return (
        <div className="cluster">
          <TextInput {...common} type="color" className="input--color" value={str || '#000000'} onChange={(e) => onChange(e.target.value)} />
          <span className="mono text-muted">{str}</span>
        </div>
      );
    case 'time':
      return <TextInput {...common} type="time" value={str} onChange={(e) => onChange(e.target.value || null)} />;
    case 'date':
    case 'datetime': {
      const max = resolveDateLimit(def.validation?.notAfter, { values, today: fmt.todayIso() }) ?? undefined;
      const min = resolveDateLimit(def.validation?.notBefore, { values, today: fmt.todayIso() }) ?? undefined;
      return (
        <div className="stack-sm">
          <DatePicker {...aria} withTime={def.type === 'datetime'} value={str || null} onChange={onChange} min={min} max={max} disabled={common.disabled} />
          {calendar === 'ethiopic' && str && <span className="field__help">{fmt.date(str)}</span>}
        </div>
      );
    }
    case 'daterange': {
      const range = (value as { from?: string | null; to?: string | null } | null) ?? {};
      const max = resolveDateLimit(def.validation?.notAfter, { values, today: fmt.todayIso() }) ?? undefined;
      return (
        <div className="grid-2">
          <label className="field">
            <span className="field__label">{t('common.from')}</span>
            <DatePicker id={`${aria.id}-from`} value={range.from ?? null} max={range.to ?? max} onChange={(v) => onChange({ ...range, from: v })} disabled={common.disabled} aria-invalid={aria['aria-invalid']} />
          </label>
          <label className="field">
            <span className="field__label">{t('common.to')}</span>
            <DatePicker id={`${aria.id}-to`} value={range.to ?? null} min={range.from ?? undefined} max={max} onChange={(v) => onChange({ ...range, to: v })} disabled={common.disabled} aria-invalid={aria['aria-invalid']} />
          </label>
        </div>
      );
    }
    case 'localized': {
      const map = (value as Record<string, string> | null) ?? {};
      const languages = def.languages ?? [];
      return (
        <div className="stack-sm">
          {languages.map((lang, idx) => (
            <label key={lang.code} className="field">
              <span className="field__help">{lang.label}</span>
              <TextInput
                id={idx === 0 ? aria.id : `${aria.id}-${lang.code}`}
                lang={lang.code}
                value={map[lang.code] ?? ''}
                maxLength={def.maxLength ?? undefined}
                disabled={common.disabled}
                aria-invalid={idx === 0 ? aria['aria-invalid'] : undefined}
                onChange={(e) => onChange({ ...map, [lang.code]: e.target.value })}
              />
            </label>
          ))}
        </div>
      );
    }
    case 'select':
    case 'multiselect':
    case 'radio':
      return (
        <SelectField
          def={def}
          value={value}
          onChange={onChange}
          aria={aria}
          parentValue={def.options?.dependsOn ? values[def.options.dependsOn] : undefined}
          parentLabel={parentDef?.label}
          lookupScope={lookupScope}
          disabled={disabled}
          onOptions={onOptions}
        />
      );
    case 'file':
      return <span className="text-muted">—</span>;
    case 'text':
    default:
      return (
        <TextInput
          {...common}
          type="text"
          autoComplete={def.autoComplete}
          value={str}
          placeholder={def.placeholder ?? undefined}
          onChange={(e) => onChange(e.target.value)}
        />
      );
  }
}
