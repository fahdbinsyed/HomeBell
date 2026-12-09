import { toAsciiDigits } from '@homebell/copy';

export interface Country {
  code: string;
  /** Catalog key of the country's name (app.country). */
  key: 'sa' | 'in';
  /** Digits after the country code. */
  length: number;
}

/** The pilot countries. Any other number can be typed in full, starting with "+". */
export const COUNTRIES: readonly Country[] = [
  { code: '+966', key: 'sa', length: 9 },
  { code: '+91', key: 'in', length: 10 },
];

const timeZone = () => {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone;
  } catch {
    return undefined;
  }
};

/** First guess from the phone's time zone; the parent can change it. */
export const defaultCountry = (zone: string | undefined = timeZone()): Country =>
  zone === 'Asia/Kolkata' || zone === 'Asia/Calcutta' ? COUNTRIES[1]! : COUNTRIES[0]!;

/**
 * Normalise to E.164. A number typed with "+" or "00" is taken as it is; otherwise the chosen country
 * code is added, dropping the leading 0 people dial at home (055…, 098…).
 */
export function toE164(input: string, country: Country): string {
  const typed = toAsciiDigits(input).replace(/[^\d+]/g, '');
  if (typed.startsWith('+')) return `+${typed.replace(/\D/g, '')}`;
  const digits = typed.replace(/\D/g, '');
  if (digits.startsWith('00')) return `+${digits.slice(2)}`;
  const cc = country.code.slice(1);
  if (digits.startsWith(cc) && digits.length === cc.length + country.length) return `+${digits}`;
  return `${country.code}${digits.replace(/^0+/, '')}`;
}

/** Pilot-country numbers must have their full length; others only need to look like E.164. */
export function isValidPhone(e164: string): boolean {
  const known = COUNTRIES.find((c) => e164.startsWith(c.code));
  return known ? e164.length === known.code.length + known.length : /^\+[1-9]\d{6,14}$/.test(e164);
}
