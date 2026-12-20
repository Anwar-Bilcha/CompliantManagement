import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../../core/api/client';
import type { Option, PagedResult } from '../../core/api/contracts';

export interface LookupParams {
  list: string;
  parent?: string | null;
  role?: string | null;
  /** organization-units only: offer units of these types (e.g. branch-office). */
  unitTypes?: readonly string[] | null;
  search?: string;
  scope?: 'public' | 'staff';
  enabled?: boolean;
  pageSize?: number;
}

/**
 * Loads controlled options from authorized reference data (spec §5.1–5.3). Non-sensitive reference
 * data is cached in memory for a few minutes (spec §18) — never persisted.
 */
export function useLookup({ list, parent, role, unitTypes, search, scope = 'staff', enabled = true, pageSize = 200 }: LookupParams) {
  const path = scope === 'public' ? `/public/lookups/${encodeURIComponent(list)}` : `/lookups/${encodeURIComponent(list)}`;
  const types = unitTypes?.length ? unitTypes.join(',') : null;
  const query = useQuery({
    queryKey: ['lookup', scope, list, parent ?? null, role ?? null, search ?? '', ...(types ? [types] : [])],
    queryFn: () => api.get<PagedResult<Option>>(path, { parent: parent ?? undefined, role: role ?? undefined, types: types ?? undefined, search: search || undefined, page: 1, pageSize }),
    enabled: enabled && !!list,
    staleTime: 5 * 60_000,
    placeholderData: keepPreviousData,
  });
  return { options: query.data?.items ?? [], isLoading: (query.isPending || query.isPlaceholderData) && enabled, isError: query.isError, refetch: query.refetch };
}
