import { describe, expect, it } from 'vitest';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import en from './en/common.json';
import am from './am/common.json';
import om from './om/common.json';

function flatten(obj: Record<string, unknown>, prefix = ''): string[] {
  return Object.entries(obj).flatMap(([k, v]) => (v && typeof v === 'object' ? flatten(v as Record<string, unknown>, `${prefix}${k}.`) : [`${prefix}${k}`]));
}

function placeholders(value: string): string[] {
  return (value.match(/\{\{\s*\w+\s*\}\}/g) ?? []).map((p) => p.replace(/\s/g, '')).sort();
}

function valueAt(obj: Record<string, unknown>, path: string): unknown {
  return path.split('.').reduce<unknown>((n, k) => (n && typeof n === 'object' ? (n as Record<string, unknown>)[k] : undefined), obj);
}

const enKeys = flatten(en).sort();

describe('localization resources', () => {
  for (const [name, resource] of [['am', am], ['om', om]] as const) {
    it(`${name} has exactly the same keys as en`, () => {
      expect(flatten(resource).sort()).toEqual(enKeys);
    });
    it(`${name} keeps every interpolation placeholder`, () => {
      for (const key of enKeys) {
        expect({ key, p: placeholders(String(valueAt(resource, key))) }).toEqual({ key, p: placeholders(String(valueAt(en, key))) });
      }
    });
  }

  it('every literal translation key used in the source exists in en', () => {
    const root = join(__dirname, '..');
    const files: string[] = [];
    const walk = (dir: string) => {
      for (const entry of readdirSync(dir)) {
        const full = join(dir, entry);
        if (statSync(full).isDirectory()) walk(full);
        else if (/\.tsx?$/.test(entry) && !/\.test\.tsx?$/.test(entry)) files.push(full);
      }
    };
    walk(root);
    const keySet = new Set(enKeys);
    const missing: string[] = [];
    const pattern = /\bt\(\s*'([a-zA-Z][\w.-]*)'/g;
    for (const file of files) {
      const text = readFileSync(file, 'utf8');
      for (const match of text.matchAll(pattern)) {
        const key = match[1];
        if (!keySet.has(key) && !keySet.has(`${key}_one`) && !keySet.has(`${key}_other`)) missing.push(`${key} (${file.slice(root.length)})`);
      }
    }
    expect(missing).toEqual([]);
  });
});
