/**
 * Languages HomeBell ships (ADR-0022). A school turns some of them on; each person picks one. Adding a language:
 * a catalog in `./catalogs`, a row here, a font if its script needs one, then a release.
 */
export interface Language {
  code: string;
  /** The language's own name, shown in pickers so people find it without reading English. */
  name: string;
  /** English name, for staff screens and logs. */
  englishName: string;
  dir: 'ltr' | 'rtl';
  script: 'latin' | 'arabic' | 'tamil';
  /** Tag for Intl: Saudi Arabic uses Gregorian dates and 0–9 (decision 3 of plan 15). */
  intl: string;
  /** Only reviewed languages may be turned on for real schools. */
  reviewed: boolean;
}

export const LANGUAGES = [
  {
    code: 'en',
    name: 'English',
    englishName: 'English',
    dir: 'ltr',
    script: 'latin',
    intl: 'en',
    reviewed: true,
  },
  {
    code: 'ar',
    name: 'العربية',
    englishName: 'Arabic',
    dir: 'rtl',
    script: 'arabic',
    intl: 'ar-SA-u-ca-gregory-nu-latn',
    reviewed: false,
  },
  {
    code: 'ta',
    name: 'தமிழ்',
    englishName: 'Tamil',
    dir: 'ltr',
    script: 'tamil',
    intl: 'ta-IN-u-nu-latn',
    reviewed: false,
  },
] as const satisfies readonly Language[];

export type LanguageCode = (typeof LANGUAGES)[number]['code'];
export const DEFAULT_LANGUAGE: LanguageCode = 'en';

let drafts = false;
/** Mock and development builds may show draft (unreviewed) languages; real builds never do. */
export const showDraftLanguages = (on: boolean) => {
  drafts = on;
};

/** Languages people may choose: reviewed ones, plus drafts in mock and development builds. */
export const availableLanguages = (): Language[] => LANGUAGES.filter((l) => l.reviewed || drafts);

export const isLanguageCode = (code: unknown): code is LanguageCode =>
  LANGUAGES.some((l) => l.code === code);

export const languageOf = (code: string | null | undefined): Language =>
  LANGUAGES.find((l) => l.code === code) ?? LANGUAGES[0];

/**
 * The best language for someone: the first of their wishes (profile, then phone or browser languages such as
 * "ar-SA") that is allowed, else the school's default, else English. `allowed` is the school's list; before sign-in
 * every available language is allowed.
 */
export function pickLanguage(
  wishes: readonly (string | null | undefined)[],
  allowed: readonly string[] = availableLanguages().map((l) => l.code),
  fallback: string = DEFAULT_LANGUAGE,
): LanguageCode {
  for (const w of wishes) {
    const base = w?.toLowerCase().split(/[-_]/)[0];
    if (base && allowed.includes(base) && isLanguageCode(base)) return base;
  }
  return isLanguageCode(fallback) && allowed.includes(fallback) ? fallback : DEFAULT_LANGUAGE;
}
