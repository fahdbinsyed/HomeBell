'use client';
import {
  useEffect,
  useRef,
  useState,
  useSyncExternalStore,
  type FocusEvent,
  type MouseEvent,
  type ReactNode,
} from 'react';
import { useLink } from './surfaces';
import { t } from '@homebell/copy';

const cx = (...p: Array<string | false | null | undefined>) => p.filter(Boolean).join(' ');

export interface NavItem {
  href: string;
  label: string;
  icon?: ReactNode;
  active?: boolean;
  badge?: ReactNode;
  /** Heading above the item. Neighbours with the same group share one heading. */
  group?: string;
}

const initialsOf = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .map((w) => w[0]!.toUpperCase())
    .filter((_, i, all) => i === 0 || i === all.length - 1)
    .join('');

const groupsOf = (nav: NavItem[]) => {
  const groups: Array<{ title?: string; items: NavItem[] }> = [];
  for (const n of nav) {
    const last = groups.at(-1);
    if (last && last.title === n.group) last.items.push(n);
    else groups.push({ title: n.group, items: [n] });
  }
  return groups;
};

function useMedia(query: string): boolean {
  return useSyncExternalStore(
    (changed) => {
      const m = window.matchMedia?.(query);
      m?.addEventListener('change', changed);
      return () => m?.removeEventListener('change', changed);
    },
    () => window.matchMedia?.(query).matches ?? false,
    () => false,
  );
}

const SIDEBAR_KEY = 'hb.sidebar';
type SidebarSize = 'full' | 'rail';

/** The saved choice, or null: then the screen width decides. Storage can be blocked, or absent on the server. */
const savedSize = (): SidebarSize | null => {
  try {
    const v = window.localStorage.getItem(SIDEBAR_KEY);
    return v === 'full' || v === 'rail' ? v : null;
  } catch {
    return null;
  }
};

type Tone = 'light' | 'dark';

function NavList({
  nav,
  tone,
  rail = false,
  drawer = false,
  onTip,
}: {
  nav: NavItem[];
  tone: Tone;
  /** Icons only; the label stays for screen readers and shows as a tooltip. */
  rail?: boolean;
  /** Touch screens keep the tall rows; the sidebar tightens them on short windows so the menu fits. */
  drawer?: boolean;
  onTip?: (tip: { label: string; top: number } | null) => void;
}) {
  const Link = useLink();
  const dark = tone === 'dark';
  return (
    <div
      className={cx(
        'flex flex-col',
        rail ? 'gap-3' : 'gap-5',
        !drawer && '[@media(max-height:820px)]:gap-2.5',
      )}
    >
      {groupsOf(nav).map((g, i) => (
        <div key={g.title ?? i}>
          {g.title && (
            <p
              className={cx(
                rail
                  ? 'sr-only'
                  : 'mb-1 px-3 text-xs font-bold leading-4 ' +
                      (dark ? 'text-[#A9C9C4]' : 'text-text-muted'),
              )}
            >
              {g.title}
            </p>
          )}
          {rail && i > 0 && (
            <div
              aria-hidden
              className={cx(
                'mx-2 mb-3 border-t [@media(max-height:820px)]:mb-2.5',
                dark ? 'border-white/15' : 'border-border',
              )}
            />
          )}
          <ul className="flex flex-col gap-0.5">
            {g.items.map((n) => {
              const show = (e: MouseEvent<HTMLElement> | FocusEvent<HTMLElement>) => {
                const box = e.currentTarget.getBoundingClientRect();
                onTip?.({ label: n.label, top: box.top + box.height / 2 });
              };
              const hide = () => onTip?.(null);
              return (
                <li
                  key={n.href}
                  onMouseEnter={rail ? show : undefined}
                  onMouseLeave={rail ? hide : undefined}
                  onFocus={rail ? show : undefined}
                  onBlur={rail ? hide : undefined}
                >
                  <Link
                    href={n.href}
                    aria-current={n.active ? 'page' : undefined}
                    className={cx(
                      'group relative flex min-h-11 items-center gap-3 rounded-md text-sm font-semibold leading-5 transition-colors',
                      rail ? 'justify-center' : 'px-3 py-2',
                      !drawer &&
                        '[@media(max-height:820px)]:min-h-9 [@media(max-height:820px)]:py-1.5',
                      dark
                        ? n.active
                          ? 'bg-white/12 text-white'
                          : 'text-[#DDE7E5] hover:bg-white/8 hover:text-white'
                        : n.active
                          ? 'bg-primary-soft text-primary'
                          : 'text-neutral-fg hover:bg-surface-muted hover:text-text',
                      dark && 'focus-visible:outline-accent',
                    )}
                  >
                    {n.active && (
                      <span
                        aria-hidden
                        className={cx(
                          'absolute inset-y-2.5 start-0 w-[3px] rounded-full',
                          dark ? 'bg-accent' : 'bg-primary',
                        )}
                      />
                    )}
                    {n.icon && (
                      <span
                        aria-hidden
                        className={cx(
                          'shrink-0 transition-colors',
                          dark
                            ? n.active
                              ? 'text-accent'
                              : 'text-[#A9C9C4] group-hover:text-white'
                            : !n.active && 'text-text-muted group-hover:text-text',
                        )}
                      >
                        {n.icon}
                      </span>
                    )}
                    <span className={rail ? 'sr-only' : 'min-w-0 flex-1 wrap-break-word'}>
                      {n.label}
                    </span>
                    {!rail && n.badge}
                  </Link>
                </li>
              );
            })}
          </ul>
        </div>
      ))}
    </div>
  );
}

function Avatar({ name }: { name?: string }) {
  return (
    <span
      aria-hidden
      className="flex size-9 shrink-0 items-center justify-center rounded-full bg-[#FDECDD] text-[13px] font-extrabold text-[#8A4A12]"
    >
      {name ? initialsOf(name) : '•'}
    </span>
  );
}

function Person({ name, role }: { name?: string; role?: ReactNode }) {
  return (
    <span className="flex min-w-0 flex-1 flex-col text-start">
      <span className="truncate text-sm font-bold leading-5">{name ?? t('web.shell.account')}</span>
      {role && <span className="truncate text-xs leading-4 opacity-75">{role}</span>}
    </span>
  );
}

/** The signed-in person at the foot of the sidebar; opens a panel with language, sign out and so on. */
function AccountMenu({
  name,
  role,
  tone,
  rail,
  children,
}: {
  name?: string;
  role?: ReactNode;
  tone: Tone;
  rail: boolean;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!open) return;
    const outside = (e: PointerEvent) => {
      if (!box.current?.contains(e.target as Node)) setOpen(false);
    };
    const escape = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      setOpen(false);
      button.current?.focus();
    };
    document.addEventListener('pointerdown', outside);
    document.addEventListener('keydown', escape);
    return () => {
      document.removeEventListener('pointerdown', outside);
      document.removeEventListener('keydown', escape);
    };
  }, [open]);
  const dark = tone === 'dark';
  return (
    <div ref={box} className="relative">
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-label={name ? t('web.shell.accountOf', { name }) : t('web.shell.account')}
        onClick={() => setOpen(!open)}
        className={cx(
          'flex w-full items-center gap-3 rounded-md p-2 transition-colors',
          rail && 'justify-center',
          dark
            ? 'text-white hover:bg-white/8 focus-visible:outline-accent'
            : 'hover:bg-surface-muted',
        )}
      >
        <Avatar name={name} />
        {!rail && (
          <>
            <Person name={name} role={role} />
            <svg
              width="16"
              height="16"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              className="shrink-0 opacity-70"
              aria-hidden
            >
              <path d="m8 9.5 4-4 4 4M8 14.5l4 4 4-4" />
            </svg>
          </>
        )}
      </button>
      {open && (
        <div className="absolute bottom-full start-0 z-10 mb-2 w-64 rounded-lg border border-border bg-surface p-3 text-text shadow-lg">
          {rail && (
            <div className="mb-3 flex border-b border-border pb-3">
              <Person name={name} role={role} />
            </div>
          )}
          {children}
        </div>
      )}
    </div>
  );
}

/**
 * App shell: a sidebar with the menu in groups and the account at its foot. On wide windows it folds down to
 * icons and the choice is remembered. Narrower ones keep the icons, and the full menu opens over the page, so
 * tables never lose room to it. Phones get a slim top bar and a drawer instead.
 */
export function AppShell({
  brand,
  brandMark,
  nav,
  user,
  userName,
  userRole,
  banner,
  children,
  tone = 'light',
}: {
  brand: ReactNode;
  /** The logo without its text, for the folded sidebar. */
  brandMark: ReactNode;
  nav: NavItem[];
  /** Account actions: language, sign out and so on. */
  user?: ReactNode;
  userName?: string;
  userRole?: ReactNode;
  banner?: ReactNode;
  children: ReactNode;
  /** `dark`: the owner panel's sidebar. */
  tone?: Tone;
}) {
  const [drawer, setDrawer] = useState(false);
  const dialog = useRef<HTMLDialogElement>(null);
  const [saved, setSaved] = useState(savedSize);
  const [tip, setTip] = useState<{ label: string; top: number } | null>(null);
  const hasSidebar = useMedia('(min-width: 1024px)');
  const roomy = useMedia('(min-width: 1400px)');
  const [over, setOver] = useState(false);
  const toggle = useRef<HTMLButtonElement>(null);
  const floating = !roomy && over;
  const rail = roomy ? saved === 'rail' : !over;
  const current = nav.find((n) => n.active)?.href;

  useEffect(() => {
    const d = dialog.current;
    if (!d) return;
    if (drawer && !d.open) d.showModal();
    if (!drawer && d.open) d.close();
  }, [drawer]);
  // A new page, or a window grown wide enough for the sidebar, closes the drawer.
  useEffect(() => setDrawer(false), [current, hasSidebar]);
  useEffect(() => setOver(false), [current, roomy]);

  const resize = () => {
    if (!roomy) {
      setOver(!over);
      setTip(null);
      return;
    }
    const next: SidebarSize = rail ? 'full' : 'rail';
    setSaved(next);
    setTip(null);
    try {
      window.localStorage.setItem(SIDEBAR_KEY, next);
    } catch {
      // Private window: the choice lasts until the page is reloaded.
    }
  };

  const dark = tone === 'dark';
  const surface = dark ? 'bg-text text-white' : 'bg-surface text-text';
  const edge = dark ? 'border-white/12' : 'border-border';
  const iconButton = cx(
    'flex size-10 shrink-0 items-center justify-center rounded-md',
    dark ? 'hover:bg-white/10 focus-visible:outline-accent' : 'hover:bg-surface-muted',
  );
  return (
    <div className="min-h-dvh bg-bg text-text lg:flex">
      <a
        href="#main"
        className="sr-only focus:not-sr-only focus:fixed focus:start-2 focus:top-2 focus:z-50 focus:rounded focus:bg-surface focus:px-3 focus:py-2 focus:text-text"
      >
        {t('web.shell.skip')}
      </a>

      <aside
        onKeyDown={(e) => {
          if (e.key !== 'Escape') return;
          setTip(null);
          // An open account panel takes the first Escape.
          if (!floating || e.currentTarget.querySelector('[aria-expanded="true"]')) return;
          setOver(false);
          toggle.current?.focus();
        }}
        onBlur={(e) => {
          if (e.relatedTarget && !e.currentTarget.contains(e.relatedTarget)) setOver(false);
        }}
        className={cx(
          'sticky top-0 z-30 hidden h-dvh shrink-0 lg:block print:hidden',
          rail || floating ? 'w-[76px]' : 'w-64',
        )}
      >
        {floating && (
          <div
            aria-hidden
            data-testid="sidebar-backdrop"
            onClick={() => setOver(false)}
            className="fixed inset-0 bg-black/40"
          />
        )}
        <div
          className={cx(
            'absolute inset-y-0 start-0 flex flex-col',
            surface,
            !dark && 'border-e border-border',
            rail ? 'w-full' : 'w-64',
            floating && 'shadow-xl',
          )}
        >
          <div
            className={cx('flex h-[72px] shrink-0 items-center', rail ? 'justify-center' : 'px-5')}
          >
            {rail ? brandMark : brand}
          </div>
          <button
            ref={toggle}
            type="button"
            onClick={resize}
            aria-label={rail ? t('web.shell.expand') : t('web.shell.collapse')}
            title={rail ? t('web.shell.expand') : t('web.shell.collapse')}
            className="absolute -end-3.5 top-[22px] z-10 flex size-7 items-center justify-center rounded-full border border-border-strong bg-surface text-neutral-fg shadow-sm hover:bg-primary-soft hover:text-primary"
          >
            <svg
              width="14"
              height="14"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2.5"
              strokeLinecap="round"
              strokeLinejoin="round"
              className={cx(rail ? 'rtl:-scale-x-100' : '-scale-x-100 rtl:scale-x-100')}
              aria-hidden
            >
              <path d="m9 5 7 7-7 7" />
            </svg>
          </button>
          <nav
            aria-label={t('web.shell.main')}
            onScroll={() => setTip(null)}
            onClick={(e) => (e.target as HTMLElement).closest('a') && setOver(false)}
            className={cx(
              'flex-1 overflow-y-auto overflow-x-hidden px-3 py-2',
              // The narrow rail has no room for a scrollbar; it still scrolls.
              rail ? '[scrollbar-width:none]' : '[scrollbar-width:thin]',
            )}
          >
            <NavList nav={nav} tone={tone} rail={rail} onTip={setTip} />
          </nav>
          {user && (
            <div className={cx('shrink-0 border-t p-3', edge)}>
              <AccountMenu name={userName} role={userRole} tone={tone} rail={rail}>
                {user}
              </AccountMenu>
            </div>
          )}
          {rail && tip && (
            <div
              aria-hidden
              style={{ top: tip.top }}
              className="pointer-events-none absolute start-full z-20 ms-2 -translate-y-1/2 whitespace-nowrap rounded-sm bg-text px-3 py-1.5 text-sm font-semibold text-white shadow-lg ring-1 ring-white/20"
            >
              {tip.label}
            </div>
          )}
        </div>
      </aside>

      <dialog
        ref={dialog}
        aria-label={t('web.shell.navigation')}
        onClose={() => setDrawer(false)}
        // The drawer fills the dialog, so a click on the dialog itself is a click on the backdrop.
        onClick={(e) => e.target === e.currentTarget && setDrawer(false)}
        className={cx(
          'fixed inset-y-0 start-0 end-auto m-0 h-dvh max-h-none w-80 max-w-[86vw] p-0 shadow-xl backdrop:bg-black/40',
          'transition-transform duration-200 starting:-translate-x-full rtl:starting:translate-x-full',
          surface,
        )}
      >
        {drawer && (
          <div className="flex h-full flex-col">
            <div className="flex h-16 shrink-0 items-center justify-between gap-2 ps-5 pe-3">
              {brand}
              <button
                type="button"
                onClick={() => setDrawer(false)}
                aria-label={t('web.shell.closeNav')}
                className={iconButton}
              >
                <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden>
                  <path
                    d="m6 6 12 12M18 6 6 18"
                    stroke="currentColor"
                    strokeWidth="2"
                    strokeLinecap="round"
                  />
                </svg>
              </button>
            </div>
            <nav
              aria-label={t('web.shell.main')}
              onClick={(e) => (e.target as HTMLElement).closest('a') && setDrawer(false)}
              className="flex-1 overflow-y-auto overscroll-contain px-3 py-2"
            >
              <NavList nav={nav} tone={tone} drawer />
            </nav>
            {user && (
              <div className={cx('shrink-0 border-t p-3', edge)}>
                <div className="mb-3 flex items-center gap-3 px-2">
                  <Avatar name={userName} />
                  <Person name={userName} role={userRole} />
                </div>
                <div
                  className={cx(
                    dark &&
                      '[&_button]:text-white! [&_button:hover]:bg-white/10! [&_button]:focus-visible:outline-accent',
                  )}
                >
                  {user}
                </div>
              </div>
            )}
          </div>
        )}
      </dialog>

      <div className="min-w-0 flex-1">
        <header
          className={cx(
            'sticky top-0 z-30 flex h-16 items-center gap-2 px-3 lg:hidden print:hidden',
            surface,
            !dark && 'border-b border-border',
          )}
        >
          <button
            type="button"
            onClick={() => setDrawer(true)}
            aria-label={t('web.shell.openNav')}
            className={iconButton}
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
        </header>
        {banner && (
          <div className="mx-auto flex max-w-[1440px] flex-col gap-2 px-4 pt-4 lg:px-6 2xl:px-8 lg:pt-6">
            {banner}
          </div>
        )}
        <main id="main" className="mx-auto max-w-[1440px] px-4 py-6 lg:px-6 2xl:px-8">
          {children}
        </main>
      </div>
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

/** The bell alone, e.g. in the folded sidebar. */
export function LogoMark({ tone = 'primary' }: { tone?: 'primary' | 'accent' }) {
  return (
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
  /** `accent`: amber mark for the owner panel's dark sidebar. */
  tone?: 'primary' | 'accent';
}) {
  const second = subtitle ?? (endorsement ? t('web.shell.poweredBy') : null);
  return (
    <span className="flex items-center gap-2.5">
      <LogoMark tone={tone} />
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
