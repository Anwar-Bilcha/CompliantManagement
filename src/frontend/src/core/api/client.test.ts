import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { api, ApiError, buildUrl, configureApi, NetworkError } from './client';

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

describe('api client', () => {
  beforeEach(() => {
    configureApi({ tenantId: 'harari-ag', language: 'am', sendTenantHeader: true, getAccessToken: () => 'token-123', refreshSession: null, onSessionExpired: null });
  });
  afterEach(() => vi.unstubAllGlobals());

  it('sends tenant, language, bearer and idempotency headers', async () => {
    const fetchMock = vi.fn(async () => json({ ok: true }));
    vi.stubGlobal('fetch', fetchMock);
    await api.post('/complaints', { a: 1 }, { idempotencyKey: 'key-1' });
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    const headers = init.headers as Headers;
    expect(url).toBe('/api/v1/complaints');
    expect(headers.get('X-Tenant-Id')).toBe('harari-ag');
    expect(headers.get('Accept-Language')).toBe('am');
    expect(headers.get('Authorization')).toBe('Bearer token-123');
    expect(headers.get('X-Idempotency-Key')).toBe('key-1');
    expect(headers.get('Content-Type')).toBe('application/json');
  });

  it('omits the tenant header for platform sessions and anonymous calls when asked', async () => {
    const fetchMock = vi.fn(async () => json({}));
    vi.stubGlobal('fetch', fetchMock);
    configureApi({ sendTenantHeader: false });
    await api.get('/platform/tenants');
    expect(((fetchMock.mock.calls[0] as unknown as [string, RequestInit])[1].headers as Headers).has('X-Tenant-Id')).toBe(false);
    configureApi({ sendTenantHeader: true });
    await api.get('/public/tenant', undefined, { auth: false });
    const headers = (fetchMock.mock.calls[1] as unknown as [string, RequestInit])[1].headers as Headers;
    expect(headers.has('Authorization')).toBe(false);
  });

  it('builds query strings while skipping empty values', () => {
    expect(buildUrl('/complaints', { search: 'x y', status: '', page: 2, ids: ['a', 'b'], none: undefined })).toBe('/api/v1/complaints?search=x+y&page=2&ids=a%2Cb');
  });

  it('refreshes the session once on 401 and retries', async () => {
    let calls = 0;
    const fetchMock = vi.fn(async () => (++calls === 1 ? json({ title: 'Unauthorized', status: 401 }, 401) : json({ value: 42 })));
    vi.stubGlobal('fetch', fetchMock);
    const refresh = vi.fn(async () => true);
    configureApi({ refreshSession: refresh });
    await expect(api.get<{ value: number }>('/me')).resolves.toEqual({ value: 42 });
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('reports session expiry when refresh fails', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ title: 'Unauthorized', status: 401 }, 401)));
    const expired = vi.fn();
    configureApi({ refreshSession: async () => false, onSessionExpired: expired });
    await expect(api.get('/me')).rejects.toBeInstanceOf(ApiError);
    expect(expired).toHaveBeenCalled();
  });

  it('parses problem details with field errors', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ title: 'Validation failed', status: 400, code: 'validation.failed', errors: [{ field: 'description', code: 'minLength', message: 'Too short', params: { min: 30 } }] }, 400)));
    const error = await api.post('/public/complaints', {}).catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).code).toBe('validation.failed');
    expect((error as ApiError).fieldErrors[0]).toMatchObject({ field: 'description', code: 'minLength' });
  });

  it('wraps connectivity failures in NetworkError', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Failed to fetch'); }));
    await expect(api.get('/x')).rejects.toBeInstanceOf(NetworkError);
  });
});
