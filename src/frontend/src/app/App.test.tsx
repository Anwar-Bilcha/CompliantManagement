import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App } from './App';
import { mockFetch } from '../test/utils';
import type { ClientConfiguration, CurrentUser, DashboardWidget, LoginResponse } from '../core/api/contracts';

const user: CurrentUser = {
  id: 'u1', userName: 'registry', fullName: 'Registry Officer', email: null, phone: null, tenantId: 'test-tenant', isPlatformAdmin: false,
  preferredLanguage: 'en', preferredPageSize: null, roles: [{ code: 'registry-officer', label: 'Registry officer' }], permissions: ['tasks.view', 'complaints.view'], unit: null,
};

const config: ClientConfiguration = {
  configurationVersion: 1,
  modules: ['complaint-registry', 'workflow'],
  features: {},
  navigation: [
    { key: 'dashboard', label: 'Dashboard', path: '/dashboard', icon: 'layout-dashboard', order: 1, group: 'main' },
    { key: 'tasks', label: 'My work', path: '/tasks', icon: 'inbox', order: 2, group: 'main', badge: 'tasks' },
  ],
  statuses: [],
  priorities: [],
  listing: { pageSizeOptions: [10, 25], defaultPageSize: 25, maxPageSize: 100 },
  terminology: {},
  calendar: 'gregory',
  timezone: 'UTC',
};

const widgets: DashboardWidget[] = [{ code: 'my-open-tasks', type: 'stat', title: 'My open tasks', tone: 'info', link: '/tasks', value: 7, series: null, items: null }];

describe('App', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.clear();
    sessionStorage.clear();
  });

  it('renders the public portal for anonymous visitors', async () => {
    mockFetch(() => undefined);
    window.history.pushState({}, '', '/portal');
    render(<App />);
    expect(await screen.findByRole('heading', { name: 'How can we help you?' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Submit a complaint/ })).toHaveAttribute('href', '/portal/submit');
  });

  it('signs in and lands on the configuration-driven dashboard', async () => {
    const fetchMock = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/auth/login' && init?.method === 'POST') return { accessToken: 'tok', expiresAt: new Date(Date.now() + 3600_000).toISOString(), user } satisfies LoginResponse;
      if (url.pathname === '/api/v1/config/client') return config;
      if (url.pathname === '/api/v1/dashboard') return widgets;
      if (url.pathname === '/api/v1/tasks/summary') return { open: 3, overdue: 1, dueSoon: 0 };
      if (url.pathname === '/api/v1/notifications/unread-count') return { count: 2 };
      return undefined;
    });
    window.history.pushState({}, '', '/login');
    const u = userEvent.setup();
    render(<App />);

    await u.type(await screen.findByLabelText(/User name/), 'registry');
    await u.type(screen.getByLabelText(/^Password/), 'Secret123456');
    await u.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('heading', { name: 'Welcome, Registry Officer' })).toBeInTheDocument();
    expect(await screen.findByText('My open tasks')).toBeInTheDocument();
    expect(screen.getByText('7')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: '2 unread notifications' })).toBeInTheDocument());

    // Every authenticated call carries the bearer token and tenant header.
    const dashboardCall = fetchMock.mock.calls.find(([u]) => String(u).includes('/api/v1/dashboard'));
    const headers = (dashboardCall?.[1] as RequestInit).headers as Headers;
    expect(headers.get('Authorization')).toBe('Bearer tok');
    expect(headers.get('X-Tenant-Id')).toBe('test-tenant');
  });

  it('shows the not-found page for unknown routes', async () => {
    mockFetch(() => undefined);
    window.history.pushState({}, '', '/no-such-page');
    render(<App />);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
  });
});
