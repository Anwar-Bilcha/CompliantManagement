import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Search, X } from 'lucide-react';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';

/** Debounced keyword search. Searching is always performed by the backend across the full dataset. */
export function SearchBar({ value, onChange, placeholder, id }: { value: string; onChange: (value: string) => void; placeholder?: string; id: string }) {
  const { t } = useTranslation();
  const [text, setText] = useState(value);
  const debounced = useDebouncedValue(text, 400);

  useEffect(() => setText(value), [value]);
  useEffect(() => {
    if (debounced.trim() !== value) onChange(debounced.trim());
  }, [debounced]); // only react to the debounced text, not to every prop change

  return (
    <form role="search" className="listing-toolbar__search" onSubmit={(e) => { e.preventDefault(); onChange(text.trim()); }}>
      <label htmlFor={id} className="visually-hidden">{t('listing.search')}</label>
      <div className="input-group">
        <span className="input-group__icon"><Search size={18} aria-hidden="true" /></span>
        <input id={id} type="search" className="input" value={text} placeholder={placeholder ?? t('listing.searchPlaceholder')} maxLength={200} onChange={(e) => setText(e.target.value)} />
        {text && (
          <button type="button" className="btn btn--ghost btn--icon btn--sm input-group__action" onClick={() => { setText(''); onChange(''); }} aria-label={t('actions.clear')}>
            <X size={16} aria-hidden="true" />
          </button>
        )}
      </div>
    </form>
  );
}
