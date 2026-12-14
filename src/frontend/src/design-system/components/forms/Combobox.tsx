import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ChevronDown, X } from 'lucide-react';
import type { Option } from '../../../core/api/contracts';

interface ComboboxBaseProps {
  id: string;
  options: Option[];
  loading?: boolean;
  /** Server-side search. When omitted, options are filtered locally. */
  onSearch?: (term: string) => void;
  placeholder?: string;
  disabled?: boolean;
  'aria-invalid'?: boolean;
  'aria-describedby'?: string;
  'aria-required'?: boolean;
}

interface SingleProps extends ComboboxBaseProps {
  multiple?: false;
  value: string | null | undefined;
  onChange: (value: string | null) => void;
}

interface MultiProps extends ComboboxBaseProps {
  multiple: true;
  value: string[];
  onChange: (value: string[]) => void;
}

export type ComboboxProps = SingleProps | MultiProps;

/**
 * Searchable selection (WAI-ARIA combobox pattern). Users may type to SEARCH existing options,
 * but the typed text is never submitted — only a selected option's value (spec §5.2).
 */
export function Combobox(props: ComboboxProps) {
  const { id, options, loading, onSearch, placeholder, disabled } = props;
  const { t } = useTranslation();
  const listId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const labelCache = useRef(new Map<string, string>());
  const [open, setOpen] = useState(false);
  const [text, setText] = useState('');
  const [activeIndex, setActiveIndex] = useState(-1);
  const [searching, setSearching] = useState(false);

  for (const o of options) labelCache.current.set(o.value, o.label);
  const labelOf = (value: string) => labelCache.current.get(value) ?? value;

  const selectedValues: string[] = props.multiple ? props.value : props.value ? [props.value] : [];
  const singleLabel = !props.multiple && props.value ? labelOf(props.value) : '';

  // Show the selected label whenever the user is not actively searching.
  useEffect(() => {
    if (!searching) setText(props.multiple ? '' : singleLabel);
  }, [singleLabel, searching, props.multiple]);

  const visible = useMemo(() => {
    const base = props.multiple ? options.filter((o) => !props.value.includes(o.value)) : options;
    if (onSearch || !searching || !text.trim()) return base;
    const term = text.trim().toLocaleLowerCase();
    return base.filter((o) => o.label.toLocaleLowerCase().includes(term));
  }, [options, onSearch, searching, text, props.multiple, props.value]);

  const select = (option: Option) => {
    if (props.multiple) {
      props.onChange([...props.value, option.value]);
      setText('');
      onSearch?.('');
    } else {
      props.onChange(option.value);
      setText(option.label);
      setOpen(false);
    }
    setSearching(false);
    setActiveIndex(-1);
  };

  const revert = () => {
    setSearching(false);
    setOpen(false);
    setActiveIndex(-1);
    if (!props.multiple) {
      if (!text.trim() && props.value) props.onChange(null);
      else setText(singleLabel);
    } else {
      setText('');
    }
    onSearch?.('');
  };

  const onKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        setOpen(true);
        setActiveIndex((i) => Math.min(visible.length - 1, i + 1));
        break;
      case 'ArrowUp':
        event.preventDefault();
        setActiveIndex((i) => Math.max(0, i - 1));
        break;
      case 'Enter':
        if (open && activeIndex >= 0 && visible[activeIndex]) {
          event.preventDefault();
          select(visible[activeIndex]);
        }
        break;
      case 'Escape':
        if (open) {
          event.preventDefault();
          revert();
        }
        break;
      case 'Backspace':
        if (props.multiple && !text && props.value.length) props.onChange(props.value.slice(0, -1));
        break;
      default:
        break;
    }
  };

  const activeId = open && activeIndex >= 0 && visible[activeIndex] ? `${listId}-opt-${activeIndex}` : undefined;

  return (
    <div className="stack-sm">
      {props.multiple && props.value.length > 0 && (
        <ul className="chips" aria-label={t('common.selected', { count: props.value.length })} style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {props.value.map((v) => (
            <li key={v} className="chip">
              <span>{labelOf(v)}</span>
              <button type="button" disabled={disabled} onClick={() => props.onChange(props.value.filter((x) => x !== v))} aria-label={t('common.removeItem', { name: labelOf(v) })}>
                <X size={14} aria-hidden="true" />
              </button>
            </li>
          ))}
        </ul>
      )}
      <div className="combobox">
        <input
          ref={inputRef}
          id={id}
          className="input"
          type="text"
          role="combobox"
          autoComplete="off"
          aria-autocomplete="list"
          aria-expanded={open}
          aria-controls={listId}
          aria-activedescendant={activeId}
          aria-invalid={props['aria-invalid']}
          aria-describedby={props['aria-describedby']}
          aria-required={props['aria-required']}
          placeholder={placeholder ?? t('common.searchPlaceholder')}
          disabled={disabled}
          value={text}
          onChange={(e) => {
            setText(e.target.value);
            setSearching(true);
            setOpen(true);
            setActiveIndex(0);
            onSearch?.(e.target.value);
          }}
          onFocus={() => setOpen(true)}
          onClick={() => setOpen(true)}
          onBlur={() => window.setTimeout(revert, 150)}
          onKeyDown={onKeyDown}
        />
        <button
          type="button"
          className="btn btn--ghost btn--icon combobox__toggle"
          tabIndex={-1}
          disabled={disabled}
          aria-label={t('actions.select')}
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => {
            setOpen((o) => !o);
            inputRef.current?.focus();
          }}
        >
          <ChevronDown size={18} aria-hidden="true" />
        </button>
        {open && !disabled && (
          <ul id={listId} role="listbox" className="listbox" aria-multiselectable={props.multiple || undefined}>
            {loading && <li className="listbox__status" role="presentation">{t('common.loadingOptions')}</li>}
            {!loading && visible.length === 0 && (
              <li className="listbox__status" role="presentation">{searching && text ? t('common.noMatches') : t('common.noOptions')}</li>
            )}
            {!loading &&
              visible.map((option, index) => (
                <li
                  key={option.value}
                  id={`${listId}-opt-${index}`}
                  role="option"
                  aria-selected={selectedValues.includes(option.value)}
                  className={`listbox__option${index === activeIndex ? ' listbox__option--active' : ''}`}
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => select(option)}
                  onMouseEnter={() => setActiveIndex(index)}
                >
                  <span>{option.label}</span>
                  {option.description && <span className="text-muted text-small">{option.description}</span>}
                </li>
              ))}
          </ul>
        )}
      </div>
    </div>
  );
}
