import type { ReactNode } from 'react';

export interface KeyValueItem { key: string; term: ReactNode; value: ReactNode; hidden?: boolean }

export function KeyValueList({ items }: { items: KeyValueItem[] }) {
  return (
    <dl className="kv">
      {items
        .filter((i) => !i.hidden)
        .map((item) => (
          <div className="kv__item" key={item.key}>
            <dt className="kv__term">{item.term}</dt>
            <dd className="kv__value">{item.value === null || item.value === undefined || item.value === '' ? '—' : item.value}</dd>
          </div>
        ))}
    </dl>
  );
}
