/** Read/write nested values by dot path (e.g. 'colors.primary') without mutating the source. */
export function getPath(source: unknown, path: string): unknown {
  return path.split('.').reduce<unknown>((node, key) => (node && typeof node === 'object' ? (node as Record<string, unknown>)[key] : undefined), source);
}

export function setPath<T>(source: T, path: string, value: unknown): T {
  const keys = path.split('.');
  const clone: Record<string, unknown> = Array.isArray(source) ? ([...(source as unknown[])] as unknown as Record<string, unknown>) : { ...(source as Record<string, unknown>) };
  let node = clone;
  keys.forEach((key, idx) => {
    if (idx === keys.length - 1) {
      node[key] = value;
    } else {
      const next = node[key];
      node[key] = next && typeof next === 'object' ? { ...(next as Record<string, unknown>) } : {};
      node = node[key] as Record<string, unknown>;
    }
  });
  return clone as T;
}
