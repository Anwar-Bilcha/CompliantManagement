import { useId, useRef, type ReactNode } from 'react';

export interface TabItem { key: string; label: ReactNode; content: ReactNode; badge?: ReactNode }

/** WAI-ARIA tabs with roving focus (arrow keys, Home/End). Controlled by the parent. */
export function Tabs({ items, active, onChange, label }: { items: TabItem[]; active: string; onChange: (key: string) => void; label: string }) {
  const baseId = useId();
  const listRef = useRef<HTMLDivElement>(null);
  const current = items.find((i) => i.key === active) ?? items[0];

  const onKeyDown = (event: React.KeyboardEvent) => {
    const idx = items.findIndex((i) => i.key === current.key);
    let next = -1;
    if (event.key === 'ArrowRight') next = (idx + 1) % items.length;
    if (event.key === 'ArrowLeft') next = (idx - 1 + items.length) % items.length;
    if (event.key === 'Home') next = 0;
    if (event.key === 'End') next = items.length - 1;
    if (next >= 0) {
      event.preventDefault();
      // Respect reading direction for arrow keys.
      if (document.documentElement.dir === 'rtl' && (event.key === 'ArrowRight' || event.key === 'ArrowLeft')) {
        next = event.key === 'ArrowRight' ? (idx - 1 + items.length) % items.length : (idx + 1) % items.length;
      }
      onChange(items[next].key);
      listRef.current?.querySelectorAll<HTMLButtonElement>('[role="tab"]')[next]?.focus();
    }
  };

  return (
    <div>
      <div className="tabs" role="tablist" aria-label={label} ref={listRef} onKeyDown={onKeyDown}>
        {items.map((item) => (
          <button
            key={item.key}
            type="button"
            role="tab"
            className="tab"
            id={`${baseId}-tab-${item.key}`}
            aria-controls={`${baseId}-panel-${item.key}`}
            aria-selected={item.key === current.key}
            tabIndex={item.key === current.key ? 0 : -1}
            onClick={() => onChange(item.key)}
          >
            <span className="cluster">
              {item.label}
              {item.badge}
            </span>
          </button>
        ))}
      </div>
      <div className="tab-panel" role="tabpanel" id={`${baseId}-panel-${current.key}`} aria-labelledby={`${baseId}-tab-${current.key}`} tabIndex={0}>
        {current.content}
      </div>
    </div>
  );
}
