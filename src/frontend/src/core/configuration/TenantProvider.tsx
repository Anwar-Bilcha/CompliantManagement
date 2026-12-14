import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, configureApi } from '../api/client';
import type { PublicTenantProfile } from '../api/contracts';
import { applyBranding } from './theme';
import { applyLanguageFallbacks, applyTerminology } from '../localization/i18n';

export const TENANT_STORAGE_KEY = 'gcmp.tenant';

interface TenantContextValue {
  tenantId: string | null;
  profile: PublicTenantProfile | undefined;
  isLoading: boolean;
  isError: boolean;
  error: unknown;
  retry: () => void;
}

const TenantContext = createContext<TenantContextValue | null>(null);

/** Resolution order (spec §9.3 / §3.3): ?tenant= query parameter → session storage → backend resolution by host. */
export function resolveInitialTenant(): string | null {
  try {
    const fromUrl = new URLSearchParams(window.location.search).get('tenant');
    if (fromUrl && /^[a-z0-9-]{2,64}$/.test(fromUrl)) {
      sessionStorage.setItem(TENANT_STORAGE_KEY, fromUrl);
      return fromUrl;
    }
    return sessionStorage.getItem(TENANT_STORAGE_KEY);
  } catch {
    return null;
  }
}

export function TenantProvider({ children }: { children: ReactNode }) {
  const { i18n } = useTranslation();
  const queryClient = useQueryClient();
  const [tenantId, setTenantId] = useState<string | null>(resolveInitialTenant);

  // Synchronously keep the API client aware of the tenant so child queries carry X-Tenant-Id.
  configureApi({ tenantId });

  const language = i18n.language;
  const query = useQuery({
    queryKey: ['public-tenant', tenantId, language],
    queryFn: () => api.get<PublicTenantProfile>('/public/tenant', undefined, { auth: false }),
    staleTime: 5 * 60_000,
    placeholderData: keepPreviousData,
    retry: 1,
  });

  const profile = query.data;

  useEffect(() => {
    if (profile && profile.tenantId !== tenantId) {
      queryClient.setQueryData(['public-tenant', profile.tenantId, language], profile);
      try {
        sessionStorage.setItem(TENANT_STORAGE_KEY, profile.tenantId);
      } catch {
        /* ignore */
      }
      configureApi({ tenantId: profile.tenantId });
      setTenantId(profile.tenantId);
    }
  }, [profile, tenantId, queryClient, language]);

  useEffect(() => {
    if (!profile) return;
    applyBranding(profile);
    applyLanguageFallbacks(profile.languages);
    applyTerminology(language, profile.terminology);
  }, [profile, language]);

  const value = useMemo<TenantContextValue>(
    () => ({
      tenantId,
      profile,
      isLoading: query.isPending,
      isError: query.isError && !profile,
      error: query.error,
      retry: () => void query.refetch(),
    }),
    [tenantId, profile, query.isPending, query.isError, query.error, query],
  );

  return <TenantContext.Provider value={value}>{children}</TenantContext.Provider>;
}

export function useTenant(): TenantContextValue {
  const ctx = useContext(TenantContext);
  if (!ctx) throw new Error('useTenant must be used inside TenantProvider');
  return ctx;
}
