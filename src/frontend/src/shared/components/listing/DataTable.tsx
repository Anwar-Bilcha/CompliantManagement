import type { ReactNode } from 'react';
import { Link, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { EllipsisVertical } from 'lucide-react';
import { Button } from '../../../design-system/components/Button';
import { Menu, type MenuItem } from '../../../design-system/components/Menu';
import { ColumnSorter, ariaSort } from './ColumnSorter';
import type { SortSpec } from '../../hooks/useListingState';

export interface ListingColumn<T> {
  key: string;
  header: string;
  render: (row: T) => ReactNode;
  /** Backend sort field; omit for non-sortable columns. */
  sortKey?: string;
  align?: 'start' | 'end';
  defaultHidden?: boolean;
  /** Title of the mobile card. Exactly one column should be primary. */
  primary?: boolean;
  /** Shown on mobile cards without expanding. */
  essential?: boolean;
}

export interface RowAction<T> {
  key: string;
  label: string;
  icon?: ReactNode;
  to?: (row: T) => string;
  onSelect?: (row: T) => void;
  visible?: (row: T) => boolean;
  tone?: 'danger';
}

interface DataTableProps<T> {
  rows: T[];
  columns: ListingColumn<T>[];
  rowKey: (row: T) => string;
  rowLink?: (row: T) => string;
  rowLabel?: (row: T) => string;
  rowActions?: RowAction<T>[];
  sort: SortSpec[];
  onSort: (sort: SortSpec[]) => void;
  compact: boolean;
  caption: string;
}

function actionItems<T>(row: T, actions: RowAction<T>[] = []): MenuItem[] {
  return actions
    .filter((a) => !a.visible || a.visible(row))
    .map((a) => ({ key: a.key, label: a.label, icon: a.icon, tone: a.tone, to: a.to?.(row), onSelect: a.onSelect ? () => a.onSelect?.(row) : undefined }));
}

function RowActionsMenu<T>({ row, actions, label }: { row: T; actions?: RowAction<T>[]; label: string }) {
  const { t } = useTranslation();
  const items = actionItems(row, actions);
  if (!items.length) return null;
  return (
    <Menu
      label={t('actions.actionsFor', { name: label })}
      items={items}
      trigger={(props) => <Button {...props} variant="ghost" iconOnly aria-label={t('actions.actionsFor', { name: label })} icon={<EllipsisVertical size={18} aria-hidden="true" />} />}
    />
  );
}

/**
 * One table implementation for every listing (spec §7). Wide tables become cards on small screens
 * so nothing overflows the viewport (spec §8.2).
 */
export function DataTable<T>({ rows, columns, rowKey, rowLink, rowLabel, rowActions, sort, onSort, compact, caption }: DataTableProps<T>) {
  const navigate = useNavigate();
  const { t } = useTranslation();
  const primary = columns.find((c) => c.primary) ?? columns[0];
  const hasActions = !!rowActions?.length;

  if (compact) {
    const essential = columns.filter((c) => c !== primary && c.essential);
    const secondary = columns.filter((c) => c !== primary && !c.essential);
    return (
      <ul className="record-cards" aria-label={caption}>
        {rows.map((row) => {
          const label = rowLabel?.(row) ?? String(rowKey(row));
          const link = rowLink?.(row);
          return (
            <li key={rowKey(row)} className="record-card">
              <div className="record-card__head">
                <div className="record-card__title">{link ? <Link to={link}>{primary.render(row)}</Link> : primary.render(row)}</div>
                {hasActions && <RowActionsMenu row={row} actions={rowActions} label={label} />}
              </div>
              {essential.length > 0 && (
                <dl className="record-card__fields">
                  {essential.map((c) => (
                    <div key={c.key} className="kv__item">
                      <dt className="kv__term">{c.header}</dt>
                      <dd className="kv__value">{c.render(row)}</dd>
                    </div>
                  ))}
                </dl>
              )}
              {secondary.length > 0 && (
                <details>
                  <summary>{t('actions.showMore')}</summary>
                  <dl className="record-card__fields">
                    {secondary.map((c) => (
                      <div key={c.key} className="kv__item">
                        <dt className="kv__term">{c.header}</dt>
                        <dd className="kv__value">{c.render(row)}</dd>
                      </div>
                    ))}
                  </dl>
                </details>
              )}
            </li>
          );
        })}
      </ul>
    );
  }

  return (
    <div className="table-wrap">
      <table className="table">
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            {columns.map((c) => (
              <th key={c.key} scope="col" aria-sort={ariaSort(sort, c.sortKey)} className={c.align === 'end' ? 'table__cell--end' : undefined}>
                {c.sortKey ? <ColumnSorter label={c.header} field={c.sortKey} sort={sort} onSort={onSort} /> : c.header}
              </th>
            ))}
            {hasActions && (
              <th scope="col" className="table__cell--end">
                <span className="visually-hidden">{t('listing.rowActions')}</span>
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => {
            const link = rowLink?.(row);
            const label = rowLabel?.(row) ?? String(rowKey(row));
            return (
              <tr
                key={rowKey(row)}
                className={link ? 'table__row--clickable' : undefined}
                onClick={(e) => {
                  if (!link) return;
                  const target = e.target as HTMLElement;
                  if (target.closest('a, button, input, select, textarea, [role="menu"]')) return;
                  navigate(link);
                }}
              >
                {columns.map((c) => (
                  <td key={c.key} className={c.align === 'end' ? 'table__cell--end' : undefined}>
                    {c === primary && link ? (
                      <Link to={link} className="table__row-link">
                        {c.render(row)}
                      </Link>
                    ) : (
                      c.render(row)
                    )}
                  </td>
                ))}
                {hasActions && (
                  <td className="table__cell--end">
                    <RowActionsMenu row={row} actions={rowActions} label={label} />
                  </td>
                )}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
