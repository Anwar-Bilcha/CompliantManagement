import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, Columns3, Funnel } from 'lucide-react';
import { api, type QueryParams } from '../../../core/api/client';
import type { PagedResult } from '../../../core/api/contracts';
import { useAuth } from '../../../core/auth/AuthProvider';
import { useClientConfig } from '../../../core/configuration/useClientConfig';
import { describeError } from '../../../core/error-handling/errors';
import { Button } from '../../../design-system/components/Button';
import { Menu } from '../../../design-system/components/Menu';
import { EmptyState, ErrorState, LoadingState } from '../../../design-system/patterns/States';
import { useListingState, type SortSpec } from '../../hooks/useListingState';
import { useMediaQuery } from '../../hooks/useMediaQuery';
import { mediaUp } from '../../../design-system/tokens/breakpoints';
import { ActiveFilters, FilterPanel, filterParamKeys, type ListingFilter } from './FilterPanel';
import { DataTable, type ListingColumn, type RowAction } from './DataTable';
import { ExportMenu } from './ExportMenu';
import { PageSizeSelector, Pagination } from './Pagination';
import { SearchBar } from './SearchBar';
import { useRememberListingUrl } from '../../hooks/useReturnPath';

export interface StandardListingProps<T> {
  /** Stable identifier (used for element ids and column-visibility preference). */
  id: string;
  endpoint: string;
  /** Export endpoint; null disables export for listings where it is not applicable. */
  exportEndpoint?: string | null;
  columns: ListingColumn<T>[];
  filters?: ListingFilter[];
  rowKey: (row: T) => string;
  rowLink?: (row: T) => string;
  rowLabel?: (row: T) => string;
  rowActions?: RowAction<T>[];
  defaultSort?: string;
  /** Fixed parameters added to every request (e.g. task scope). */
  extraParams?: QueryParams;
  searchPlaceholder?: string;
  caption: string;
  emptyMessage?: ReactNode;
  emptyAction?: ReactNode;
  /** Content rendered above the toolbar (e.g. scope tabs). */
  header?: ReactNode;
  /** Receives the loaded page (e.g. to show unread counts). */
  onData?: (data: PagedResult<T>) => void;
}

const COLUMN_PREF_PREFIX = 'gcmp.columns.';

/**
 * The one listing implementation used by every listing page (spec §7, §20):
 * search, filters with active-filter chips, column visibility, multi-column server sorting,
 * server pagination with page sizing, PDF/XLSX export, and empty / loading / error states.
 */
export function StandardListing<T>(props: StandardListingProps<T>) {
  const { id, endpoint, exportEndpoint, columns, filters = [], rowKey, rowLink, rowLabel, rowActions, defaultSort, extraParams, searchPlaceholder, caption, emptyMessage, emptyAction, header, onData } = props;
  const { t } = useTranslation();
  const { user, updatePreferences } = useAuth();
  const { data: config } = useClientConfig();
  const wide = useMediaQuery(mediaUp('md'));
  const listing = config?.listing ?? { pageSizeOptions: [10, 25, 50, 100], defaultPageSize: 25, maxPageSize: 100 };
  const defaultPageSize = Math.min(user?.preferredPageSize ?? listing.defaultPageSize, listing.maxPageSize);

  const state = useListingState({ filterKeys: filterParamKeys(filters), defaultSort, defaultPageSize });
  useRememberListingUrl();
  const [showFilters, setShowFilters] = useState(() => Object.keys(state.filters).length > 0);

  const [hidden, setHidden] = useState<string[]>(() => {
    try {
      const stored = localStorage.getItem(COLUMN_PREF_PREFIX + id);
      if (stored) return JSON.parse(stored) as string[];
    } catch {
      /* ignore */
    }
    return columns.filter((c) => c.defaultHidden).map((c) => c.key);
  });
  useEffect(() => {
    try {
      localStorage.setItem(COLUMN_PREF_PREFIX + id, JSON.stringify(hidden));
    } catch {
      /* ignore */
    }
  }, [hidden, id]);

  const visibleColumns = useMemo(() => columns.filter((c) => c.primary || !hidden.includes(c.key)), [columns, hidden]);
  const params: QueryParams = useMemo(() => ({ ...extraParams, ...state.queryParams }), [extraParams, state.queryParams]);

  const query = useQuery({
    queryKey: ['listing', endpoint, params],
    queryFn: () => api.get<PagedResult<T>>(endpoint, params),
    placeholderData: keepPreviousData,
  });

  useEffect(() => {
    if (query.data) onData?.(query.data);
  }, [query.data, onData]);

  // Keep the page within range when the result set shrinks.
  useEffect(() => {
    if (query.data && query.data.totalPages > 0 && state.page > query.data.totalPages) state.setPage(query.data.totalPages);
  }, [query.data, state]);

  const sortable = columns.filter((c) => c.sortKey);
  const primarySort: SortSpec | undefined = state.sort[0];
  const filterCount = Object.keys(state.filters).length;
  const hasCriteria = filterCount > 0 || !!state.search;

  const changePageSize = (size: number) => {
    state.setPageSize(size);
    void updatePreferences({ preferredPageSize: size });
  };

  return (
    <section className="listing" aria-label={caption}>
      {header}
      <div className="listing-toolbar">
        <SearchBar id={`${id}-search`} value={state.search} onChange={state.setSearch} placeholder={searchPlaceholder} />
        <div className="listing-toolbar__actions">
          {filters.length > 0 && (
            <Button
              variant="secondary"
              icon={<Funnel size={18} aria-hidden="true" />}
              aria-expanded={showFilters}
              aria-controls={`${id}-filters`}
              onClick={() => setShowFilters((s) => !s)}
            >
              {t('listing.filters')}
              {filterCount > 0 && <span className="count-badge" style={{ background: 'var(--brand-primary)' }}>{filterCount}</span>}
            </Button>
          )}
          {wide && columns.length > 3 && (
            <Menu
              label={t('listing.columnVisibility')}
              trigger={(p) => (
                <Button {...p} variant="secondary" icon={<Columns3 size={18} aria-hidden="true" />}>
                  {t('listing.columns')}
                </Button>
              )}
              items={columns
                .filter((c) => !c.primary)
                .map((c) => ({
                  key: c.key,
                  label: c.header,
                  checked: !hidden.includes(c.key),
                  keepOpen: true,
                  onSelect: () => setHidden((h) => (h.includes(c.key) ? h.filter((k) => k !== c.key) : [...h, c.key])),
                }))}
            />
          )}
          {!wide && sortable.length > 0 && (
            <span className="cluster">
              <label className="visually-hidden" htmlFor={`${id}-sort`}>{t('listing.sortBy')}</label>
              <select
                id={`${id}-sort`}
                className="select"
                style={{ inlineSize: 'auto' }}
                value={primarySort?.field ?? ''}
                onChange={(e) => state.setSort(e.target.value ? [{ field: e.target.value, direction: primarySort?.direction ?? 'asc' }] : [])}
              >
                <option value="">{t('listing.sortBy')}</option>
                {sortable.map((c) => (
                  <option key={c.key} value={c.sortKey}>{c.header}</option>
                ))}
              </select>
              {primarySort && (
                <Button
                  variant="secondary"
                  iconOnly
                  aria-label={`${t('listing.sortDirection')}: ${primarySort.direction === 'asc' ? t('listing.sortAscending') : t('listing.sortDescending')}`}
                  icon={primarySort.direction === 'asc' ? <ArrowUp size={18} aria-hidden="true" /> : <ArrowDown size={18} aria-hidden="true" />}
                  onClick={() => state.setSort([{ field: primarySort.field, direction: primarySort.direction === 'asc' ? 'desc' : 'asc' }, ...state.sort.slice(1)])}
                />
              )}
            </span>
          )}
          {exportEndpoint && <ExportMenu endpoint={exportEndpoint} params={params} disabled={!query.data?.totalCount} />}
        </div>
      </div>

      {showFilters && filters.length > 0 && (
        <FilterPanel id={`${id}-filters`} filters={filters} values={state.filters} onChange={state.setFilter} onReset={state.resetFilters} />
      )}
      <ActiveFilters
        filters={filters}
        values={state.filters}
        search={state.search}
        onRemove={(keys) => keys.forEach((k) => state.setFilter(k, null))}
        onClearSearch={() => state.setSearch('')}
        onReset={state.resetFilters}
      />

      <div aria-busy={query.isFetching} aria-live="polite">
        {query.isPending ? (
          <LoadingState rows={6} />
        ) : query.isError ? (
          <ErrorState message={describeError(query.error, t)} onRetry={() => void query.refetch()} />
        ) : query.data.items.length === 0 ? (
          <EmptyState title={hasCriteria ? t('listing.emptyFiltered') : t('listing.empty')} message={hasCriteria ? undefined : emptyMessage} action={hasCriteria ? <Button onClick={state.resetFilters}>{t('listing.resetFilters')}</Button> : emptyAction} />
        ) : (
          <DataTable
            rows={query.data.items}
            columns={visibleColumns}
            rowKey={rowKey}
            rowLink={rowLink}
            rowLabel={rowLabel}
            rowActions={rowActions}
            sort={state.sort}
            onSort={state.setSort}
            compact={!wide}
            caption={caption}
          />
        )}
      </div>

      {query.data && query.data.totalCount > 0 && (
        <Pagination page={query.data.page} totalPages={query.data.totalPages} totalCount={query.data.totalCount} onPage={state.setPage}>
          <PageSizeSelector value={state.pageSize} options={listing.pageSizeOptions} onChange={changePageSize} />
        </Pagination>
      )}
    </section>
  );
}
