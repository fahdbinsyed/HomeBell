import { en } from './catalogs/en';
import { DEFAULT_LANGUAGE, languageOf, type LanguageCode } from './languages';

type PluralForm = 'zero' | 'one' | 'two' | 'few' | 'many' | 'other';
type Plural = Partial<Record<PluralForm, string>> & { other: string };

/** A plural node has `other` and only plural forms as keys (a label group may have an `other` value too). */
type IsPlural<T> = T extends { other: string }
  ? Exclude<keyof T, PluralForm> extends never
    ? true
    : false
  : false;

/** The shape of every catalog, taken from English: same keys, any text. */
type Shape<T> = T extends string
  ? string
  : IsPlural<T> extends true
    ? Plural
    : { [K in keyof T]: Shape<T[K]> };
export type Catalog = Shape<typeof en>;

type Paths<T, P extends string = ''> = {
  [K in keyof T & string]: T[K] extends string
    ? `${P}${K}`
    : IsPlural<T[K]> extends true
      ? `${P}${K}`
      : Paths<T[K], `${P}${K}.`>;
}[keyof T & string];
/** Every text key, e.g. "common.confirm". A wrong key fails the typecheck. */
export type TextKey = Paths<typeof en>;

export type Values = Record<string, string | number> & { count?: number };

const catalogs: Partial<Record<LanguageCode, Catalog>> = { en };
export const registerCatalog = (code: LanguageCode, catalog: Catalog) => {
  catalogs[code] = catalog;
};

let current: LanguageCode = DEFAULT_LANGUAGE;
const listeners = new Set<(code: LanguageCode) => void>();

export const getLanguage = (): LanguageCode => current;

/** Changes the language for every screen. Apps re-render through `onLanguageChange`. */
export function setLanguage(code: LanguageCode): void {
  if (code === current) return;
  current = code;
  for (const l of listeners) l(code);
}

export function onLanguageChange(listener: (code: LanguageCode) => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

const lookup = (catalog: Catalog | undefined, key: string): unknown =>
  key
    .split('.')
    .reduce<unknown>(
      (node, part) => (node as Record<string, unknown> | undefined)?.[part],
      catalog,
    );

/** Plural rules for the shipped languages, for phones whose JavaScript engine has no Intl.PluralRules. */
function pluralForm(code: LanguageCode, n: number): PluralForm {
  try {
    if (typeof Intl.PluralRules === 'function')
      return new Intl.PluralRules(languageOf(code).intl).select(n) as PluralForm;
  } catch {
    /* fall through */
  }
  if (code === 'ar') {
    const m = n % 100;
    if (n === 0) return 'zero';
    if (n === 1) return 'one';
    if (n === 2) return 'two';
    if (m >= 3 && m <= 10) return 'few';
    if (m >= 11) return 'many';
    return 'other';
  }
  return n === 1 ? 'one' : 'other';
}

const PLURAL_FORMS = new Set<string>(['zero', 'one', 'two', 'few', 'many', 'other']);
const isPlural = (node: unknown): node is Plural =>
  !!node &&
  typeof node === 'object' &&
  'other' in node &&
  Object.keys(node).every((k) => PLURAL_FORMS.has(k));

function choose(node: unknown, code: LanguageCode, values?: Values): string | undefined {
  if (typeof node === 'string') return node;
  if (isPlural(node)) {
    const p = node as Plural;
    return p[pluralForm(code, values?.count ?? 0)] ?? p.other;
  }
  return undefined;
}

/** First-strong isolate and pop: inserted text keeps its own direction inside a right-to-left sentence. */
const FSI = String.fromCharCode(0x2068);
const PDI = String.fromCharCode(0x2069);

/**
 * Puts the values in. In a right-to-left language, text values (names, schools, phone models) are isolated so a
 * Latin name does not reorder the Arabic around it, as the server does for notifications. Numbers are left as is.
 */
const fill = (text: string, values: Values | undefined, rtl: boolean) =>
  values
    ? text.replace(/\{(\w+)\}/g, (m, k: string) => {
        if (!(k in values)) return m;
        const v = values[k];
        return rtl && typeof v === 'string' && v ? `${FSI}${v}${PDI}` : String(v);
      })
    : text;

/** The text for `key` in the current language (or `lang`), falling back to English. */
export function t(key: TextKey, values?: Values, lang: LanguageCode = current): string {
  const own = choose(lookup(catalogs[lang], key), lang, values);
  const text = own ?? choose(lookup(en, key), DEFAULT_LANGUAGE, values) ?? key;
  return fill(text, values, own !== undefined && languageOf(lang).dir === 'rtl');
}

/** Keys of English that `catalog` lacks (empty when complete). */
export function missingKeys(
  catalog: Catalog | undefined,
  base: unknown = en,
  prefix = '',
): string[] {
  const out: string[] = [];
  for (const [k, v] of Object.entries(base as Record<string, unknown>)) {
    const path = `${prefix}${k}`;
    const mine = (catalog as Record<string, unknown> | undefined)?.[k];
    if (typeof v === 'string' || isPlural(v)) {
      if (mine === undefined || mine === '') out.push(path);
    } else out.push(...missingKeys(mine as Catalog | undefined, v, `${path}.`));
  }
  return out;
}

/** "[Ŝîĝñ öûţ~~]": every letter changed and the text longer, to find screens that still have English in the code. */
export function pseudo(text: string): string {
  const map: Record<string, string> = {
    a: 'á',
    e: 'é',
    i: 'î',
    o: 'ö',
    u: 'û',
    c: 'ç',
    n: 'ñ',
    s: 'š',
    t: 'ţ',
    S: 'Ŝ',
    A: 'Á',
  };
  const body = text.replace(/\{\w+\}|[A-Za-z]/g, (m) => (m.length > 1 ? m : (map[m] ?? m)));
  return `[${body}${'~'.repeat(Math.ceil(text.length / 3))}]`;
}
