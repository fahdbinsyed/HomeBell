import { getLanguage, languageOf } from '@homebell/copy';

const FAMILIES = {
  latin: 'PlusJakartaSans',
  arabic: 'NotoSansArabic',
  tamil: 'NotoSansTamil',
} as const;

const WEIGHT: Record<string, string> = {
  '400': '400Regular',
  '500': '500Medium',
  '600': '600SemiBold',
  '700': '700Bold',
  '800': '800ExtraBold',
  normal: '400Regular',
  bold: '700Bold',
};

/**
 * Android picks a custom weight by family name, so each weight is its own family. The script follows the app's
 * language: Plus Jakarta Sans for English, Noto Sans Arabic or Tamil for those languages (Latin names inside them
 * fall back to the phone's own font).
 */
export const fontFamily = (weight: string | number | undefined = '400') =>
  `${FAMILIES[languageOf(getLanguage()).script]}_${WEIGHT[String(weight)] ?? WEIGHT['400']}`;
