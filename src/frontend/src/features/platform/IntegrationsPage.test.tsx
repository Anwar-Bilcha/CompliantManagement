import { afterEach, describe, expect, it, vi } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ToastProvider } from '../../core/notifications/ToastProvider';
import type { IntegrationOverview, IntegrationSetting } from '../../core/api/contracts';
import { mockFetch, renderWithProviders } from '../../test/utils';
import { IntegrationsPage } from './IntegrationsPage';

const overview: IntegrationOverview = {
  catalog: [
    {
      channel: 'email',
      providers: [
        { code: 'log', delivers: false, fields: [] },
        {
          code: 'smtp', delivers: true, fields: [
            { key: 'host', type: 'text', required: true, secret: false },
            { key: 'port', type: 'number', required: true, secret: false, default: '587', min: 1, max: 65535 },
            { key: 'encryption', type: 'select', required: true, secret: false, default: 'starttls', options: ['starttls', 'ssl', 'none'] },
            { key: 'userName', type: 'text', required: false, secret: false },
            { key: 'password', type: 'password', required: false, secret: true },
            { key: 'fromAddress', type: 'email', required: true, secret: false },
            { key: 'fromName', type: 'text', required: false, secret: false },
          ],
        },
      ],
    },
    {
      channel: 'sms',
      providers: [
        { code: 'log', delivers: false, fields: [] },
        { code: 'afromessage', delivers: true, fields: [{ key: 'token', type: 'password', required: true, secret: true }, { key: 'senderName', type: 'text', required: false, secret: false }] },
      ],
    },
  ],
  scopes: [{ scope: 'platform', name: 'Platform' }, { scope: 'harari-ag', name: 'Harari AG', status: 'Active' }],
  items: [
    { scope: 'platform', channel: 'email', provider: 'smtp', source: 'platform', hasOverride: true, overrideEnabled: true, lastTestSucceeded: true, lastTestedAt: '2026-12-15T10:00:00Z' },
    { scope: 'platform', channel: 'sms', provider: '', source: 'package', hasOverride: false },
    { scope: 'harari-ag', channel: 'email', provider: 'smtp', source: 'platform', hasOverride: false },
    { scope: 'harari-ag', channel: 'sms', provider: 'log', source: 'package', hasOverride: false },
  ],
};

const smtp: IntegrationSetting = {
  scope: 'platform', channel: 'email', exists: true, provider: 'smtp', isEnabled: true,
  settings: { host: 'smtp.gmail.com', port: '587', encryption: 'starttls', userName: 'sender@gmail.com', fromAddress: 'sender@gmail.com', fromName: null },
  secrets: { password: true },
  updatedAt: '2026-12-15T09:00:00Z', updatedBy: 'platform.admin', lastTestedAt: null, lastTestSucceeded: null, lastTestMessage: null,
  effectiveProvider: 'smtp', effectiveSource: 'platform',
};

const emptySms: IntegrationSetting = {
  scope: 'platform', channel: 'sms', exists: false, provider: 'log', isEnabled: true, settings: {}, secrets: {},
  effectiveProvider: '', effectiveSource: 'package',
};

function renderPage() {
  return renderWithProviders(<ToastProvider><IntegrationsPage /></ToastProvider>);
}

describe('IntegrationsPage', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('shows where messages go and keeps a stored secret when it is left empty', async () => {
    const puts: unknown[] = [];
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/platform/integrations') return overview;
      if (url.pathname === '/api/v1/platform/integrations/email' && init?.method === 'PUT') {
        puts.push(JSON.parse(String(init.body)));
        return smtp;
      }
      if (url.pathname === '/api/v1/platform/integrations/email') return smtp;
      return undefined;
    });
    const u = userEvent.setup();
    renderPage();

    const summary = await screen.findByRole('table', { name: 'Where messages go now' });
    expect(within(summary).getAllByText('SMTP mail server')).toHaveLength(2);
    expect(within(summary).getByText('Test succeeded')).toBeInTheDocument();

    expect(await screen.findByDisplayValue('smtp.gmail.com')).toBeInTheDocument();
    expect(screen.getByText('Saved. Leave empty to keep the current value.')).toBeInTheDocument();
    expect(screen.getByLabelText(/^Password/)).toHaveValue('');

    await u.type(screen.getByLabelText(/^Sender name/), 'Complaint Services');
    await u.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(puts).toHaveLength(1));
    expect(puts[0]).toMatchObject({ provider: 'smtp', isEnabled: true, secrets: {}, settings: { host: 'smtp.gmail.com', fromName: 'Complaint Services', port: '587' } });
  });

  it('requires a gateway secret that is not stored yet and does not save', async () => {
    const fetchMock = mockFetch((url) => {
      if (url.pathname === '/api/v1/platform/integrations') return overview;
      if (url.pathname === '/api/v1/platform/integrations/email') return smtp;
      if (url.pathname === '/api/v1/platform/integrations/sms') return emptySms;
      return undefined;
    });
    const u = userEvent.setup();
    renderPage();

    await u.click(await screen.findByRole('tab', { name: /SMS/ }));
    expect(await screen.findByText(/No platform default is set/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Send test message' })).toBeDisabled();
    await u.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByLabelText(/^API token/)).toHaveAttribute('aria-invalid', 'true');
    expect(fetchMock.mock.calls.some(([, init]) => (init as RequestInit | undefined)?.method === 'PUT')).toBe(false);
  });
});
