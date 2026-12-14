import type { TFunction } from 'i18next';
import { ApiError, NetworkError } from '../api/client';

/**
 * Converts any error into a specific, safe, localized message (spec §14.2 — avoid vague messages).
 * Server-provided `detail` is shown for 4xx responses because it is already localized and user-safe.
 */
export function describeError(error: unknown, t: TFunction): string {
  if (error instanceof NetworkError) return error.offline ? t('errors.offline') : t('errors.network');
  if (error instanceof ApiError) {
    if (error.code === 'workflow.stale') return t('errors.stale');
    switch (error.status) {
      case 400:
      case 422:
        return error.problem.detail || t('errors.validation');
      case 401:
        return t('errors.unauthorized');
      case 403:
        return error.problem.detail || t('errors.forbidden');
      case 404:
        return t('errors.notFound');
      case 409:
        return error.problem.detail || t('errors.conflict');
      case 429:
        return t('errors.rateLimited');
      default: {
        const base = error.status >= 500 ? t('errors.server') : error.problem.detail || t('errors.generic');
        return error.problem.traceId ? `${base} ${t('errors.reference', { traceId: error.problem.traceId })}` : base;
      }
    }
  }
  return t('errors.generic');
}

/**
 * Maps server field errors onto form field keys. `prefix` strips a path prefix such as 'values.'
 * so that 'values.assignee' becomes 'assignee'.
 */
export function mapFieldErrors(error: unknown, prefix = ''): Record<string, string> {
  if (!(error instanceof ApiError)) return {};
  const result: Record<string, string> = {};
  for (const fe of error.fieldErrors) {
    const key = prefix && fe.field.startsWith(prefix) ? fe.field.slice(prefix.length) : fe.field;
    if (!result[key]) result[key] = fe.message;
  }
  return result;
}

export function isOfflineError(error: unknown): boolean {
  return error instanceof NetworkError;
}
