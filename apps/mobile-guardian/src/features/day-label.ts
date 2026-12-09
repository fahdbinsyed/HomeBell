import { t } from '@homebell/copy';

/** "Today" / "Yesterday" (in the chosen language) in the phone's time zone; null for older dates. */
export function dayLabel(iso: string, now: Date = new Date()): string | null {
  const day = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const days = Math.round((day(now) - day(new Date(iso))) / 86_400_000);
  return days === 0 ? t('app.day.today') : days === 1 ? t('app.day.yesterday') : null;
}

export const greeting = (hour: number): string =>
  t(hour < 12 ? 'app.day.morning' : hour < 17 ? 'app.day.afternoon' : 'app.day.evening');
