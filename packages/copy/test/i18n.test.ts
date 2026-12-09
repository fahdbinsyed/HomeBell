import { afterEach, describe, expect, it } from 'vitest';
import {
  LANGUAGES,
  availableLanguages,
  formatDate,
  getLanguage,
  missingKeys,
  onLanguageChange,
  pickLanguage,
  pseudo,
  setLanguage,
  showDraftLanguages,
  t,
  toAsciiDigits,
} from '../src';
import { ar } from '../src/i18n/catalogs/ar';
import { ta } from '../src/i18n/catalogs/ta';

afterEach(() => {
  setLanguage('en');
  showDraftLanguages(false);
});

describe('digits', () => {
  it('reads Arabic, Persian, Devanagari and Tamil digits as 0–9', () => {
    expect(toAsciiDigits('١١١١ ٢٢٢٢')).toBe('1111 2222');
    expect(toAsciiDigits('+٩٦٦٥٥')).toBe('+96655');
    expect(toAsciiDigits('۰۹')).toBe('09');
    expect(toAsciiDigits('०९')).toBe('09');
    expect(toAsciiDigits('௧௨')).toBe('12');
    expect(toAsciiDigits('ABC-12')).toBe('ABC-12');
  });
});

describe('text', () => {
  it('uses the chosen language and falls back to English', () => {
    expect(t('common.confirm')).toBe('Confirm');
    setLanguage('ar');
    expect(t('common.confirm')).toBe('تأكيد');
    expect(t('common.confirm', undefined, 'ta')).toBe('உறுதிசெய்');
    expect(t('nope.missing' as never)).toBe('nope.missing');
  });

  it('picks plural forms, including the Arabic ones', () => {
    expect(t('time.minutesLeft', { count: 1 })).toBe('Works for 1 more minute');
    expect(t('time.minutesLeft', { count: 5 })).toBe('Works for 5 more minutes');
    setLanguage('ar');
    expect(t('time.minutesLeft', { count: 2 })).toBe('صالح لدقيقتين');
    expect(t('time.minutesLeft', { count: 5 })).toBe('صالح لمدة 5 دقائق');
    expect(t('time.minutesLeft', { count: 11 })).toBe('صالح لمدة 11 دقيقة');
  });

  it('tells screens when the language changes', () => {
    const seen: string[] = [];
    const stop = onLanguageChange((c) => seen.push(c));
    setLanguage('ta');
    setLanguage('ta');
    stop();
    setLanguage('ar');
    expect(seen).toEqual(['ta']);
    expect(getLanguage()).toBe('ar');
  });

  it('marks pseudo text so missed English stands out, keeping values', () => {
    const p = pseudo('Sign out {name}');
    expect(p).not.toContain('Sign out');
    expect(p).toContain('{name}');
    expect(p.length).toBeGreaterThan('Sign out {name}'.length);
  });
});

describe('catalogs', () => {
  it('every reviewed language has every key; drafts list what is missing', () => {
    const catalogs = { ar, ta } as const;
    for (const l of LANGUAGES) {
      if (l.code === 'en') continue;
      const missing = missingKeys(catalogs[l.code]);
      if (l.reviewed) expect(missing).toEqual([]);
      else expect(Array.isArray(missing)).toBe(true);
    }
    expect(missingKeys(ar)).toEqual([]);
    expect(missingKeys(ta)).toEqual([]);
  });
});

describe('choosing a language', () => {
  it('never offers draft languages to real users', () => {
    expect(availableLanguages().map((l) => l.code)).toEqual(['en']);
    expect(pickLanguage(['ar-SA'])).toBe('en');
    showDraftLanguages(true);
    expect(pickLanguage(['ar-SA'])).toBe('ar');
  });

  it('takes the first allowed wish, then the school default, then English', () => {
    showDraftLanguages(true);
    expect(pickLanguage(['ar-SA', 'en-US'])).toBe('ar');
    expect(pickLanguage([null, 'ta-IN'], ['en', 'ta'])).toBe('ta');
    expect(pickLanguage(['ar'], ['en', 'ta'], 'ta')).toBe('ta');
    expect(pickLanguage(['fr-FR'], ['en'])).toBe('en');
    expect(pickLanguage([], ['en', 'ar'], 'xx')).toBe('en');
  });
});

describe('dates', () => {
  it('Saudi Arabic uses Gregorian dates and 0–9', () => {
    setLanguage('ar');
    const d = formatDate('2026-12-04');
    expect(d).toMatch(/2026/);
    expect(d).not.toMatch(/[٠-٩]/);
  });
});

describe('catalog text', () => {
  const PLURAL = new Set(['zero', 'one', 'two', 'few', 'many', 'other']);
  const holes = (s: string) => [...s.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();
  const isPlural = (v: unknown) =>
    !!v && typeof v === 'object' && Object.keys(v).every((k) => PLURAL.has(k));
  /** Every value in `mine` keeps the placeholders of English (a plural form such as "one" may leave {count} out). */
  function check(base: unknown, mine: unknown, path: string, out: string[]) {
    if (typeof base === 'string') {
      if (JSON.stringify(holes(base)) !== JSON.stringify(holes(String(mine)))) out.push(path);
    } else if (isPlural(base)) {
      const want = holes((base as { other: string }).other);
      for (const [form, text] of Object.entries(mine as Record<string, string>)) {
        const got = holes(text);
        const ok =
          form === 'other'
            ? JSON.stringify(got) === JSON.stringify(want)
            : got.every((h) => want.includes(h));
        if (!ok) out.push(`${path}.${form}`);
      }
    } else
      for (const [k, v] of Object.entries(base as Record<string, unknown>))
        check(v, (mine as Record<string, unknown>)[k], `${path}.${k}`, out);
  }

  it('keeps every placeholder in Arabic and Tamil', async () => {
    const { en } = await import('../src');
    for (const [code, catalog] of [
      ['ar', ar],
      ['ta', ta],
    ] as const) {
      const wrong: string[] = [];
      check(en, catalog, code, wrong);
      expect(wrong).toEqual([]);
    }
  });

  it('keeps number pairs together in Arabic ("1/2", not "1 / 2", which reads "2 / 1")', () => {
    const texts = (v: unknown): string[] =>
      typeof v === 'string' ? [v] : Object.values(v as object).flatMap(texts);
    expect(texts(ar).filter((s) => /\} [/–-] \{/.test(s))).toEqual([]);
  });

  it('treats a label group with an "other" value as labels, not a plural', async () => {
    const { labels } = await import('../src');
    expect(labels.relationship.mother).toBe('Mother');
    expect(labels.relationship.other).toBe('Other');
    setLanguage('ar');
    expect(labels.relationship.mother).toBe('الأم');
    expect(labels.pickupState.sent_out).toBe('في الطريق');
  });

  it('shows error messages in the chosen language', async () => {
    const { errorMessage } = await import('../src');
    expect(errorMessage('OTP_INVALID')).toBe("That code isn't right.");
    setLanguage('ta');
    expect(errorMessage('OTP_INVALID')).toBe('அந்தக் குறியீடு சரியில்லை.');
    expect(errorMessage(null)).toBe(t('common.networkError'));
    expect(errorMessage('NOT_A_CODE')).toBe(t('common.unknownError'));
  });
});

describe('right-to-left values', () => {
  it('isolates inserted text in Arabic but not numbers, and not in English', () => {
    const FSI = String.fromCharCode(0x2068);
    const PDI = String.fromCharCode(0x2069);
    expect(t('app.pickup.tapOnly', { name: 'Mia' })).toBe('Tap only when Mia is with you.');
    setLanguage('ar');
    expect(t('app.pickup.tapOnly', { name: 'Mia' })).toBe(
      `اضغط فقط عندما يكون ${FSI}Mia${PDI} معك.`,
    );
    expect(t('app.tabs.inboxUnread', { count: 3 })).toBe('الرسائل · 3');
  });
});
