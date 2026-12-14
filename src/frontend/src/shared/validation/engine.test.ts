import { describe, expect, it } from 'vitest';
import { collectSubmittableValues, isEmptyValue, resolveDateLimit, textLength, validateField, validateFields, type UiFieldDefinition } from './engine';

const ctx = { values: {}, today: '2026-03-14' };

describe('validation engine', () => {
  it('enforces required values, treating whitespace as empty', () => {
    const def: UiFieldDefinition = { key: 'name', type: 'text', label: 'Name', required: true };
    expect(validateField(def, '   ', ctx)?.code).toBe('required');
    expect(validateField(def, 'Abebe', ctx)).toBeNull();
    expect(validateField({ ...def, type: 'select' }, null, ctx)?.code).toBe('requiredSelect');
  });

  it('counts Ethiopic text by code points for length rules', () => {
    const def: UiFieldDefinition = { key: 'd', type: 'textarea', label: 'D', required: true, minLength: 5, maxLength: 8 };
    expect(textLength('ቅሬታዬ')).toBe(4);
    expect(validateField(def, 'ቅሬታዬ', ctx)).toEqual({ code: 'minLength', params: { min: 5 } });
    expect(validateField(def, 'ቅሬታዬ ነው', ctx)).toBeNull();
    expect(validateField(def, 'ቅሬታዬ ይህ ነው', ctx)).toEqual({ code: 'maxLength', params: { max: 8 } });
  });

  it('applies patterns, email and phone formats', () => {
    expect(validateField({ key: 'f', type: 'text', label: 'F', required: false, pattern: '^[A-Za-z0-9/\\-]+$' }, 'AB/12', ctx)).toBeNull();
    expect(validateField({ key: 'f', type: 'text', label: 'F', required: false, pattern: '^[A-Za-z0-9/\\-]+$' }, 'AB 12', ctx)?.code).toBe('pattern');
    expect(validateField({ key: 'e', type: 'email', label: 'E', required: false }, 'not-an-email', ctx)?.code).toBe('invalidEmail');
    expect(validateField({ key: 'p', type: 'phone', label: 'P', required: false }, '+251 911 234567', ctx)).toBeNull();
    expect(validateField({ key: 'p', type: 'phone', label: 'P', required: false }, 'call me', ctx)?.code).toBe('invalidPhone');
  });

  it('validates numeric ranges', () => {
    const def: UiFieldDefinition = { key: 'n', type: 'number', label: 'N', required: true, min: 1, max: 100 };
    expect(validateField(def, 0, ctx)?.code).toBe('min');
    expect(validateField(def, 101, ctx)?.code).toBe('max');
    expect(validateField(def, 'abc', ctx)?.code).toBe('invalidNumber');
    expect(validateField(def, 50, ctx)).toBeNull();
  });

  it('enforces date limits including "today" and relations to other fields', () => {
    const def: UiFieldDefinition = { key: 'incidentDate', type: 'date', label: 'Date', required: true, validation: { notAfter: 'today' } };
    expect(validateField(def, '2026-03-15', ctx)).toEqual({ code: 'dateAfter', params: { max: '2026-03-14' } });
    expect(validateField(def, '2026-02-30', ctx)?.code).toBe('invalidDate');
    expect(validateField(def, '2026-03-14', ctx)).toBeNull();
    const appeal: UiFieldDefinition = { key: 'appealDate', type: 'date', label: 'Appeal', required: true, validation: { notBefore: 'field:decisionDate' } };
    const values = { decisionDate: '2026-03-10' };
    expect(validateField(appeal, '2026-03-09', { ...ctx, values })).toEqual({ code: 'dateBefore', params: { min: '2026-03-10' } });
    expect(resolveDateLimit('field:missing', { ...ctx, values })).toBeNull();
  });

  it('rejects categorical values outside the authorized option set', () => {
    const def: UiFieldDefinition = { key: 'priority', type: 'select', label: 'P', required: true };
    expect(validateField(def, 'made-up', { ...ctx, allowedOptions: { priority: ['low', 'high'] } })?.code).toBe('invalidOption');
    expect(validateField(def, 'low', { ...ctx, allowedOptions: { priority: ['low', 'high'] } })).toBeNull();
    const multi: UiFieldDefinition = { key: 'm', type: 'multiselect', label: 'M', required: true, staticOptions: [{ value: 'a', label: 'A' }, { value: 'b', label: 'B' }], validation: { minItems: 2 } };
    expect(validateField(multi, ['a'], ctx)?.code).toBe('minItems');
    expect(validateField(multi, ['a', 'x'], ctx)?.code).toBe('invalidOption');
  });

  it('skips hidden fields and strips them from submission', () => {
    const defs: UiFieldDefinition[] = [
      { key: 'isDetained', type: 'checkbox', label: 'Detained', required: false },
      { key: 'detentionStartDate', type: 'date', label: 'Start', required: true, visibleWhen: { field: 'fields.isDetained', op: 'eq', value: true } },
    ];
    const hidden = { isDetained: false, detentionStartDate: '2026-01-01' };
    expect(validateFields(defs, { isDetained: false }, { today: ctx.today }, { fields: { isDetained: false } })).toEqual({});
    expect(collectSubmittableValues(defs, hidden, { fields: hidden })).toEqual({ isDetained: false });
    expect(validateFields(defs, { isDetained: true }, { today: ctx.today }, { fields: { isDetained: true } }).detentionStartDate?.code).toBe('required');
  });

  it('detects empty values of every shape', () => {
    expect(isEmptyValue([])).toBe(true);
    expect(isEmptyValue({ from: null, to: null })).toBe(true);
    expect(isEmptyValue({ en: '', am: '' })).toBe(true);
    expect(isEmptyValue(0)).toBe(false);
  });
});
