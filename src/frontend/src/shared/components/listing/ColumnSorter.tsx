import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import type { SortSpec } from '../../hooks/useListingState';

/** Toggles a column's sort. Click = sort by this column only; Shift+click = add to a multi-column sort. */
export function nextSort(current: SortSpec[], field: string, multi: boolean): SortSpec[] {
  const existing = current.find((s) => s.field === field);
  if (!multi) {
    if (!existing) return [{ field, direction: 'asc' }];
    if (existing.direction === 'asc') return [{ field, direction: 'desc' }];
    return [];
  }
  if (!existing) return [...current, { field, direction: 'asc' }];
  if (existing.direction === 'asc') return current.map((s) => (s.field === field ? { ...s, direction: 'desc' } : s));
  return current.filter((s) => s.field !== field);
}

export function ColumnSorter({ label, field, sort, onSort }: { label: string; field: string; sort: SortSpec[]; onSort: (next: SortSpec[]) => void }) {
  const { t } = useTranslation();
  const index = sort.findIndex((s) => s.field === field);
  const spec = index >= 0 ? sort[index] : undefined;
  const Icon = !spec ? ArrowUpDown : spec.direction === 'asc' ? ArrowUp : ArrowDown;
  return (
    <button
      type="button"
      className="sort-button"
      onClick={(e) => onSort(nextSort(sort, field, e.shiftKey))}
      title={t('listing.sortHint')}
    >
      <span>{label}</span>
      <Icon size={14} aria-hidden="true" />
      {spec && sort.length > 1 && <span className="sort-button__index">{index + 1}</span>}
      {spec && <span className="visually-hidden">, {spec.direction === 'asc' ? t('listing.sortedAsc') : t('listing.sortedDesc')}</span>}
    </button>
  );
}

export function ariaSort(sort: SortSpec[], field?: string): 'ascending' | 'descending' | 'none' | undefined {
  if (!field) return undefined;
  const spec = sort.find((s) => s.field === field);
  return spec ? (spec.direction === 'asc' ? 'ascending' : 'descending') : 'none';
}
