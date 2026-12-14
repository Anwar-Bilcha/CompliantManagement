import type { ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ApiError, NetworkError } from '../../core/api/client';
import { AuthProvider } from '../../core/auth/AuthProvider';
import { TenantProvider } from '../../core/configuration/TenantProvider';
import { LocaleProvider } from '../../core/localization/LocaleProvider';
import { ToastProvider } from '../../core/notifications/ToastProvider';

export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: false,
        // Never retry client errors (validation, permission, not found); retry transient failures once.
        retry: (count, error) => {
          if (error instanceof ApiError && error.status < 500 && error.status !== 408 && error.status !== 429) return false;
          if (error instanceof NetworkError && error.offline) return false;
          return count < 1;
        },
      },
      mutations: { retry: false },
    },
  });
}

/** Provider order: data cache → tenant context → locale → authentication → feedback. */
export function AppProviders({ client, children }: { client: QueryClient; children: ReactNode }) {
  return (
    <QueryClientProvider client={client}>
      <TenantProvider>
        <LocaleProvider>
          <AuthProvider>
            <ToastProvider>{children}</ToastProvider>
          </AuthProvider>
        </LocaleProvider>
      </TenantProvider>
    </QueryClientProvider>
  );
}
