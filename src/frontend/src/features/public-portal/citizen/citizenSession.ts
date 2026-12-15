import { api, ApiError, type QueryParams } from '../../../core/api/client';
import type { LoginResponse } from '../../../core/api/contracts';

/**
 * The citizen session on the public portal. Kept apart from staff sessions: the access token lives in memory only and
 * is renewed with the citizen refresh cookie (path /api/v1/citizen/auth), so a staff session in the same browser is
 * never affected.
 */
let token: string | null = null;
let expiresAt = 0;
let profileName: string | null = null;
const FLAG = 'gcmp.citizen';

function flag(on: boolean) {
  try {
    if (on) sessionStorage.setItem(FLAG, '1');
    else sessionStorage.removeItem(FLAG);
  } catch {
    /* storage unavailable */
  }
}

function flagged(): boolean {
  try {
    return sessionStorage.getItem(FLAG) === '1';
  } catch {
    return false;
  }
}

export const citizenSession = {
  token: () => (token && Date.now() < expiresAt - 30_000 ? token : null),
  name: () => profileName,
  set(response: LoginResponse) {
    token = response.accessToken;
    expiresAt = Date.parse(response.expiresAt);
    profileName = response.user.fullName;
    flag(true);
  },
  clear() {
    token = null;
    expiresAt = 0;
    profileName = null;
    flag(false);
  },
};

/** Returns a valid citizen token, renewing it with the refresh cookie when needed; null when not signed in. */
export async function ensureCitizenToken(): Promise<string | null> {
  const current = citizenSession.token();
  if (current) return current;
  // Only visitors who signed in during this browser session have a citizen cookie worth renewing.
  if (!flagged()) return null;
  try {
    citizenSession.set(await api.post<LoginResponse>('/citizen/auth/refresh', undefined, { auth: false }));
    return citizenSession.token();
  } catch (err) {
    if (err instanceof ApiError && err.status === 401) {
      citizenSession.clear();
      return null;
    }
    throw err;
  }
}

/** Calls a citizen endpoint with the citizen token. */
export async function citizenGet<T>(path: string, query?: QueryParams): Promise<T> {
  const t = await ensureCitizenToken();
  if (!t) throw new ApiError({ title: 'Sign in required', status: 401, code: 'auth.required' } as never);
  return api.get<T>(path, query, { auth: false, headers: { Authorization: `Bearer ${t}` } });
}

export async function citizenPost<T>(path: string, body?: unknown): Promise<T> {
  const t = await ensureCitizenToken();
  if (!t) throw new ApiError({ title: 'Sign in required', status: 401, code: 'auth.required' } as never);
  return api.post<T>(path, body, { auth: false, headers: { Authorization: `Bearer ${t}` } });
}

export async function signOutCitizen(): Promise<void> {
  try {
    await api.post('/citizen/auth/logout', undefined, { auth: false });
  } finally {
    citizenSession.clear();
  }
}
