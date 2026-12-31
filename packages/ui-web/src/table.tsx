'use client';
import type { ReactNode } from 'react';
import { EmptyState, ErrorState, LoadingState } from './feedback';
import { Button } from './primitives';
import { t } from '@homebell/copy';

export interface Column<T> {
  key: string;
  header: ReactNode;
  cell: (row: T) => ReactNode;
  className?: string;
  /** Hide where the table is narrow: on phones, and beside a side panel on small laptops. */
  hideOnMobile?: boolean;
}

/**
 * Phones: each row becomes a card, so nothing is out of sight to the side. The first cell is the card's title; the
 * others show their heading (`data-label`) beside the value. The roles keep it a table for screen readers, which
 * lose it once the CSS display changes.
 */
export const stacked = {
  table: 'max-md:block',
  head: 'max-md:sr-only',
  body: 'max-md:block',
  row: 'max-md:relative max-md:block max-md:px-3 max-md:py-3',
  title: 'max-md:block max-md:px-0 max-md:pt-0 max-md:pb-1',
  cell: 'max-md:flex max-md:items-baseline max-md:justify-between max-md:gap-4 max-md:px-0 max-md:py-1 max-md:before:shrink-0 max-md:before:text-xs max-md:before:font-semibold max-md:before:text-text-muted max-md:before:content-[attr(data-label)]',
  value: 'max-md:min-w-0 max-md:text-end md:contents',
};

export interface DataTableProps<T> {
  columns: Array<Column<T>>;
  rows: T[] | undefined;
  rowKey: (row: T) => string;
  loading?: boolean;
  error?: string | null;
  onRetry?: () => void;
  empty?: { title: string; description?: ReactNode; action?: ReactNode };
  onRowClick?: (row: T) => void;
  caption?: string;
  footer?: ReactNode;
  /** Row shown in a side panel. */
  selectedKey?: string | null;
  /** No card of its own: the table sits inside another card. */
  bare?: boolean;
}

export function DataTable<T>({
  columns,
  rows,
  rowKey,
  loading,
  error,
  onRetry,
  empty,
  onRowClick,
  caption,
  footer,
  selectedKey,
  bare,
}: DataTableProps<T>) {
  if (error) return <ErrorState message={error} onRetry={onRetry} />;
  if (loading && !rows) return <LoadingState rows={5} />;
  if (rows && rows.length === 0 && empty) return <EmptyState {...empty} />;
  return (
    <div className={bare ? '' : 'overflow-hidden rounded-xl border border-border bg-surface'}>
      <div className="@container overflow-x-auto">
        <table role="table" className={`w-full text-start text-sm ${stacked.table}`}>
          {caption && <caption className="sr-only">{caption}</caption>}
          <thead role="rowgroup" className={`text-xs text-text-muted ${stacked.head}`}>
            <tr role="row">
              {columns.map((c) => (
                <th
                  key={c.key}
                  scope="col"
                  role="columnheader"
                  className={[
                    // Tamil words are long: its headings wrap so the table fits.
                    'whitespace-nowrap [&:lang(ta)]:whitespace-normal border-b border-border px-3 py-2.5 text-start font-bold',
                    c.hideOnMobile ? 'hidden @min-[704px]:table-cell' : '',
                    c.className ?? '',
                  ].join(' ')}
                >
                  {c.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody role="rowgroup" className={stacked.body}>
            {(rows ?? []).map((r) => (
              <tr
                role="row"
                key={rowKey(r)}
                aria-selected={selectedKey === undefined ? undefined : rowKey(r) === selectedKey}
                className={[
                  'border-b border-line',
                  stacked.row,
                  bare ? '' : 'last:border-b-0',
                  rowKey(r) === selectedKey ? 'bg-row-selected' : '',
                  onRowClick
                    ? 'cursor-pointer hover:bg-row-hover focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus'
                    : '',
                ].join(' ')}
                onClick={onRowClick ? () => onRowClick(r) : undefined}
                tabIndex={onRowClick ? 0 : undefined}
                onKeyDown={
                  onRowClick
                    ? (e) => {
                        // Only the row itself: let buttons/links inside the row handle their own keys.
                        if (e.target === e.currentTarget && (e.key === 'Enter' || e.key === ' ')) {
                          e.preventDefault();
                          onRowClick(r);
                        }
                      }
                    : undefined
                }
              >
                {columns.map((c, i) => (
                  <td
                    role="cell"
                    key={c.key}
                    data-label={typeof c.header === 'string' ? c.header : undefined}
                    className={[
                      'px-3 py-[11px] align-middle',
                      c.hideOnMobile
                        ? 'hidden @min-[704px]:table-cell'
                        : i === 0
                          ? stacked.title
                          : stacked.cell,
                      c.className ?? '',
                    ].join(' ')}
                  >
                    {i === 0 ? c.cell(r) : <div className={stacked.value}>{c.cell(r)}</div>}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {footer && <div className={bare ? 'pt-3' : 'border-t border-border px-4 py-3'}>{footer}</div>}
    </div>
  );
}

export function LoadMore({
  hasMore,
  loading,
  onClick,
  shown,
  total,
}: {
  hasMore: boolean;
  loading?: boolean;
  onClick: () => void;
  shown?: number;
  total?: number | null;
}) {
  return (
    <div className="flex items-center justify-between gap-2 text-sm text-text-muted">
      <span>
        {shown === undefined
          ? ''
          : total
            ? t('web.common.showingOf', { shown, total })
            : t('web.common.showing', { shown })}
      </span>
      {hasMore && (
        <Button variant="secondary" size="sm" loading={loading} onClick={onClick}>
          {t('web.common.loadMore')}
        </Button>
      )}
    </div>
  );
}
