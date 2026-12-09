import { LANGUAGES, isLanguageCode, pickLanguage, t, type TextKey } from '@homebell/copy';
import type { TenantSettings } from '@homebell/contracts';
import type { MockDb } from './db/db';

type NotifyKey =
  | 'pickupOnTheWay'
  | 'pickupReminder'
  | 'phoneApproval'
  | 'invitationRedeemed'
  | 'deviceMoved'
  | 'codeUsed';

/** The mocks are a development build: draft languages are offered (ADR-0022). */
export const OFFERED_LANGUAGES: string[] = LANGUAGES.map((l) => l.code);

/** A school's languages; settings saved before languages existed mean `[locale]`. */
export const schoolLanguages = (s: TenantSettings): string[] =>
  s.languages?.length ? s.languages : [s.locale];

export const languageError = (code: unknown): string | null =>
  isLanguageCode(code) ? null : `Use one of: ${OFFERED_LANGUAGES.join(', ')}.`;

/** Notification text in the recipient's language: their choice if the school offers it, else the school's default. */
export function notificationText(
  db: MockDb,
  userId: string,
  tenantId: string | null,
  key: NotifyKey,
  values: Record<string, string> = {},
): { title: string; body: string } {
  const chosen = db.user(userId)?.locale ?? null;
  const settings = tenantId ? db.tenant(tenantId)?.settings : undefined;
  const lang = settings
    ? pickLanguage([chosen], schoolLanguages(settings), settings.locale)
    : pickLanguage([chosen], OFFERED_LANGUAGES);
  // As on the server, t() isolates names and phone models so they do not scramble right-to-left text.
  return {
    title: t(`notify.${key}.title` as TextKey, values, lang),
    body: t(`notify.${key}.body` as TextKey, values, lang),
  };
}
