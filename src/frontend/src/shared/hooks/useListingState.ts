import { useCallback, useMemo } from 'react';
import { useSearchParams } from 'react-router';
import type { QueryParams } from '../../core/api/client';

export interface SortSpec { field: string; direction: 'asc' | 'desc' }

export function parseSort(value: string | null | undefined): SortSpec[] {
  if (!value) return [];
  return value
    .split(',')
    .map((part) => {
      const [field, dir] = part.split(':');
      return { field: field.trim(), direction: dir === 'desc' ? 'desc' : 'asc' } as SortSpec;
    })
    .filter((s) => s.field);
}

export function formatSort(sort: SortSpec[]): string {
  return sort.map((s) => `${s.field}:${s.direction}`).join(',');
}

/**
 * Listing state (search, filters, multi-sort, page, page size) lives in the URL so it survives
 * navigation to a detail page and back, deep links and refreshes (spec §9.4).
 */
export function useListingState({ filterKeys, defaultSort, defaultPageSize }: { filterKeys: string[]; defaultSort?: string; defaultPageSize: number }) {
  const [params, setParams] = useSearchParams();

  const search = params.get('search') ?? '';
  const sortRaw = params.get('sort') ?? defaultSort ?? '';
  const sort = useMemo(() => parseSort(sortRaw), [sortRaw]);
  const page = Math.max(1, Number(params.get('page')) || 1);
  const pageSize = Number(params.get('pageSize')) || defaultPageSize;
  const filterKeyString = filterKeys.join('|');
  const filters = useMemo(() => {
    const result: Record<string, string> = {};
    for (const key of filterKeyString.split('|')) {
      const v = params.get(key);
      if (key && v) result[key] = v;
    }
    return result;
  }, [params, filterKeyString]);

  const update = useCallback(
    (mutate: (p: URLSearchParams) => void, resetPage = true) => {
      setParams(
        (prev) => {
          const next = new URLSearchParams(prev);
          mutate(next);
          if (resetPage) next.delete('page');
          return next;
        },
        { replace: true },
      );
    },
    [setParams],
  );

  const setSearch = useCallback((value: string) => update((p) => (value ? p.set('search', value) : p.delete('search'))), [update]);
  const setSort = useCallback((next: SortSpec[]) => update((p) => (next.length ? p.set('sort', formatSort(next)) : p.set('sort', ''))), [update]);
  const setPage = useCallback((value: number) => update((p) => (value > 1 ? p.set('page', String(value)) : p.delete('page')), false), [update]);
  const setPageSize = useCallback((value: number) => update((p) => p.set('pageSize', String(value))), [update]);
  const setFilter = useCallback((key: string, value: string | null) => update((p) => (value ? p.set(key, value) : p.delete(key))), [update]);
  const resetFilters = useCallback(
    () =>
      update((p) => {
        for (const key of filterKeyString.split('|')) if (key) p.delete(key);
        p.delete('search');
      }),
    [update, filterKeyString],
  );

  const queryParams: QueryParams = useMemo(
    () => ({ ...filters, search: search || undefined, sort: sort.length ? formatSort(sort) : undefined, page, pageSize }),
    [filters, search, sort, page, pageSize],
  );

  return { search, sort, page, pageSize, filters, setSearch, setSort, setPage, setPageSize, setFilter, resetFilters, queryParams };
}
