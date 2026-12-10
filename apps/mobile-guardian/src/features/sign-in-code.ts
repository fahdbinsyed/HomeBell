import { Alert } from 'react-native';
import Constants from 'expo-constants';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { SignInCodeProof } from '@homebell/contracts';
import { t, toAsciiDigits } from '@homebell/copy';
import { useServices, useSession } from '@/services/session';

export interface CodeEntry {
  id: number;
  proof: SignInCodeProof;
  secret: string;
}

/** The code being entered. Memory only: never in a route, storage or a log (ADR-0021). */
let entry: CodeEntry | null = null;
let count = 0;
export const getCodeEntry = () => entry;
export const clearCodeEntry = () => {
  entry = null;
};
export const setCodeEntry = (e: Omit<CodeEntry, 'id'>): CodeEntry =>
  (entry = { ...e, id: ++count });

const extra = (Constants.expoConfig?.extra ?? {}) as { linkHost?: string };

/** Host of the verified sign-in and invitation links: homebell.app, or the staging link host in the UAT app. */
export const linkHost = (): string => extra.linkHost ?? 'homebell.app';

const escape = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/**
 * https://<link host>/sign-in#q=… (QR) or #c=… (link, letter). Only the verified https link counts: another app
 * could claim homebell://. Returns null for anything else.
 */
export function parseSignInLink(url: string, host = linkHost()): Omit<CodeEntry, 'id'> | null {
  const m = new RegExp(`^https://${escape(host)}/sign-in/?#([qc])=([A-Za-z0-9_-]{8,64})$`).exec(
    url.trim(),
  );
  return m ? { proof: m[1] === 'q' ? 'qr' : 'code', secret: m[2]! } : null;
}

/** Any link to the sign-in screen, good or not, from any scheme or host, so a bad one never becomes a route. */
export const isSignInLink = (url: string): boolean =>
  /^([a-z][a-z0-9+.-]*:\/\/[^/#?]*)?\/?sign-in\b/i.test(url.trim());

/** "1234 5678" is the number shown at school; "ABCDE-FGHJK" is the code of a link or letter. */
export function parseTypedCode(text: string): Omit<CodeEntry, 'id'> | null {
  const clean = toAsciiDigits(text)
    .toUpperCase()
    .replace(/[^0-9A-Z]/g, '')
    .replace(/O/g, '0')
    .replace(/[IL]/g, '1');
  if (/^\d{8}$/.test(clean)) return { proof: 'number', secret: clean };
  return /^[0-9A-HJKMNP-TV-Z]{10}$/.test(clean) ? { proof: 'code', secret: clean } : null;
}

/** How guardians of this deployment sign in. Undefined until known. */
export function useSignInMethod() {
  const { client } = useServices();
  const q = useQuery({
    queryKey: ['sign-in-method'],
    queryFn: () => unwrap(client.GET('/v1/auth/guardian-sign-in-options')),
    staleTime: Infinity,
  });
  return { method: q.data?.method, error: q.error, refetch: q.refetch };
}

/** With school codes, signing in again needs a new code from the school, so ask first. */
export function useSignOutWithWarning() {
  const { signOut } = useSession();
  const { method } = useSignInMethod();
  return () => {
    if (method !== 'school_code') return void signOut();
    Alert.alert(t('app.signOut.question'), t('app.signOut.note'), [
      { text: t('app.signOut.stay'), style: 'cancel' },
      { text: t('common.signOut'), style: 'destructive', onPress: () => void signOut() },
    ]);
  };
}
