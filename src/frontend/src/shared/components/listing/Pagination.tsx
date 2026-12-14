import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { ChevronLeft, ChevronRight, ChevronsLeft, ChevronsRight } from 'lucide-react';
import { Button } from '../../../design-system/components/Button';
import { useFormatters } from '../../../core/localization/format';

export function PageSizeSelector({ value, options, onChange }: { value: number; options: number[]; onChange: (value: number) => void }) {
  const { t } = useTranslation();
  const id = useId();
  const all = options.includes(value) ? options : [...options, value].sort((a, b) => a - b);
  return (
    <span className="page-size">
      <label htmlFor={id}>{t('listing.pageSize')}</label>
      <select id={id} className="select" value={value} onChange={(e) => onChange(Number(e.target.value))}>
        {all.map((o) => (
          <option key={o} value={o}>{o}</option>
        ))}
      </select>
    </span>
  );
}

/** Server-side pagination controls: first/previous/next/last, page indicator and total records (spec §7.3). */
export function Pagination({ page, totalPages, totalCount, onPage, children }: {
  page: number;
  totalPages: number;
  totalCount: number;
  onPage: (page: number) => void;
  children?: React.ReactNode;
}) {
  const { t } = useTranslation();
  const fmt = useFormatters();
  const last = Math.max(1, totalPages);
  return (
    <nav className="pagination" aria-label={t('listing.pagination')}>
      <span className="pagination__status" aria-live="polite">
        {t('listing.results', { count: totalCount, formatted: fmt.number(totalCount) })}
      </span>
      <div className="cluster-lg">
        {children}
        <div className="pagination__nav">
          <Button variant="ghost" iconOnly onClick={() => onPage(1)} disabled={page <= 1} aria-label={t('listing.firstPage')} icon={<ChevronsLeft size={18} className="flip-rtl" aria-hidden="true" />} />
          <Button variant="ghost" iconOnly onClick={() => onPage(page - 1)} disabled={page <= 1} aria-label={t('listing.previousPage')} icon={<ChevronLeft size={18} className="flip-rtl" aria-hidden="true" />} />
          <span className="pagination__status">{t('listing.pageStatus', { page: fmt.number(page), total: fmt.number(last) })}</span>
          <Button variant="ghost" iconOnly onClick={() => onPage(page + 1)} disabled={page >= last} aria-label={t('listing.nextPage')} icon={<ChevronRight size={18} className="flip-rtl" aria-hidden="true" />} />
          <Button variant="ghost" iconOnly onClick={() => onPage(last)} disabled={page >= last} aria-label={t('listing.lastPage')} icon={<ChevronsRight size={18} className="flip-rtl" aria-hidden="true" />} />
        </div>
      </div>
    </nav>
  );
}
