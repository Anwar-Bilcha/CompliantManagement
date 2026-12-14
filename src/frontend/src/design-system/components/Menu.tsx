import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { Check } from 'lucide-react';

export interface MenuItem {
  key: string;
  label: string;
  icon?: ReactNode;
  onSelect?: () => void;
  to?: string;
  tone?: 'danger';
  disabled?: boolean;
  separatorBefore?: boolean;
  /** When defined, the item is a checkable option (menuitemcheckbox). */
  checked?: boolean;
  /** Keep the menu open after selection (useful for checkable items). */
  keepOpen?: boolean;
}

/**
 * Click/keyboard-operated menu (never hover-only — spec §8.4). Arrow keys move between items, Escape closes.
 */
export function Menu({ trigger, items, align = 'end', label }: {
  trigger: (props: { onClick: () => void; 'aria-expanded': boolean; 'aria-haspopup': 'menu'; 'aria-controls': string; ref: React.Ref<HTMLButtonElement> }) => ReactNode;
  items: MenuItem[];
  align?: 'start' | 'end';
  label?: string;
}) {
  const [open, setOpen] = useState(false);
  const id = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLUListElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDocClick = (e: MouseEvent) => {
      if (!rootRef.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', onDocClick);
    const first = listRef.current?.querySelector<HTMLElement>('[role^="menuitem"]:not([disabled])');
    first?.focus();
    return () => document.removeEventListener('mousedown', onDocClick);
  }, [open]);

  const close = (focusTrigger = true) => {
    setOpen(false);
    if (focusTrigger) triggerRef.current?.focus();
  };

  const onKeyDown = (event: React.KeyboardEvent) => {
    const nodes = Array.from(listRef.current?.querySelectorAll<HTMLElement>('[role^="menuitem"]:not([disabled])') ?? []);
    const index = nodes.indexOf(document.activeElement as HTMLElement);
    if (event.key === 'Escape') {
      event.preventDefault();
      close();
    } else if (event.key === 'ArrowDown') {
      event.preventDefault();
      nodes[(index + 1) % nodes.length]?.focus();
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      nodes[(index - 1 + nodes.length) % nodes.length]?.focus();
    } else if (event.key === 'Tab') {
      setOpen(false);
    }
  };

  return (
    <div className="menu" ref={rootRef}>
      {trigger({ onClick: () => setOpen((o) => !o), 'aria-expanded': open, 'aria-haspopup': 'menu', 'aria-controls': id, ref: triggerRef })}
      {open && (
        <ul id={id} ref={listRef} role="menu" aria-label={label} className={`menu__list${align === 'start' ? ' menu__list--start' : ''}`} onKeyDown={onKeyDown}>
          {items.map((item) => (
            <li key={item.key} role="none">
              {item.separatorBefore && <div className="menu__separator" role="separator" />}
              {item.to ? (
                <Link role="menuitem" to={item.to} className={`menu__item${item.tone === 'danger' ? ' menu__item--danger' : ''}`} onClick={() => close(false)}>
                  {item.icon}
                  <span>{item.label}</span>
                </Link>
              ) : (
                <button
                  role={item.checked === undefined ? 'menuitem' : 'menuitemcheckbox'}
                  aria-checked={item.checked}
                  type="button"
                  disabled={item.disabled}
                  className={`menu__item${item.tone === 'danger' ? ' menu__item--danger' : ''}`}
                  onClick={() => {
                    if (!item.keepOpen) close();
                    item.onSelect?.();
                  }}
                >
                  {item.checked !== undefined && <Check size={16} aria-hidden="true" style={{ visibility: item.checked ? 'visible' : 'hidden' }} />}
                  {item.icon}
                  <span>{item.label}</span>
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
