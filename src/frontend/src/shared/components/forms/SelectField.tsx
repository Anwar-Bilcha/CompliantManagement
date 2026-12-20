import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Option } from '../../../core/api/contracts';
import type { ControlAria } from '../../../design-system/components/forms/FormField';
import { CheckboxGroup, NativeSelect, RadioGroup } from '../../../design-system/components/forms/controls';
import { Combobox } from '../../../design-system/components/forms/Combobox';
import { useLookup } from '../../hooks/useLookup';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import type { UiFieldDefinition } from '../../validation/engine';

export interface SelectFieldProps {
  def: UiFieldDefinition;
  value: unknown;
  onChange: (value: unknown) => void;
  aria: ControlAria;
  parentValue?: unknown;
  parentLabel?: string;
  lookupScope?: 'public' | 'staff';
  disabled?: boolean;
  /** Reports the currently authorized option values so validation can reject anything else. */
  onOptions?: (key: string, values: string[]) => void;
}

const MAX_CHECKBOX_OPTIONS = 12;

/**
 * Controlled categorical selection (spec §5.1–5.3). Options always come from authorized
 * reference data or a fixed set defined by the screen; there is no free-text path.
 */
export function SelectField({ def, value, onChange, aria, parentValue, parentLabel, lookupScope = 'staff', disabled, onOptions }: SelectFieldProps) {
  const { t } = useTranslation();
  const source = def.options;
  const searchable = !!source?.searchable;
  const dependsOn = source?.dependsOn;
  const parent = dependsOn ? (parentValue === undefined || parentValue === null || parentValue === '' ? null : String(parentValue)) : null;
  const waitingForParent = !!dependsOn && !parent;
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);

  const lookup = useLookup({
    list: source?.list ?? '',
    parent,
    role: source?.role,
    unitTypes: source?.unitTypes,
    search: searchable ? debouncedSearch : undefined,
    scope: source?.public ? 'public' : lookupScope,
    enabled: !!source?.list && !def.staticOptions && !waitingForParent,
    pageSize: searchable ? 50 : 200,
  });

  const options: Option[] = def.staticOptions ?? lookup.options;
  const loading = !def.staticOptions && lookup.isLoading;

  // Register the authorized option set and drop selections that are no longer valid (spec §5.3).
  useEffect(() => {
    if (loading || searchable) return;
    const allowed = options.map((o) => o.value);
    onOptions?.(def.key, allowed);
    if (def.type === 'multiselect') {
      const current = Array.isArray(value) ? (value as string[]) : [];
      const kept = current.filter((v) => allowed.includes(v));
      if (kept.length !== current.length) onChange(kept);
    } else if (value !== null && value !== undefined && value !== '' && !allowed.includes(String(value)) && !lookup.isError) {
      onChange(null);
    }
  }, [loading, options, searchable, def.key]); // intentionally keyed on the option set only

  const disabledState = disabled || def.readOnly || waitingForParent;
  const placeholder = waitingForParent && parentLabel ? t('common.selectParentFirst', { parent: parentLabel }) : loading ? t('common.loadingOptions') : undefined;

  if (def.type === 'radio' && !searchable) {
    return <RadioGroup name={aria.id} options={options} value={value as string | null} onChange={onChange} disabled={disabledState} describedBy={aria['aria-describedby']} />;
  }

  if (def.type === 'multiselect') {
    const current = Array.isArray(value) ? (value as string[]) : [];
    if (!searchable && options.length <= MAX_CHECKBOX_OPTIONS && !loading) {
      return <CheckboxGroup options={options} values={current} onChange={onChange} disabled={disabledState} describedBy={aria['aria-describedby']} />;
    }
    return (
      <Combobox
        multiple
        {...aria}
        options={options}
        value={current}
        onChange={onChange}
        loading={loading}
        onSearch={searchable ? setSearch : undefined}
        disabled={disabledState}
        placeholder={placeholder}
      />
    );
  }

  if (searchable) {
    return (
      <Combobox
        {...aria}
        options={options}
        value={(value as string | null) ?? null}
        onChange={onChange}
        loading={loading}
        onSearch={setSearch}
        disabled={disabledState}
        placeholder={placeholder}
      />
    );
  }

  return (
    <NativeSelect
      {...aria}
      options={options}
      value={value === null || value === undefined ? null : String(value)}
      onChange={onChange}
      disabled={disabledState || loading}
      placeholder={placeholder}
    />
  );
}
