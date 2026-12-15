import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AuthProvider } from '../../core/auth/AuthProvider';
import { TenantProvider } from '../../core/configuration/TenantProvider';
import { LocaleProvider } from '../../core/localization/LocaleProvider';
import type { CurrentUser, MfaChallenge } from '../../core/api/contracts';
import { mockFetch } from '../../test/utils';
import { LoginPage } from './LoginPage';

const user: CurrentUser = {
  id: 'u1', userName: 'investigator2', fullName: 'Meron Alemu', email: null, phone: null, tenantId: 'test-tenant', isPlatformAdmin: false,
  preferredLanguage: 'en', preferredPageSize: null, roles: [], permissions: [], unit: null,
};

const challenge = (setupRequired: boolean): MfaChallenge => ({
  mfaRequired: true, challengeToken: 'challenge-1', setupRequired, methods: setupRequired ? ['totp', 'email'] : ['totp', 'recovery'],
  method: setupRequired ? null : 'totp', emailHint: 'm•••@example.org', phoneHint: '', expiresAt: new Date(Date.now() + 600_000).toISOString(),
});

function renderLogin() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/login']}>
        <TenantProvider>
          <LocaleProvider>
            <AuthProvider>
              <Routes>
                <Route path="/login" element={<LoginPage />} />
                <Route path="/dashboard" element={<p>Dashboard reached</p>} />
              </Routes>
            </AuthProvider>
          </LocaleProvider>
        </TenantProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

async function signIn(u: ReturnType<typeof userEvent.setup>) {
  await u.type(await screen.findByLabelText(/User name/), 'investigator2');
  await u.type(screen.getByLabelText(/^Password/), 'Secret123456');
  await u.click(screen.getByRole('button', { name: /Sign in/ }));
}

describe('LoginPage two-step verification', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.clear();
    sessionStorage.clear();
  });

  it('asks for the authenticator code and signs in with it', async () => {
    const calls: unknown[] = [];
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/auth/login') return challenge(false);
      if (url.pathname === '/api/v1/auth/mfa/verify') {
        calls.push(JSON.parse(String(init?.body)));
        return { accessToken: 'tok', expiresAt: new Date(Date.now() + 3600_000).toISOString(), user };
      }
      return undefined;
    });
    const u = userEvent.setup();
    renderLogin();
    await signIn(u);

    expect(await screen.findByRole('heading', { name: /Two-step verification/ })).toBeInTheDocument();
    await u.type(screen.getByLabelText(/Verification code/), '123456');
    await u.click(screen.getByRole('button', { name: 'Verify' }));

    expect(await screen.findByText('Dashboard reached')).toBeInTheDocument();
    expect(calls).toEqual([{ challengeToken: 'challenge-1', method: 'totp', code: '123456' }]);
  });

  it('walks a user through required set-up and shows the recovery codes once', async () => {
    mockFetch((url) => {
      if (url.pathname === '/api/v1/auth/login') return challenge(true);
      if (url.pathname === '/api/v1/auth/mfa/setup') return { method: 'totp', secret: 'JBSWY3DPEHPK3PXP', otpAuthUri: 'otpauth://totp/x', qrCodeDataUrl: 'data:image/png;base64,AAAA', sentTo: null };
      if (url.pathname === '/api/v1/auth/mfa/verify')
        return { accessToken: 'tok', expiresAt: new Date(Date.now() + 3600_000).toISOString(), user, recoveryCodes: ['abcd-efgh', 'jkmn-pqrs'] };
      return undefined;
    });
    const u = userEvent.setup();
    renderLogin();
    await signIn(u);

    expect(await screen.findByRole('heading', { name: /Set up two-step verification/ })).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'Continue' }));
    expect(await screen.findByText('JBSW Y3DP EHPK 3PXP')).toBeInTheDocument();
    await u.type(screen.getByLabelText(/Verification code/), '654321');
    await u.click(screen.getByRole('button', { name: 'Verify' }));

    expect(await screen.findByText('abcd-efgh')).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: /I have saved them/ }));
    await waitFor(() => expect(screen.getByText('Dashboard reached')).toBeInTheDocument());
  });
});
