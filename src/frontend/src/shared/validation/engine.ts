import type { FieldDefinition, Option } from '../../core/api/contracts';
import { evaluateRule, type RuleScope } from '../utilities/rules';

/**
 * Centralized client-side validation (spec §5.7). Codes mirror the backend's ApiFieldError codes so
 * one set of localized messages serves both. The backend remains the final authority.
 */

export type UiFieldType = FieldDefinition['type'] | 'password' | 'color' | 'localized' | 'time';

export interface UiFieldDefinition extends Omit<FieldDefinition, 'type' | 'options'> {
  type: UiFieldType;
  options?: (NonNullable<FieldDefinition['options']> & { public?: boolean }) | null;
  /** Small fixed option sets defined by the screen itself (e.g. deployment mode). */
  staticOptions?: Option[] | null;
  /** Languages for 'localized' fields; the first is treated as required when the field is required. */
  languages?: { code: string; label: string }[];
  readOnly?: boolean;
  width?: 'full' | 'half';
  autoComplete?: string;
}

export interface ValidationError {
  code: string;
  params?: Record<string, unknown>;
}

export type ValidationErrors = Record<string, ValidationError>;

export interface ValidationContext {
  /** All current form values (for 'field:<key>' date relations). */
  values: Record<string, unknown>;
  /** Today's date as YYYY-MM-DD in the tenant time zone. */
  today: string;
  /** Authorized options per field key when known; values outside are rejected (invalidOption). */
  allowedOptions?: Record<string, readonly string[] | undefined>;
}

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
const PHONE = /^\+?[0-9][0-9\s\-()]{6,19}$/;
const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;
const ISO_DATETIME = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;

export function isEmptyValue(value: unknown): boolean {
  if (value === undefined || value === null) return true;
  if (typeof value === 'string') return value.trim() === '';
  if (Array.isArray(value)) return value.length === 0;
  if (typeof value === 'object') {
    if ('from' in (value as object) || 'to' in (value as object)) {
      const r = value as { from?: string; to?: string };
      return !r.from && !r.to;
    }
    return Object.values(value as Record<string, unknown>).every((v) => isEmptyValue(v));
  }
  return false;
}

/** Character length counted by Unicode code points so Ethiopic and other scripts are measured fairly. */
export function textLength(value: string): number {
  return [...value.trim()].length;
}

function isValidIsoDate(value: string): boolean {
  if (!ISO_DATE.test(value)) return false;
  const d = new Date(`${value}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().startsWith(value);
}

export function resolveDateLimit(limit: string | null | undefined, ctx: ValidationContext): string | null {
  if (!limit) return null;
  if (limit === 'today') return ctx.today;
  if (limit.startsWith('field:')) {
    const other = ctx.values[limit.slice(6)];
    return typeof other === 'string' && isValidIsoDate(other.slice(0, 10)) ? other.slice(0, 10) : null;
  }
  return isValidIsoDate(limit) ? limit : null;
}

function validateDate(def: UiFieldDefinition, value: string, ctx: ValidationContext): ValidationError | null {
  const datePart = value.slice(0, 10);
  if (def.type === 'datetime' ? !ISO_DATETIME.test(value) : !isValidIsoDate(datePart)) return { code: 'invalidDate' };
  const max = resolveDateLimit(def.validation?.notAfter, ctx);
  if (max && datePart > max) return { code: 'dateAfter', params: { max } };
  const min = resolveDateLimit(def.validation?.notBefore, ctx);
  if (min && datePart < min) return { code: 'dateBefore', params: { min } };
  return null;
}

export function validateField(def: UiFieldDefinition, value: unknown, ctx: ValidationContext): ValidationError | null {
  if (def.readOnly) return null;
  const empty = isEmptyValue(value) || (def.type === 'checkbox' && def.required && value !== true);
  if (empty) {
    if (!def.required) return null;
    if (def.type === 'localized' && def.languages?.length) {
      const primary = (value as Record<string, string> | undefined)?.[def.languages[0].code];
      if (primary && primary.trim()) return null;
    }
    return { code: def.type === 'select' || def.type === 'radio' || def.type === 'multiselect' ? 'requiredSelect' : 'required' };
  }

  switch (def.type) {
    case 'text':
    case 'textarea':
    case 'password':
    case 'email':
    case 'phone':
    case 'url': {
      const str = String(value);
      const len = textLength(str);
      if (def.minLength && len < def.minLength) return { code: 'minLength', params: { min: def.minLength } };
      if (def.maxLength && len > def.maxLength) return { code: 'maxLength', params: { max: def.maxLength } };
      if (def.type === 'email' && !EMAIL.test(str.trim())) return { code: 'invalidEmail' };
      if (def.type === 'phone' && !PHONE.test(str.trim())) return { code: 'invalidPhone' };
      if (def.type === 'url') {
        try {
          const u = new URL(str.trim());
          if (u.protocol !== 'https:' && u.protocol !== 'http:') return { code: 'invalidUrl' };
        } catch {
          return { code: 'invalidUrl' };
        }
      }
      if (def.pattern) {
        try {
          if (!new RegExp(def.pattern, 'u').test(str.trim())) return { code: 'pattern' };
        } catch {
          /* invalid pattern configuration: let the backend decide */
        }
      }
      return null;
    }
    case 'number': {
      const n = typeof value === 'number' ? value : Number(String(value).trim());
      if (!Number.isFinite(n)) return { code: 'invalidNumber' };
      if (def.min !== null && def.min !== undefined && n < def.min) return { code: 'min', params: { min: def.min } };
      if (def.max !== null && def.max !== undefined && n > def.max) return { code: 'max', params: { max: def.max } };
      return null;
    }
    case 'date':
    case 'datetime':
      return validateDate(def, String(value), ctx);
    case 'daterange': {
      const r = value as { from?: string | null; to?: string | null };
      for (const part of [r.from, r.to]) {
        if (part) {
          const err = validateDate({ ...def, type: 'date' }, part, ctx);
          if (err) return err;
        }
      }
      if (r.from && r.to && r.from > r.to) return { code: 'dateBefore', params: { min: r.from } };
      return null;
    }
    case 'select':
    case 'radio': {
      const allowed = ctx.allowedOptions?.[def.key] ?? def.staticOptions?.map((o) => o.value);
      if (allowed && !allowed.includes(String(value))) return { code: 'invalidOption' };
      return null;
    }
    case 'multiselect': {
      const arr = Array.isArray(value) ? value.map(String) : [];
      const allowed = ctx.allowedOptions?.[def.key] ?? def.staticOptions?.map((o) => o.value);
      if (allowed && arr.some((v) => !allowed.includes(v))) return { code: 'invalidOption' };
      const minItems = def.validation?.minItems;
      const maxItems = def.validation?.maxItems;
      if (minItems && arr.length < minItems) return { code: 'minItems', params: { min: minItems } };
      if (maxItems && arr.length > maxItems) return { code: 'maxItems', params: { max: maxItems } };
      return null;
    }
    default:
      return null;
  }
}

export function isFieldVisible(def: Pick<UiFieldDefinition, 'visibleWhen'>, scope: RuleScope): boolean {
  return evaluateRule(def.visibleWhen ?? null, scope);
}

/** Validates all visible fields; hidden fields are skipped (and stripped before submission). */
export function validateFields(defs: UiFieldDefinition[], values: Record<string, unknown>, ctx: Omit<ValidationContext, 'values'>, scope: RuleScope): ValidationErrors {
  const errors: ValidationErrors = {};
  for (const def of defs) {
    if (!isFieldVisible(def, scope)) continue;
    const err = validateField(def, values[def.key], { ...ctx, values });
    if (err) errors[def.key] = err;
  }
  return errors;
}

/** Returns only visible, non-empty values with strings trimmed (whitespace handling — spec §5.4). */
export function collectSubmittableValues(defs: UiFieldDefinition[], values: Record<string, unknown>, scope: RuleScope): Record<string, unknown> {
  const result: Record<string, unknown> = {};
  for (const def of defs) {
    if (!isFieldVisible(def, scope)) continue;
    const v = values[def.key];
    if (isEmptyValue(v) && def.type !== 'checkbox') continue;
    result[def.key] = typeof v === 'string' ? v.trim() : def.type === 'checkbox' ? v === true : v;
  }
  return result;
}
