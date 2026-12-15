import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, ApiError, configureApi } from '../api/client';
import type { CurrentUser, LoginResponse, MfaChallenge } from '../api/contracts';
import { sessionKindStore, tokenStore, type SessionKind } from './tokenStore';

type AuthStatus = 'loading' | 'authenticated' | 'anonymous';

interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUser | null;
  /** Set when the session expired involuntarily (used to show a message on the login page). */
  sessionExpired: boolean;
  /** Signs in; resolves with the user, or with a two-step challenge when the account uses two-step verification. */
  login: (userName: string, password: string, kind?: SessionKind) => Promise<LoginOutcome>;
  /** Completes a two-step sign-in (and enrolment when it was required); returns recovery codes issued at enrolment. */
  completeMfa: (kind: SessionKind, challengeToken: string, method: string, code: string) => Promise<{ user: CurrentUser; recoveryCodes: string[] | null }>;
  logout: () => Promise<void>;
  hasPermission: (permission: string) => boolean;
  hasAnyPermission: (permissions: readonly string[]) => boolean;
  updatePreferences: (patch: { preferredLanguage?: string; preferredPageSize?: number }) => Promise<void>;
}

export type LoginOutcome = { user: CurrentUser; mfa?: undefined } | { user?: undefined; mfa: MfaChallenge };

const AuthContext = createContext<AuthContextValue | null>(null);

/** Base path of the authentication endpoints for a session kind. */
export const authBase = (kind: SessionKind) => (kind === 'platform' ? '/platform/auth' : '/auth');

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<AuthStatus>(() => (sessionKindStore.get() ? 'loading' : 'anonymous'));
  const [user, setUser] = useState<CurrentUser | null>(null);
  const [sessionExpired, setSessionExpired] = useState(false);
  const refreshTimer = useRef<number | undefined>(undefined);

  const applySession = useCallback((response: LoginResponse, kind: SessionKind) => {
    tokenStore.set(response.accessToken, response.expiresAt);
    sessionKindStore.set(kind);
    configureApi({ sendTenantHeader: kind === 'tenant' && !response.user.isPlatformAdmin });
    setUser(response.user);
    setStatus('authenticated');
    setSessionExpired(false);
  }, []);

  const clearSession = useCallback(() => {
    tokenStore.clear();
    sessionKindStore.set(null);
    configureApi({ sendTenantHeader: true });
    setUser(null);
    setStatus('anonymous');
    window.clearTimeout(refreshTimer.current);
  }, []);

  // Single-flight: refresh tokens rotate on every use, so concurrent refreshes (start-up effect run twice,
  // 401 retries, the proactive timer) must share one request instead of racing with the same cookie.
  const refreshInFlight = useRef<Promise<boolean> | null>(null);
  const refresh = useCallback((): Promise<boolean> => {
    if (refreshInFlight.current) return refreshInFlight.current;
    const kind = sessionKindStore.get() ?? 'tenant';
    refreshInFlight.current = api
      .post<LoginResponse>('/auth/refresh', undefined, { auth: false, tenant: kind === 'tenant' })
      .then((response) => {
        applySession(response, kind);
        return true;
      })
      .catch(() => false)
      .finally(() => {
        refreshInFlight.current = null;
      });
    return refreshInFlight.current;
  }, [applySession]);

  // Wire the API client: token getter, refresh-once on 401, and expiry handling.
  useEffect(() => {
    configureApi({
      getAccessToken: tokenStore.get,
      refreshSession: refresh,
      onSessionExpired: () => {
        if (tokenStore.get()) setSessionExpired(true);
        clearSession();
        queryClient.clear();
      },
    });
  }, [refresh, clearSession, queryClient]);

  // Restore an existing session on start-up (refresh cookie).
  useEffect(() => {
    if (!sessionKindStore.get()) return;
    let cancelled = false;
    void refresh().then((ok) => {
      if (!cancelled && !ok) clearSession();
    });
    return () => {
      cancelled = true;
    };
  }, [refresh, clearSession]);

  // Proactively refresh shortly before the access token expires.
  useEffect(() => {
    window.clearTimeout(refreshTimer.current);
    if (status !== 'authenticated') return;
    const delay = Math.max(15_000, tokenStore.expiresAt() - Date.now() - 60_000);
    refreshTimer.current = window.setTimeout(() => void refresh(), delay);
    return () => window.clearTimeout(refreshTimer.current);
  }, [status, user, refresh]);

  const login = useCallback(
    async (userName: string, password: string, kind: SessionKind = 'tenant') => {
      const response = await api.post<LoginResponse | MfaChallenge>(`${authBase(kind)}/login`, { userName, password }, { auth: false, tenant: kind === 'tenant' });
      if ('mfaRequired' in response && response.mfaRequired) return { mfa: response };
      const session = response as LoginResponse;
      queryClient.clear();
      applySession(session, kind);
      return { user: session.user };
    },
    [applySession, queryClient],
  );

  const completeMfa = useCallback(
    async (kind: SessionKind, challengeToken: string, method: string, code: string) => {
      const response = await api.post<LoginResponse>(`${authBase(kind)}/mfa/verify`, { challengeToken, method, code }, { auth: false, tenant: kind === 'tenant' });
      queryClient.clear();
      applySession(response, kind);
      return { user: response.user, recoveryCodes: response.recoveryCodes ?? null };
    },
    [applySession, queryClient],
  );

  const logout = useCallback(async () => {
    try {
      await api.post('/auth/logout', undefined, { tenant: sessionKindStore.get() !== 'platform' });
    } catch (err) {
      if (!(err instanceof ApiError)) {
        /* network failure: still clear local session */
      }
    }
    clearSession();
    queryClient.clear();
  }, [clearSession, queryClient]);

  const permissionSet = useMemo(() => new Set(user?.permissions ?? []), [user]);
  const hasPermission = useCallback((p: string) => permissionSet.has(p), [permissionSet]);
  const hasAnyPermission = useCallback((ps: readonly string[]) => ps.some((p) => permissionSet.has(p)), [permissionSet]);

  const updatePreferences = useCallback(async (patch: { preferredLanguage?: string; preferredPageSize?: number }) => {
    if (!tokenStore.get()) return;
    try {
      const updated = await api.put<CurrentUser>('/me/preferences', patch);
      if (updated) setUser(updated);
    } catch {
      /* preferences are best-effort */
    }
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({ status, user, sessionExpired, login, completeMfa, logout, hasPermission, hasAnyPermission, updatePreferences }),
    [status, user, sessionExpired, login, completeMfa, logout, hasPermission, hasAnyPermission, updatePreferences],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider');
  return ctx;
}
