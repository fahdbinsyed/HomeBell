import { reloadAppAsync } from 'expo';
import { getLocales } from 'expo-localization';
import { useSyncExternalStore } from 'react';
import { I18nManager, Platform } from 'react-native';
import {
  availableLanguages,
  getLanguage,
  languageOf,
  onLanguageChange,
  pickLanguage,
  setLanguage,
  type LanguageCode,
} from '@homebell/copy';
import { secureStore } from '@/platform/secure-store';

export type DirectionStep = 'ok' | 'reload' | 'give-up';

/**
 * What to do when the layout direction (left-to-right or right-to-left) does not match the language. React Native
 * changes direction only after a restart, so the app restarts once. If the direction still does not match after that
 * restart (Expo Go resets it), it gives up instead of restarting again and again.
 */
export function directionStep(wantRtl: boolean, isRtl: boolean, restarted: boolean): DirectionStep {
  if (wantRtl === isRtl) return 'ok';
  return restarted ? 'give-up' : 'reload';
}

/**
 * Sets the layout direction for `lang`. Returns false when the app is restarting to apply it. An English app on an
 * Arabic phone is turned back to left-to-right here (Expo SDK 58 follows the phone's language by default).
 */
export async function applyDirection(lang: LanguageCode): Promise<boolean> {
  if (Platform.OS === 'web') return true;
  const wantRtl = languageOf(lang).dir === 'rtl';
  const restarted = (await secureStore.get('hb.directionReload')) === '1';
  // Saved by React Native for the next launch, whatever happens now.
  I18nManager.allowRTL(wantRtl);
  I18nManager.forceRTL(wantRtl);
  const step = directionStep(wantRtl, I18nManager.isRTL, restarted);
  if (step === 'reload') {
    await secureStore.set('hb.directionReload', '1');
    await reloadAppAsync('Language direction changed');
    return false;
  }
  if (restarted) await secureStore.delete('hb.directionReload');
  return true;
}

/** The phone's languages, most wanted first ("ar-SA", "en-IN"…). */
function phoneLanguages(): string[] {
  try {
    return getLocales().map((l) => l.languageTag);
  } catch {
    return [];
  }
}

/**
 * At launch: the language chosen on this phone, else the phone's own language when HomeBell offers it, else English;
 * with its direction. A saved draft language this build does not offer falls back the same way (drafts are only on
 * in mock and development builds).
 */
export async function startLanguage(): Promise<boolean> {
  const saved = await secureStore.get('hb.language');
  const lang = pickLanguage(saved ? [saved] : phoneLanguages());
  setLanguage(lang);
  return applyDirection(lang);
}

/** Saves the language on this phone and applies it; the app restarts when the direction changes. */
export async function chooseLanguage(lang: LanguageCode): Promise<void> {
  await secureStore.set('hb.language', lang);
  setLanguage(lang);
  await applyDirection(lang);
}

/** The language chosen on this phone, or null when the person never chose one. */
export async function chosenLanguage(): Promise<LanguageCode | null> {
  const saved = await secureStore.get('hb.language');
  return saved ? pickLanguage([saved]) : null;
}

/** The current language; components using it re-render when it changes. */
export const useLanguage = (): LanguageCode => useSyncExternalStore(onLanguageChange, getLanguage);

/**
 * True when the layout direction does not match the language yet: the restart did not happen (Expo Go, or the
 * system refused), so the person must close and reopen the app.
 */
export const directionPending = (): boolean =>
  Platform.OS !== 'web' && (languageOf(getLanguage()).dir === 'rtl') !== I18nManager.isRTL;

/**
 * Languages to offer: before sign-in every language this build offers; signed in, the languages of the person's
 * schools (decision 2). A school list missing from an older server counts as every language.
 */
export function offeredLanguages(
  schoolLists?: readonly (readonly string[] | undefined)[],
): LanguageCode[] {
  const all = availableLanguages().map((l) => l.code as LanguageCode);
  if (!schoolLists?.length || schoolLists.some((l) => !l?.length)) return all;
  const union = new Set(schoolLists.flatMap((l) => l ?? []));
  return all.filter((c) => union.has(c));
}
