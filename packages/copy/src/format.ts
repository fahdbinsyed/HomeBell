/** Formatting in the chosen language, shared by web and mobile (Intl only; no date library). */
import { getLanguage, languageOf, t, type LanguageCode } from './i18n';

/** Intl tag of the chosen language (or `lang`). English keeps the device's own English (en-US, en-IN…) for date order. */
const locale = (lang: LanguageCode = getLanguage()) => {
  if (lang !== 'en') return languageOf(lang).intl;
  const device = typeof navigator !== 'undefined' ? navigator.language : undefined;
  return device?.toLowerCase().startsWith('en') ? device : 'en-US';
};

export const formatDate = (
  iso: string | null | undefined,
  opts: Intl.DateTimeFormatOptions = { dateStyle: 'medium' },
  lang?: LanguageCode,
): string =>
  iso
    ? new Intl.DateTimeFormat(locale(lang), opts).format(
        new Date(iso.length === 10 ? `${iso}T12:00:00` : iso),
      )
    : '—';

/** `lang` prints in another language than the screen's (sign-in letters in the guardian's language). */
export const formatDateTime = (iso: string | null | undefined, lang?: LanguageCode): string =>
  formatDate(iso, { dateStyle: 'medium', timeStyle: 'short' }, lang);

export const formatTime = (iso: string | null | undefined, timeZone?: string): string =>
  iso
    ? new Intl.DateTimeFormat(locale(), {
        timeStyle: 'short',
        ...(timeZone ? { timeZone } : {}),
      }).format(new Date(iso))
    : '—';

/** Hermes builds without full Intl lack RelativeTimeFormat; fall back to plain English. */
function relative(value: number, unit: 'second' | 'minute' | 'hour' | 'day'): string {
  try {
    if (typeof Intl.RelativeTimeFormat === 'function')
      return new Intl.RelativeTimeFormat(locale(), { numeric: 'auto' }).format(value, unit);
  } catch {
    /* fall through */
  }
  const n = Math.abs(value);
  const label = `${n} ${unit}${n === 1 ? '' : 's'}`;
  return value < 0 ? `${label} ago` : `in ${label}`;
}

export function formatRelative(iso: string | null | undefined, now: Date = new Date()): string {
  if (!iso) return '—';
  const diffSec = Math.round((new Date(iso).getTime() - now.getTime()) / 1000);
  const abs = Math.abs(diffSec);
  if (abs < 45) return t('time.justNow');
  if (abs < 45 * 60) return relative(Math.round(diffSec / 60), 'minute');
  if (abs < 22 * 3600) return relative(Math.round(diffSec / 3600), 'hour');
  if (abs < 26 * 86400) return relative(Math.round(diffSec / 86400), 'day');
  return formatDate(iso);
}

/** "Amira, Omar and Sara" in the chosen language. Older phones without Intl.ListFormat get commas. */
export function formatList(items: readonly string[]): string {
  try {
    if (typeof Intl.ListFormat === 'function')
      return new Intl.ListFormat(locale(), { type: 'conjunction' }).format(items);
  } catch {
    /* fall through */
  }
  return items.join(', ');
}

/** Whole minutes elapsed since `iso` (for queue "waiting" timers). */
export const minutesSince = (iso: string, now: Date = new Date()): number =>
  Math.max(0, Math.floor((now.getTime() - new Date(iso).getTime()) / 60_000));

export const formatMoney = (
  m: { amountMinor: number; currency: string } | null | undefined,
): string =>
  m
    ? new Intl.NumberFormat(locale(), { style: 'currency', currency: m.currency }).format(
        m.amountMinor / 100,
      )
    : '—';

export const formatNumber = (n: number | null | undefined): string =>
  n === null || n === undefined ? '∞' : new Intl.NumberFormat(locale()).format(n);

/** "+15551234567" → "+1 555 123 4567" (display only; never used for storage). */
export function formatPhone(e164: string | null | undefined): string {
  if (!e164) return '—';
  const m = /^\+1(\d{3})(\d{3})(\d{4})$/.exec(e164);
  return m ? `+1 ${m[1]} ${m[2]} ${m[3]}` : e164;
}

export const daysUntil = (iso: string | null | undefined, now: Date = new Date()): number | null =>
  iso ? Math.ceil((new Date(iso).getTime() - now.getTime()) / 86_400_000) : null;
