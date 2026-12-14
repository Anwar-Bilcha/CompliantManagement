import { describe, expect, it } from 'vitest';
import { evaluateRule, resolvePath } from './rules';

describe('rule evaluation', () => {
  const scope = { fields: { region: 'HR', isDetained: true, count: 3, tags: ['a', 'b'] }, subcategory: 'OTHER', panel: { status: 'concluded' } };

  it('resolves dotted paths', () => {
    expect(resolvePath(scope, 'fields.region')).toBe('HR');
    expect(resolvePath(scope, 'fields.missing.deep')).toBeUndefined();
  });

  it('supports comparison operators with loose typing', () => {
    expect(evaluateRule({ field: 'fields.region', op: 'eq', value: 'HR' }, scope)).toBe(true);
    expect(evaluateRule({ field: 'fields.isDetained', op: 'eq', value: 'true' }, scope)).toBe(true);
    expect(evaluateRule({ field: 'fields.region', op: 'neq', value: 'HR' }, scope)).toBe(false);
    expect(evaluateRule({ field: 'fields.count', op: 'gt', value: 2 }, scope)).toBe(true);
    expect(evaluateRule({ field: 'fields.count', op: 'lte', value: 2 }, scope)).toBe(false);
    expect(evaluateRule({ field: 'subcategory', op: 'in', value: ['OTHER', 'X'] }, scope)).toBe(true);
    expect(evaluateRule({ field: 'subcategory', op: 'notIn', value: ['OTHER'] }, scope)).toBe(false);
    expect(evaluateRule({ field: 'fields.tags', op: 'contains', value: 'b' }, scope)).toBe(true);
    expect(evaluateRule({ field: 'fields.unknown', op: 'exists' }, scope)).toBe(false);
    expect(evaluateRule({ field: 'fields.unknown', op: 'notExists' }, scope)).toBe(true);
  });

  it('combines conditions with all / any / not', () => {
    expect(evaluateRule({ all: [{ field: 'fields.region', op: 'eq', value: 'HR' }, { field: 'panel.status', op: 'eq', value: 'concluded' }] }, scope)).toBe(true);
    expect(evaluateRule({ any: [{ field: 'fields.region', op: 'eq', value: 'X' }, { field: 'subcategory', op: 'eq', value: 'OTHER' }] }, scope)).toBe(true);
    expect(evaluateRule({ not: { field: 'fields.region', op: 'eq', value: 'HR' } }, scope)).toBe(false);
  });

  it('treats a missing condition as always visible', () => {
    expect(evaluateRule(null, scope)).toBe(true);
  });
});

describe('rule evaluation robustness', () => {
  it('treats null composite keys as absent (server may serialize unused shapes as null)', () => {
    const leaf = { all: null, any: null, not: null, field: 'fields.region', op: 'eq', value: 'HR' } as unknown as Parameters<typeof evaluateRule>[0];
    expect(evaluateRule(leaf, { fields: { region: 'HR' } })).toBe(true);
    expect(evaluateRule(leaf, { fields: { region: 'OTHER' } })).toBe(false);
  });
});
