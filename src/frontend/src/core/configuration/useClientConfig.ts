import { useEffect } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { ClientConfiguration, PriorityRef, StatusRef } from '../api/contracts';
import { useAuth } from '../auth/AuthProvider';
import { useTenant } from './TenantProvider';
import { applyTerminology } from '../localization/i18n';

/** Authorized tenant configuration for the signed-in user (navigation, statuses, listing settings…). */
export function useClientConfig() {
  const { user, status } = useAuth();
  const { tenantId } = useTenant();
  const { i18n } = useTranslation();
  const enabled = status === 'authenticated' && !!user && !user.isPlatformAdmin;
  const query = useQuery({
    queryKey: ['client-config', tenantId, user?.id],
    queryFn: () => api.get<ClientConfiguration>('/config/client'),
    enabled,
    staleTime: 5 * 60_000,
  });
  useEffect(() => {
    if (query.data) applyTerminology(i18n.language, query.data.terminology);
  }, [query.data, i18n.language]);
  return query;
}

export function useStatusLookup(): (code: string) => StatusRef | undefined {
  const { data } = useClientConfig();
  return (code: string) => data?.statuses.find((s) => s.code === code);
}

export function usePriorities(): PriorityRef[] {
  return useClientConfig().data?.priorities ?? [];
}

export function useHasModule(): (module: string) => boolean {
  const { data } = useClientConfig();
  return (module: string) => !data || data.modules.includes(module);
}
