import type { ApiProblem, ApiFieldError } from './contracts';

/**
 * Centralized API client (spec §2.1). Every request goes through here so tenant context,
 * language, authentication, idempotency and error normalization are applied uniformly.
 */

export const API_BASE = '/api/v1';

export type QueryValue = string | number | boolean | null | undefined | readonly (string | number)[];
export type QueryParams = Record<string, QueryValue>;

interface ApiRuntimeContext {
  tenantId: string | null;
  sendTenantHeader: boolean;
  language: string;
  getAccessToken: () => string | null;
  refreshSession: (() => Promise<boolean>) | null;
  onSessionExpired: (() => void) | null;
}

const runtime: ApiRuntimeContext = {
  tenantId: null,
  sendTenantHeader: true,
  language: 'en',
  getAccessToken: () => null,
  refreshSession: null,
  onSessionExpired: null,
};

export function configureApi(patch: Partial<ApiRuntimeContext>): void {
  Object.assign(runtime, patch);
}

export function getApiContext(): Readonly<ApiRuntimeContext> {
  return runtime;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: ApiProblem;
  constructor(problem: ApiProblem) {
    super(problem.detail || problem.title);
    this.name = 'ApiError';
    this.status = problem.status;
    this.problem = problem;
  }
  get code(): string | undefined {
    return this.problem.code;
  }
  get fieldErrors(): ApiFieldError[] {
    return this.problem.errors ?? [];
  }
}

/** Raised when the request never reached the server (offline, DNS, CORS, timeout). */
export class NetworkError extends Error {
  readonly offline: boolean;
  constructor(message: string, offline: boolean) {
    super(message);
    this.name = 'NetworkError';
    this.offline = offline;
  }
}

export function buildUrl(path: string, query?: QueryParams): string {
  const url = path.startsWith('http') || path.startsWith('/api') ? path : `${API_BASE}${path}`;
  if (!query) return url;
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value === undefined || value === null || value === '') continue;
    if (Array.isArray(value)) {
      if (value.length) params.set(key, value.join(','));
      continue;
    }
    params.set(key, String(value));
  }
  const qs = params.toString();
  return qs ? `${url}${url.includes('?') ? '&' : '?'}${qs}` : url;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE' | 'PATCH';
  query?: QueryParams;
  body?: unknown;
  formData?: FormData;
  headers?: Record<string, string>;
  idempotencyKey?: string;
  /** Send the bearer token (default true). */
  auth?: boolean;
  /** Send X-Tenant-Id when known (default true). */
  tenant?: boolean;
  signal?: AbortSignal;
  /** Internal: prevents infinite refresh loops. */
  _retried?: boolean;
}

export function buildHeaders(options: Pick<RequestOptions, 'headers' | 'idempotencyKey' | 'auth' | 'tenant'> & { json?: boolean }): Headers {
  const headers = new Headers(options.headers);
  headers.set('Accept-Language', runtime.language);
  if (!headers.has('Accept')) headers.set('Accept', 'application/json');
  if (options.tenant !== false && runtime.sendTenantHeader && runtime.tenantId) {
    headers.set('X-Tenant-Id', runtime.tenantId);
  }
  if (options.auth !== false) {
    const token = runtime.getAccessToken();
    if (token) headers.set('Authorization', `Bearer ${token}`);
  }
  if (options.idempotencyKey) headers.set('X-Idempotency-Key', options.idempotencyKey);
  if (options.json) headers.set('Content-Type', 'application/json');
  return headers;
}

let refreshInFlight: Promise<boolean> | null = null;

async function tryRefresh(): Promise<boolean> {
  if (!runtime.refreshSession) return false;
  if (!refreshInFlight) {
    refreshInFlight = runtime.refreshSession().finally(() => {
      refreshInFlight = null;
    });
  }
  return refreshInFlight;
}

export async function toApiError(response: Response): Promise<ApiError> {
  let problem: ApiProblem = { title: response.statusText || 'Request failed', status: response.status };
  const contentType = response.headers.get('Content-Type') ?? '';
  if (contentType.includes('json')) {
    try {
      const parsed = (await response.json()) as Partial<ApiProblem>;
      problem = { ...problem, ...parsed, status: parsed.status ?? response.status };
    } catch {
      /* keep default problem */
    }
  }
  return new ApiError(problem);
}

/** Performs the fetch with auth refresh + error normalization; returns the raw Response on success. */
export async function apiFetch(path: string, options: RequestOptions = {}): Promise<Response> {
  const isJson = options.body !== undefined && !options.formData;
  const headers = buildHeaders({ ...options, json: isJson });
  let response: Response;
  try {
    response = await fetch(buildUrl(path, options.query), {
      method: options.method ?? 'GET',
      headers,
      body: options.formData ?? (isJson ? JSON.stringify(options.body) : undefined),
      credentials: 'same-origin',
      signal: options.signal,
    });
  } catch (err) {
    if (err instanceof DOMException && err.name === 'AbortError') throw err;
    const offline = typeof navigator !== 'undefined' && navigator.onLine === false;
    throw new NetworkError(offline ? 'offline' : 'network', offline);
  }

  if (response.status === 401 && options.auth !== false && !options._retried) {
    const refreshed = await tryRefresh();
    if (refreshed) return apiFetch(path, { ...options, _retried: true });
    runtime.onSessionExpired?.();
  }
  if (!response.ok) throw await toApiError(response);
  return response;
}

export async function apiRequest<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const response = await apiFetch(path, options);
  if (response.status === 204) return undefined as T;
  const contentType = response.headers.get('Content-Type') ?? '';
  if (!contentType.includes('json')) return undefined as T;
  return (await response.json()) as T;
}

export const api = {
  get: <T>(path: string, query?: QueryParams, options?: Omit<RequestOptions, 'method' | 'query'>) =>
    apiRequest<T>(path, { ...options, method: 'GET', query }),
  post: <T>(path: string, body?: unknown, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiRequest<T>(path, { ...options, method: 'POST', body: body ?? {} }),
  put: <T>(path: string, body?: unknown, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiRequest<T>(path, { ...options, method: 'PUT', body: body ?? {} }),
  delete: <T>(path: string, options?: Omit<RequestOptions, 'method'>) => apiRequest<T>(path, { ...options, method: 'DELETE' }),
};

export function newIdempotencyKey(): string {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) return crypto.randomUUID();
  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}-${Math.random().toString(36).slice(2)}`;
}
