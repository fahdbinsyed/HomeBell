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
  /** Hide on small screens. */
  hideOnMobile?: boolean;
}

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
      <div className="overflow-x-auto">
        <table className="w-full text-start text-sm">
          {caption && <caption className="sr-only">{caption}</caption>}
          <thead className="text-xs text-text-muted">
            <tr>
              {columns.map((c) => (
                <th
                  key={c.key}
                  scope="col"
                  className={[
                    'whitespace-nowrap border-b border-border px-3 py-2.5 text-start font-bold',
                    c.hideOnMobile ? 'hidden md:table-cell' : '',
                    c.className ?? '',
                  ].join(' ')}
                >
                  {c.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {(rows ?? []).map((r) => (
              <tr
                key={rowKey(r)}
                aria-selected={selectedKey === undefined ? undefined : rowKey(r) === selectedKey}
                className={[
                  'border-b border-line',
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
                {columns.map((c) => (
                  <td
                    key={c.key}
                    className={[
                      'px-3 py-[11px] align-middle',
                      c.hideOnMobile ? 'hidden md:table-cell' : '',
                      c.className ?? '',
                    ].join(' ')}
                  >
                    {c.cell(r)}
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
