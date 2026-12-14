import type { ReactNode } from 'react';
import { render } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router';
import { vi } from 'vitest';
import { TenantProvider } from '../core/configuration/TenantProvider';
import { LocaleProvider } from '../core/localization/LocaleProvider';
import type { PublicTenantProfile } from '../core/api/contracts';

export const TEST_TENANT: PublicTenantProfile = {
  tenantId: 'test-tenant',
  name: 'Test Institution',
  shortName: 'Test',
  defaultLanguage: 'en',
  languages: [{ code: 'en', name: 'English', nativeName: 'English', direction: 'ltr', script: 'Latn', locale: 'en-GB', uiFallback: [] }],
  calendar: 'gregory',
  timezone: 'UTC',
  branding: {
    logoUrl: null,
    faviconUrl: null,
    primaryColor: '#0b5a8c',
    secondaryColor: '#1f6f50',
    accentColor: '#a8741a',
    fontFamily: null,
    headerTitle: 'Test',
    headerSubtitle: null,
    footerText: null,
    loginTitle: null,
    loginMessage: null,
    contact: { address: null, phone: null, email: null, website: null },
  },
  publicPortal: { enabled: true, anonymousSubmission: true, confidentialSubmission: true, citizenRegistration: false, tracking: true, introText: null },
  terminology: {},
  configurationVersion: 1,
};

export type Route = (url: URL, init?: RequestInit) => unknown | undefined;

/** Installs a fetch mock that answers JSON by URL; unmatched requests return 404. */
export function mockFetch(route: Route) {
  const fn = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(typeof input === 'string' ? input : input.toString(), 'http://localhost');
    if (url.pathname === '/api/v1/public/tenant') return json(TEST_TENANT);
    const body = route(url, init);
    if (body === undefined) return json({ title: 'Not found', status: 404 }, 404);
    return json(body);
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

export function renderWithProviders(ui: ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <TenantProvider>
          <LocaleProvider>{ui}</LocaleProvider>
        </TenantProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}
