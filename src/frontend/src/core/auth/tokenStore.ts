/**
 * Access token kept in memory only (never localStorage) to limit exposure to XSS (spec §17).
 * The refresh token lives in an HttpOnly cookie managed by the backend.
 */
let accessToken: string | null = null;
let expiresAt = 0;

export const tokenStore = {
  get: () => accessToken,
  set(token: string | null, expiry?: string) {
    accessToken = token;
    expiresAt = expiry ? Date.parse(expiry) : 0;
  },
  expiresAt: () => expiresAt,
  clear() {
    accessToken = null;
    expiresAt = 0;
  },
};

export type SessionKind = 'tenant' | 'platform';
const SESSION_KIND_KEY = 'gcmp.sessionKind';

export const sessionKindStore = {
  get(): SessionKind | null {
    try {
      const v = localStorage.getItem(SESSION_KIND_KEY);
      return v === 'tenant' || v === 'platform' ? v : null;
    } catch {
      return null;
    }
  },
  set(kind: SessionKind | null) {
    try {
      if (kind) localStorage.setItem(SESSION_KIND_KEY, kind);
      else localStorage.removeItem(SESSION_KIND_KEY);
    } catch {
      /* ignore */
    }
  },
};
