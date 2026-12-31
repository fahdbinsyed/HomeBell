'use client';
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ComponentType,
  type ReactNode,
} from 'react';
import type { Tone } from '@homebell/design-tokens';
import { Button, Field, Input } from './primitives';
import { TONE_CLASS } from './feedback';
import { t } from '@homebell/copy';

const cx = (...p: Array<string | false | null | undefined>) => p.filter(Boolean).join(' ');

export function Card({
  title,
  description,
  actions,
  children,
  className,
  padded = true,
}: {
  title?: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
  children?: ReactNode;
  className?: string;
  padded?: boolean;
}) {
  return (
    <section className={cx('rounded-xl border border-border bg-surface', className)}>
      {(title || actions) && (
        <header className="flex flex-wrap items-start justify-between gap-3 px-[18px] pt-[18px]">
          <div>
            {title && <h2 className="text-lg font-extrabold text-text">{title}</h2>}
            {description && <p className="mt-0.5 text-sm text-text-muted">{description}</p>}
          </div>
          {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
        </header>
      )}
      <div className={padded ? cx('p-[18px]', !!(title || actions) && 'pt-3') : ''}>{children}</div>
    </section>
  );
}

const STAT_TONE: Record<Tone, string> = {
  neutral: '',
  info: 'text-info-fg',
  success: 'text-success-fg',
  warning: 'text-warning-strong',
  danger: 'text-danger-strong',
  brand: 'text-primary',
};

export function StatCard({
  label,
  value,
  hint,
  tone,
}: {
  label: string;
  value: ReactNode;
  hint?: ReactNode;
  tone?: Tone;
}) {
  return (
    <div
      className={cx(
        'flex min-w-0 flex-col gap-1 wrap-anywhere rounded-lg border border-border bg-surface px-4 py-3.5',
      )}
    >
      <p className="text-xs font-semibold text-text-muted">{label}</p>
      <p className={cx('text-[26px] font-extrabold leading-[33px]', tone && STAT_TONE[tone])}>
        {value}
      </p>
      {hint && <p className="text-xs text-text-muted">{hint}</p>}
    </div>
  );
}

/** List on the start side, panel on the end side; stacked on small screens. */
export function SplitLayout({ children, aside }: { children: ReactNode; aside?: ReactNode }) {
  return (
    <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,1fr)_320px] 2xl:grid-cols-[minmax(0,1fr)_380px]">
      <div className="flex min-w-0 flex-col gap-5">{children}</div>
      {aside && <aside className="flex min-w-0 flex-col gap-5">{aside}</aside>}
    </div>
  );
}

/** Body of a side panel: title with a status pill, then content. */
export function Panel({
  title,
  extra,
  children,
}: {
  title: ReactNode;
  extra?: ReactNode;
  children?: ReactNode;
}) {
  return (
    <section className="flex flex-col gap-3 rounded-xl border border-border bg-surface p-[18px]">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-lg font-extrabold leading-6">{title}</h2>
        {extra}
      </header>
      {children}
    </section>
  );
}

/** Placeholder while nothing is selected. */
export function PanelHint({ children }: { children: ReactNode }) {
  return (
    <div className="hidden rounded-xl border border-dashed border-border-strong p-6 text-center text-sm text-text-muted lg:block">
      {children}
    </div>
  );
}

export function KeyValue({
  items,
  columns = 2,
}: {
  items: Array<{ label: string; value: ReactNode }>;
  columns?: 1 | 2 | 3;
}) {
  return (
    <dl
      className={cx(
        'grid gap-x-6 gap-y-4',
        columns === 1 ? '' : columns === 2 ? 'sm:grid-cols-2' : 'sm:grid-cols-3',
      )}
    >
      {items.map((i) => (
        <div key={i.label}>
          <dt className="text-xs font-semibold text-text-muted">{i.label}</dt>
          <dd className="mt-1 text-sm text-text">{i.value}</dd>
        </div>
      ))}
    </dl>
  );
}

// ── Link indirection so ui-web stays framework-agnostic (apps pass next/link) ──
export type LinkLike = ComponentType<{
  href: string;
  className?: string;
  children: ReactNode;
  'aria-current'?: 'page';
}>;
const DefaultLink: LinkLike = ({ href, ...rest }) => <a href={href} {...rest} />;
const LinkContext = createContext<LinkLike>(DefaultLink);
export const LinkProvider = LinkContext.Provider;
export const useLink = () => useContext(LinkContext);

export function PageHeader({
  title,
  description,
  actions,
  breadcrumbs,
  badge,
}: {
  title: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
  breadcrumbs?: Array<{ label: string; href?: string }>;
  badge?: ReactNode;
}) {
  const Link = useLink();
  return (
    <div className="mb-[18px] flex flex-col gap-3">
      {breadcrumbs && (
        <nav aria-label={t('web.common.breadcrumb')} className="text-sm text-text-muted">
          <ol className="flex flex-wrap items-center gap-1">
            {breadcrumbs.map((b, i) => (
              <li key={b.label} className="flex items-center gap-1">
                {b.href ? (
                  <Link href={b.href} className="hover:text-text hover:underline">
                    {b.label}
                  </Link>
                ) : (
                  <span aria-current="page">{b.label}</span>
                )}
                {i < breadcrumbs.length - 1 && <span aria-hidden>/</span>}
              </li>
            ))}
          </ol>
        </nav>
      )}
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <div className="flex flex-wrap items-center gap-3">
            <h1 className="text-[26px] font-extrabold leading-[33px] text-text">{title}</h1>
            {badge}
          </div>
          {description && <p className="mt-0.5 max-w-3xl text-sm text-text-muted">{description}</p>}
        </div>
        {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
      </div>
    </div>
  );
}

export function TabLinks({
  tabs,
  active,
}: {
  tabs: Array<{ href: string; label: string; key: string }>;
  active: string;
}) {
  const Link = useLink();
  return (
    <nav
      aria-label={t('web.common.sections')}
      className="mb-6 flex gap-1 overflow-x-auto overflow-y-hidden border-b border-border"
    >
      {tabs.map((t) => (
        <Link
          key={t.key}
          href={t.href}
          aria-current={t.key === active ? 'page' : undefined}
          className={cx(
            '-mb-px whitespace-nowrap border-b-2 px-3 py-2 text-sm font-medium',
            t.key === active
              ? 'border-primary text-primary'
              : 'border-transparent text-text-muted hover:text-text',
          )}
        >
          {t.label}
        </Link>
      ))}
    </nav>
  );
}

// ── Dialogs ──────────────────────────────────────────────────────────────
export function Dialog({
  open,
  onClose,
  title,
  description,
  children,
  footer,
  size = 'md',
}: {
  open: boolean;
  onClose: () => void;
  title: string;
  description?: ReactNode;
  children?: ReactNode;
  footer?: ReactNode;
  size?: 'sm' | 'md' | 'lg';
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId(); // two dialogs can be open at once
  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (open && !d.open) d.showModal();
    if (!open && d.open) d.close();
  }, [open]);
  return (
    <dialog
      ref={ref}
      onClose={onClose}
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
      aria-labelledby={titleId}
      className={cx(
        'm-auto w-[calc(100%-2rem)] rounded-xl border border-border bg-surface p-0 text-text shadow-xl backdrop:bg-black/40',
        size === 'sm' ? 'max-w-md' : size === 'md' ? 'max-w-lg' : 'max-w-2xl',
      )}
    >
      {open && (
        <div className="flex max-h-[85vh] flex-col">
          <header className="border-b border-border px-5 py-4">
            <h2 id={titleId} className="text-lg font-extrabold">
              {title}
            </h2>
            {description && <p className="mt-1 text-sm text-text-muted">{description}</p>}
          </header>
          <div className="overflow-y-auto px-5 py-4">{children}</div>
          {footer && (
            <footer className="flex flex-wrap justify-end gap-2 border-t border-border px-5 py-3">
              {footer}
            </footer>
          )}
        </div>
      )}
    </dialog>
  );
}

/** Confirmation with optional type-to-confirm (destructive lifecycle actions). */
export function ConfirmDialog({
  open,
  onClose,
  onConfirm,
  title,
  description,
  confirmLabel,
  tone = 'primary',
  confirmText,
  loading,
  children,
}: {
  open: boolean;
  onClose: () => void;
  onConfirm: () => void;
  title: string;
  description?: ReactNode;
  confirmLabel?: string;
  tone?: 'primary' | 'danger';
  confirmText?: string;
  loading?: boolean;
  children?: ReactNode;
}) {
  const [typed, setTyped] = useState('');
  useEffect(() => {
    if (!open) setTyped('');
  }, [open]);
  const blocked = !!confirmText && typed !== confirmText;
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title={title}
      description={description}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            {t('web.common.cancel')}
          </Button>
          <Button
            variant={tone === 'danger' ? 'danger' : 'primary'}
            onClick={onConfirm}
            disabled={blocked}
            loading={loading}
          >
            {confirmLabel ?? t('web.common.confirm')}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        {children}
        {confirmText && (
          <Field label={t('web.common.typeToConfirm', { text: confirmText })}>
            {(p) => (
              <Input
                {...p}
                value={typed}
                onChange={(e) => setTyped(e.target.value)}
                autoComplete="off"
              />
            )}
          </Field>
        )}
      </div>
    </Dialog>
  );
}

// ── Toasts ───────────────────────────────────────────────────────────────
interface ToastItem {
  id: number;
  tone: Tone;
  message: string;
}
const ToastContext = createContext<(message: string, tone?: Tone) => void>(() => {});
export const useToast = () => useContext(ToastContext);

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([]);
  const push = useCallback((message: string, tone: Tone = 'success') => {
    const id = Date.now() + Math.random();
    setItems((xs) => [...xs, { id, tone, message }]);
    setTimeout(() => setItems((xs) => xs.filter((x) => x.id !== id)), 5000);
  }, []);
  return (
    <ToastContext.Provider value={push}>
      {children}
      <div
        aria-live="polite"
        className="pointer-events-none fixed bottom-4 left-1/2 z-50 flex w-full max-w-md -translate-x-1/2 flex-col gap-2 px-4"
      >
        {items.map((t) => (
          <div
            key={t.id}
            role="status"
            className={cx(
              'pointer-events-auto rounded-lg border px-4 py-3 text-sm font-medium shadow-lg',
              TONE_CLASS[t.tone],
            )}
          >
            {t.message}
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}
