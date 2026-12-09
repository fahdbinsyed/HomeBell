'use client';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { GuardianKind, GuardianState } from '@homebell/contracts';
import { useApi } from '@homebell/web-core';

/** How guardians of this deployment sign in (ADR-0021). Undefined until known. */
export function useSignInMethod() {
  const { client } = useApi();
  return useQuery({
    queryKey: ['guardian-sign-in-method'],
    queryFn: () => unwrap(client.GET('/v1/auth/guardian-sign-in-options')),
    staleTime: Infinity,
  }).data?.method;
}

/** A primary guardian, or an additional guardian who was already approved. The server checks again. */
export const canGetCode = (g: { kind: GuardianKind; state: GuardianState }): boolean =>
  g.state === 'active' || (g.state === 'pending_activation' && g.kind === 'primary');

/** "12345678" → "1234 5678", "ABCDEFGHJK" → "ABCDE-FGHJK". */
export const spellNumber = (n: string): string => n.replace(/^(\d{4})(\d{4})$/, '$1 $2');
export const spellCode = (c: string): string => c.replace(/^(.{5})(.{5})$/, '$1-$2');

/** "14:05" left; never below zero. */
export const timeLeft = (ms: number): string => {
  const s = Math.max(0, Math.ceil(ms / 1000));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
};

export const chunks = <T>(items: T[], size: number): T[][] =>
  Array.from({ length: Math.ceil(items.length / size) }, (_, i) =>
    items.slice(i * size, (i + 1) * size),
  );

export interface LetterGuardian {
  guardianId: string;
  fullName: string;
  state: GuardianState;
}

/** Each primary guardian once (siblings share one), in the order of the class list. */
export const letterGuardians = (
  students: Array<{
    primaryGuardian?: (LetterGuardian & { kind: GuardianKind }) | null;
  }>,
  includeActive: boolean,
): LetterGuardian[] => {
  const out = new Map<string, LetterGuardian>();
  for (const { primaryGuardian: g } of students)
    if (g && canGetCode(g) && (includeActive || g.state === 'pending_activation'))
      out.set(g.guardianId, { guardianId: g.guardianId, fullName: g.fullName, state: g.state });
  return [...out.values()];
};
