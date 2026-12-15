import { afterEach, describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import axe from 'axe-core';
import { MemoryRouter, Route, Routes } from 'react-router';
import { render } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ToastProvider } from '../core/notifications/ToastProvider';
import { TenantProvider } from '../core/configuration/TenantProvider';
import { LocaleProvider } from '../core/localization/LocaleProvider';
import { AuthProvider } from '../core/auth/AuthProvider';
import { LoginPage } from '../features/auth/LoginPage';
import { SecurityPage } from '../features/account/SecurityPage';
import { VerifyDocumentPage } from '../features/public-portal/VerifyDocumentPage';
import { mockFetch } from './utils';

/** Automated accessibility checks (axe-core, WCAG 2.x A/AA rules). Colour contrast cannot be computed in jsdom and is checked in the browser. */
async function expectNoViolations(container: HTMLElement) {
  const result = await axe.run(container, {
    runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
    rules: { 'color-contrast': { enabled: false } },
  });
  expect(result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([]);
}

function renderAt(path: string, routePath: string, element: React.ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <TenantProvider>
          <LocaleProvider>
            <AuthProvider>
              <ToastProvider>
                <main>
                  <Routes>
                    <Route path={routePath} element={element} />
                  </Routes>
                </main>
              </ToastProvider>
            </AuthProvider>
          </LocaleProvider>
        </TenantProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('accessibility', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('the sign-in page has no detectable violations', async () => {
    mockFetch(() => undefined);
    const { container } = renderAt('/login', '/login', <LoginPage />);
    await screen.findByLabelText(/User name/);
    await expectNoViolations(container);
  });

  it('the account security page has no detectable violations', async () => {
    mockFetch((url) =>
      url.pathname === '/api/v1/me/mfa'
        ? { enabled: true, method: 'totp', required: false, enrolledAt: '2026-12-16T08:00:00Z', recoveryCodesRemaining: 9, availableMethods: ['totp', 'email'], emailHint: 'm•••@example.org', phoneHint: '' }
        : undefined,
    );
    const { container } = renderAt('/account/security', '/account/security', <SecurityPage />);
    await screen.findByText(/9 recovery codes left/);
    await expectNoViolations(container);
  });

  it('the public document check has no detectable violations', async () => {
    mockFetch((url) =>
      url.pathname.startsWith('/api/v1/public/documents/verify/')
        ? { found: true, valid: false, title: 'Registration receipt', referenceNumber: 'HRAG-2026-AD-00001', institution: 'Test Institution', issuedAt: '2026-12-16T08:00:00Z', revokedAt: '2026-12-16T09:00:00Z', revokedReason: 'Wrong date', sha256: 'ab'.repeat(32) }
        : undefined,
    );
    const { container } = renderAt('/verify/ABCD-EFGH-JKLM', '/verify/:code', <VerifyDocumentPage />);
    await screen.findByText('Revoked document');
    await expectNoViolations(container);
  });
});
