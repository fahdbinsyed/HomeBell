'use client';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useLink } from './surfaces';
import { t } from '@homebell/copy';

const cx = (...p: Array<string | false | null | undefined>) => p.filter(Boolean).join(' ');

export interface NavItem {
  href: string;
  label: string;
  icon?: ReactNode;
  active?: boolean;
  badge?: ReactNode;
}

const initialsOf = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .map((w) => w[0]!.toUpperCase())
    .filter((_, i, all) => i === 0 || i === all.length - 1)
    .join('');

/**
 * App shell: one top bar with the navigation; drawer on small screens, and also on wide ones when the
 * menu does not fit on one row (long labels, such as Tamil); skip link; banner slot.
 */
export function AppShell({
  brand,
  nav,
  user,
  userName,
  banner,
  children,
  tone = 'light',
}: {
  brand: ReactNode;
  nav: NavItem[];
  user?: ReactNode;
  /** Shown as initials; opens the `user` panel. */
  userName?: string;
  banner?: ReactNode;
  children: ReactNode;
  /** `dark`: the owner panel's header. */
  tone?: 'light' | 'dark';
}) {
  const [open, setOpen] = useState(false);
  // True when the one-row menu overflows; the menu button and drawer take over.
  const [compact, setCompact] = useState(false);
  const navRef = useRef<HTMLElement>(null);
  useEffect(() => {
    const el = navRef.current;
    if (!el || typeof ResizeObserver === 'undefined') return;
    // The menu stays laid out (hidden) while compact, so it can be measured again on resize.
    const check = () => setCompact(el.scrollWidth > el.clientWidth + 1);
    const ro = new ResizeObserver(check);
    ro.observe(el);
    check();
    return () => ro.disconnect();
  }, [nav]);
  const Link = useLink();
  const darkBar = tone === 'dark';
  const links = (bar: boolean) =>
    nav.map((n) => (
      <Link
        key={n.href}
        href={n.href}
        aria-current={n.active ? 'page' : undefined}
        className={cx(
          'flex items-center gap-2 whitespace-nowrap rounded-md px-3 py-2.5 text-sm font-semibold leading-[18px]',
          bar && darkBar
            ? n.active
              ? 'bg-surface text-text'
              : 'text-[#DDE7E5] hover:bg-white/10'
            : n.active
              ? 'bg-primary-soft text-primary'
              : 'text-neutral-fg hover:bg-surface-muted',
        )}
      >
        {n.icon && (
          <span className="size-5" aria-hidden>
            {n.icon}
          </span>
        )}
        {n.label}
        {n.badge}
      </Link>
    ));
  return (
    <div className="min-h-dvh bg-bg text-text">
      <a
        href="#main"
        className="sr-only focus:not-sr-only focus:fixed focus:start-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:px-3 focus:py-2"
      >
        {t('web.shell.skip')}
      </a>
      <header
        className={cx(
          'sticky top-0 z-30',
          darkBar ? 'bg-text text-white' : 'border-b border-border bg-surface',
        )}
      >
        <div className="mx-auto flex max-w-[1440px] items-center gap-4 px-4 py-3 lg:px-6">
          <button
            type="button"
            onClick={() => setOpen(true)}
            className={cx('rounded-md p-2', !compact && 'lg:hidden')}
            aria-label={t('web.shell.openNav')}
          >
            <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden>
              <path
                d="M3 6h18M3 12h18M3 18h18"
                stroke="currentColor"
                strokeWidth="2"
                strokeLinecap="round"
              />
            </svg>
          </button>
          {brand}
          <nav
            ref={navRef}
            aria-label={t('web.shell.main')}
            aria-hidden={compact || undefined}
            inert={compact}
            className={cx(
              // Padding with a matching negative margin keeps focus rings clear of the overflow clip.
              '-m-1 hidden min-w-0 flex-1 flex-nowrap gap-0.5 overflow-hidden p-1 lg:flex',
              compact && 'invisible',
            )}
          >
            {links(true)}
          </nav>
          {user && (
            <details className="relative ms-auto hidden lg:block">
              <summary
                aria-label={
                  userName ? t('web.shell.accountOf', { name: userName }) : t('web.shell.account')
                }
                className="flex size-[34px] cursor-pointer list-none items-center justify-center rounded-full bg-[#FDECDD] text-[13px] font-extrabold text-[#8A4A12] [&::-webkit-details-marker]:hidden"
              >
                {userName ? initialsOf(userName) : '•'}
              </summary>
              <div className="absolute end-0 top-11 w-72 rounded-lg border border-border bg-surface p-4 text-text shadow-lg">
                {user}
              </div>
            </details>
          )}
        </div>
      </header>
      {open && (
        <div
          className={cx('fixed inset-0 z-40', !compact && 'lg:hidden')}
          role="dialog"
          aria-modal="true"
          aria-label={t('web.shell.navigation')}
        >
          <button
            type="button"
            aria-label={t('web.shell.closeNav')}
            className="absolute inset-0 bg-black/40"
            onClick={() => setOpen(false)}
          />
          <aside
            className="absolute inset-y-0 start-0 flex w-72 flex-col bg-surface"
            onClick={() => setOpen(false)}
          >
            <nav
              aria-label={t('web.shell.main')}
              className="flex flex-1 flex-col gap-0.5 overflow-y-auto p-3"
            >
              {links(false)}
            </nav>
            {user && <div className="border-t border-border p-3">{user}</div>}
          </aside>
        </div>
      )}
      {banner && (
        <div className="mx-auto flex max-w-[1440px] flex-col gap-2 px-4 pt-4 lg:px-6">{banner}</div>
      )}
      <main id="main" className="mx-auto max-w-[1440px] px-4 py-6 lg:px-6">
        {children}
      </main>
    </div>
  );
}

/** Minimal centred layout for sign-in screens. */
export function AuthLayout({
  brand,
  title,
  subtitle,
  children,
  footer,
}: {
  brand: ReactNode;
  title: string;
  subtitle?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
}) {
  return (
    <div className="flex min-h-dvh items-center justify-center bg-bg px-4 py-10 text-text">
      <div className="w-full max-w-md">
        <div className="mb-6 flex justify-center">{brand}</div>
        <div className="rounded-xl border border-border bg-surface p-6 shadow-sm sm:p-8">
          <h1 className="text-xl font-extrabold">{title}</h1>
          {subtitle && <p className="mt-1 text-sm text-text-muted">{subtitle}</p>}
          <div className="mt-6">{children}</div>
        </div>
        {footer && <div className="mt-6 text-center text-xs text-text-muted">{footer}</div>}
      </div>
    </div>
  );
}

export function Logo({
  product,
  subtitle,
  endorsement = true,
  tone = 'primary',
}: {
  product: string;
  /** Second line, e.g. the school name. Replaces the endorsement. */
  subtitle?: ReactNode;
  endorsement?: boolean;
  /** `accent`: amber mark for the owner panel's dark header. */
  tone?: 'primary' | 'accent';
}) {
  const second = subtitle ?? (endorsement ? t('web.shell.poweredBy') : null);
  return (
    <span className="flex items-center gap-2.5">
      <span
        className={cx(
          'flex size-9 shrink-0 items-center justify-center rounded-md',
          tone === 'accent' ? 'bg-accent text-accent-text' : 'bg-primary text-primary-text',
        )}
      >
        <svg
          width="20"
          height="20"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden
        >
          <path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9" />
          <path d="M10.3 21a1.94 1.94 0 0 0 3.4 0" />
        </svg>
      </span>
      <span className="flex min-w-0 flex-col">
        <span className="whitespace-nowrap text-base font-bold leading-5">
          HomeBell{product && ` ${product}`}
        </span>
        {second && (
          <span className="max-w-48 truncate text-xs font-semibold leading-[15px] opacity-70">
            {second}
          </span>
        )}
      </span>
    </span>
  );
}

/** "Page not found", in the app's own look (Next.js shows a plain black page otherwise). */
export function NotFoundPage({ brand, homeHref = '/' }: { brand: ReactNode; homeHref?: string }) {
  return (
    <AuthLayout brand={brand} title={t('web.notFound.title')} subtitle={t('web.notFound.text')}>
      <a
        href={homeHref}
        className="inline-flex h-[42px] items-center justify-center rounded-md border border-transparent bg-primary px-4 text-sm font-bold text-primary-text hover:bg-primary-hover"
      >
        {t('web.notFound.home')}
      </a>
    </AuthLayout>
  );
}
