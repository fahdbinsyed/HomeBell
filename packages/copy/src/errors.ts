import type { ErrorCode } from '@homebell/contracts';
import { en, t, type TextKey } from './i18n';

/**
 * English message per contract error code (the catalog's `errors` group, typed as Record<ErrorCode, …> so adding a
 * code to the contract fails the build until it has text). UIs branch on `code`, never on server `detail`.
 */
export const ERROR_MESSAGES: Record<ErrorCode, string> = en.errors;

export const NETWORK_ERROR_MESSAGE = en.common.networkError;

/** The message for an error code in the chosen language. */
export function errorMessage(code: string | null | undefined): string {
  if (!code || code === 'NETWORK_OR_UNKNOWN') return t('common.networkError');
  return code in en.errors ? t(`errors.${code}` as TextKey) : t('common.unknownError');
}
