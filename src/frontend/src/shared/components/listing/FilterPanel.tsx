import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { X } from 'lucide-react';
import type { Option } from '../../../core/api/contracts';
import { Button } from '../../../design-system/components/Button';
import { FormBuilder } from '../forms/FormBuilder';
import type { UiFieldDefinition } from '../../validation/engine';
import { useLookup } from '../../hooks/useLookup';
import { useFormatters } from '../../../core/localization/format';

export interface ListingFilter {
  key: string;
  label: string;
  type: 'select' | 'boolean' | 'daterange';
  /** Lookup list for select filters (controlled values only — spec §7.5). */
  list?: string;
  role?: string;
  dependsOn?: string;
  searchable?: boolean;
  options?: Option[];
  /** For daterange: the two query parameter names. */
  fromKey?: string;
  toKey?: string;
}

export function filterParamKeys(filters: ListingFilter[]): string[] {
  return filters.flatMap((f) => (f.type === 'daterange' ? [f.fromKey ?? `${f.key}From`, f.toKey ?? `${f.key}To`] : [f.key]));
}

function toFieldDef(filter: ListingFilter): UiFieldDefinition {
  if (filter.type === 'boolean') return { key: filter.key, type: 'checkbox', label: filter.label, required: false };
  if (filter.type === 'daterange') return { key: filter.key, type: 'daterange', label: filter.label, required: false };
  return {
    key: filter.key,
    type: 'select',
    label: filter.label,
    required: false,
    staticOptions: filter.options ?? null,
    options: filter.list ? { list: filter.list, role: filter.role ?? null, dependsOn: filter.dependsOn ?? null, searchable: filter.searchable } : null,
  };
}

export function FilterPanel({ id, filters, values, onChange, onReset }: {
  id: string;
  filters: ListingFilter[];
  values: Record<string, string>;
  onChange: (key: string, value: string | null) => void;
  onReset: () => void;
}) {
  const { t } = useTranslation();
  const defs = useMemo(() => filters.map(toFieldDef), [filters]);
  const formValues = useMemo(() => {
    const v: Record<string, unknown> = {};
    for (const f of filters) {
      if (f.type === 'daterange') v[f.key] = { from: values[f.fromKey ?? `${f.key}From`] ?? null, to: values[f.toKey ?? `${f.key}To`] ?? null };
      else if (f.type === 'boolean') v[f.key] = values[f.key] === 'true';
      else v[f.key] = values[f.key] ?? null;
    }
    return v;
  }, [filters, values]);

  const handle = (key: string, value: unknown) => {
    const filter = filters.find((f) => f.key === key);
    if (!filter) return;
    if (filter.type === 'daterange') {
      const r = (value as { from?: string | null; to?: string | null }) ?? {};
      onChange(filter.fromKey ?? `${key}From`, r.from ?? null);
      onChange(filter.toKey ?? `${key}To`, r.to ?? null);
    } else if (filter.type === 'boolean') {
      onChange(key, value === true ? 'true' : null);
    } else {
      onChange(key, (value as string | null) ?? null);
    }
  };

  return (
    <div className="filter-panel" id={id} role="group" aria-label={t('listing.filters')}>
      {defs.map((def) => (
        <FormBuilder key={def.key} fields={[def]} values={formValues} onChange={handle} scope={{}} idPrefix={`${id}-`} />
      ))}
      <div className="filter-panel__footer">
        <Button variant="ghost" onClick={onReset}>{t('listing.resetFilters')}</Button>
      </div>
    </div>
  );
}

function SelectChipLabel({ filter, value }: { filter: ListingFilter; value: string }) {
  const lookup = useLookup({ list: filter.list ?? '', role: filter.role, enabled: !!filter.list && !filter.options });
  const options = filter.options ?? lookup.options;
  return <>{options.find((o) => o.value === value)?.label ?? value}</>;
}

/** Visible list of active filters, each removable (spec §7.5 "view active filters"). */
export function ActiveFilters({ filters, values, search, onRemove, onClearSearch, onReset }: {
  filters: ListingFilter[];
  values: Record<string, string>;
  search: string;
  onRemove: (keys: string[]) => void;
  onClearSearch: () => void;
  onReset: () => void;
}) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const chips: { key: string; label: React.ReactNode; name: string; keys: string[] }[] = [];
  if (search) chips.push({ key: 'search', name: t('listing.search'), label: `“${search}”`, keys: [] });
  for (const f of filters) {
    if (f.type === 'daterange') {
      const fromKey = f.fromKey ?? `${f.key}From`;
      const toKey = f.toKey ?? `${f.key}To`;
      if (values[fromKey] || values[toKey]) {
        chips.push({ key: f.key, name: f.label, keys: [fromKey, toKey], label: t('listing.dateRange', { from: values[fromKey] ? fmt.date(values[fromKey]) : '…', to: values[toKey] ? fmt.date(values[toKey]) : '…' }) });
      }
    } else if (values[f.key]) {
      chips.push({ key: f.key, name: f.label, keys: [f.key], label: f.type === 'boolean' ? t('listing.yes') : <SelectChipLabel filter={f} value={values[f.key]} /> });
    }
  }
  if (!chips.length) return null;
  return (
    <div className="active-filters">
      <span className="text-small text-muted">{t('listing.activeFilters')}:</span>
      <ul className="chips" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {chips.map((chip) => (
          <li key={chip.key} className="chip">
            <span>
              {chip.name}: {chip.label}
            </span>
            <button type="button" onClick={() => (chip.key === 'search' ? onClearSearch() : onRemove(chip.keys))} aria-label={t('listing.removeFilter', { name: chip.name })}>
              <X size={14} aria-hidden="true" />
            </button>
          </li>
        ))}
      </ul>
      <Button variant="link" size="sm" onClick={onReset}>{t('listing.resetFilters')}</Button>
    </div>
  );
}
