'use client';
import { useEffect, useSyncExternalStore } from 'react';
import { getLanguage, languageOf, onLanguageChange, type LanguageCode } from '@homebell/copy';

/**
 * Keeps `<html lang dir>` in step with the chosen language (plan 15, step 3), so the browser lays the page out right
 * to left for Arabic and picks the right font and line breaking. The page is rendered in English (`lang="en"`)
 * first; which language each person uses arrives in step 4.
 */
export function DocumentLanguage(): null {
  useEffect(() => {
    const apply = (code: LanguageCode) => {
      const l = languageOf(code);
      document.documentElement.lang = l.code;
      document.documentElement.dir = l.dir;
    };
    apply(getLanguage());
    return onLanguageChange(apply);
  }, []);
  return null;
}

/** The current language; a component using it re-renders when it changes. English while rendering on the server. */
export const useLanguage = (): LanguageCode =>
  useSyncExternalStore(onLanguageChange, getLanguage, () => 'en');
