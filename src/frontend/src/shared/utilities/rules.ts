import type { RuleCondition } from '../../core/api/contracts';

/**
 * Evaluates declarative rule conditions (presentation only — e.g. conditional field visibility).
 * The backend re-evaluates every rule; this never decides business outcomes (spec §15.1).
 */
export type RuleScope = Record<string, unknown>;

export function resolvePath(scope: RuleScope, path: string): unknown {
  return path.split('.').reduce<unknown>((node, part) => {
    if (node && typeof node === 'object') return (node as Record<string, unknown>)[part];
    return undefined;
  }, scope);
}

function isPresent(value: unknown): boolean {
  if (value === undefined || value === null) return false;
  if (typeof value === 'string') return value.trim() !== '';
  if (Array.isArray(value)) return value.length > 0;
  return true;
}

function looseEquals(a: unknown, b: unknown): boolean {
  if (a === b) return true;
  if (a === undefined || a === null || b === undefined || b === null) return false;
  if (typeof a === 'boolean' || typeof b === 'boolean') return String(a) === String(b);
  if (typeof a === 'number' || typeof b === 'number') return Number(a) === Number(b);
  return String(a) === String(b);
}

function compare(a: unknown, b: unknown): number | null {
  if (a === undefined || a === null || b === undefined || b === null) return null;
  const na = Number(a);
  const nb = Number(b);
  if (!Number.isNaN(na) && !Number.isNaN(nb) && typeof a !== 'boolean') return na - nb;
  const sa = String(a);
  const sb = String(b);
  return sa < sb ? -1 : sa > sb ? 1 : 0;
}

export function evaluateRule(condition: RuleCondition | null | undefined, scope: RuleScope): boolean {
  if (!condition) return true;
  // Tolerate absent/null shape keys: only an actual array/object selects the composite form.
  if ('all' in condition && Array.isArray(condition.all)) return condition.all.every((c) => evaluateRule(c, scope));
  if ('any' in condition && Array.isArray(condition.any)) return condition.any.some((c) => evaluateRule(c, scope));
  if ('not' in condition && condition.not) return !evaluateRule(condition.not, scope);
  if (!('field' in condition) || typeof condition.field !== 'string') return false;

  const actual = resolvePath(scope, condition.field);
  const expected = condition.value;
  switch (condition.op) {
    case 'eq':
      return looseEquals(actual, expected);
    case 'neq':
      return !looseEquals(actual, expected);
    case 'in':
      return Array.isArray(expected) && expected.some((e) => looseEquals(actual, e));
    case 'notIn':
      return !Array.isArray(expected) || !expected.some((e) => looseEquals(actual, e));
    case 'gt': {
      const c = compare(actual, expected);
      return c !== null && c > 0;
    }
    case 'gte': {
      const c = compare(actual, expected);
      return c !== null && c >= 0;
    }
    case 'lt': {
      const c = compare(actual, expected);
      return c !== null && c < 0;
    }
    case 'lte': {
      const c = compare(actual, expected);
      return c !== null && c <= 0;
    }
    case 'exists':
      return isPresent(actual);
    case 'notExists':
      return !isPresent(actual);
    case 'contains':
      if (Array.isArray(actual)) return actual.some((a) => looseEquals(a, expected));
      return typeof actual === 'string' && expected !== undefined && actual.includes(String(expected));
    default:
      return false;
  }
}
