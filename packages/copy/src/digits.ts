/**
 * Arabic (٠–٩), Persian/Urdu (۰–۹), Devanagari (०–९) and Tamil (௦–௯) keyboards type their own digits. Codes, phone
 * numbers and OTPs are always sent with 0–9, so convert before checking or sending.
 */
const ZEROS = [0x0660, 0x06f0, 0x0966, 0x0be6];

export function toAsciiDigits(text: string): string {
  let out = '';
  for (const ch of text) {
    const c = ch.codePointAt(0)!;
    const zero = ZEROS.find((z) => c >= z && c <= z + 9);
    out += zero === undefined ? ch : String(c - zero);
  }
  return out;
}
