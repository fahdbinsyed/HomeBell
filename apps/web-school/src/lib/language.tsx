'use client';
import { Fragment, useEffect, type ReactNode } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { Me, TenantMembershipSummary } from '@homebell/contracts';
import {
  availableLanguages,
  isLanguageCode,
  pickLanguage,
  setLanguage,
  type LanguageCode,
} from '@homebell/copy';
import { meKey, useApi, useLanguage } from '@homebell/web-core';

/** The last language used in this browser, so the sign-in pages show it before the server says (plan 15, step 4.2). */
const SAVED = 'hb.language';
const saved = (): string | null => {
  try {
    return localStorage.getItem(SAVED);
  } catch {
    return null;
  }
};
const remember = (code: LanguageCode) => {
  try {
    localStorage.setItem(SAVED, code);
  } catch {
    /* private mode */
  }
};

/** Shows `code` and keeps it for the next visit. */
export function showLanguage(code: LanguageCode): void {
  remember(code);
  setLanguage(code);
}

/**
 * Languages a staff member may pick at this school: the school's list (decision 2) among those this build offers
 * (drafts only in mock and development builds). An older server without the list means every language.
 */
export function schoolLanguages(m: Pick<TenantMembershipSummary, 'languages'>): LanguageCode[] {
  const all = availableLanguages().map((l) => l.code as LanguageCode);
  return m.languages?.length ? all.filter((c) => m.languages!.includes(c)) : all;
}

/** The language for a staff member at a school: their choice if the school offers it, else the school's default. */
export const staffLanguage = (
  me: Pick<Me, 'preferredLocale'>,
  m: Pick<TenantMembershipSummary, 'languages' | 'defaultLanguage'>,
): LanguageCode =>
  pickLanguage([me.preferredLocale], schoolLanguages(m), m.defaultLanguage ?? 'en');

/**
 * Re-renders every page when the language changes. Pages are layout children, which React does not re-render on
 * their own, so the tree under here is rebuilt (the query cache above it stays). The first render is English, as on
 * the server; the language is set after that.
 */
export function LanguageRoot({ children }: { children: ReactNode }) {
  const language = useLanguage();
  useEffect(() => {
    const own = saved();
    setLanguage(pickLanguage(own && isLanguageCode(own) ? [own] : [...navigator.languages]));
  }, []);
  return <Fragment key={language}>{children}</Fragment>;
}

/**
 * Inside a school: shows the staff member's language there. The choice made in this browser (on the sign-in page)
 * comes before the school's default when they have not saved one, and always for a support session, which cannot
 * save a choice on the server.
 */
export function SchoolLanguage({
  me,
  membership,
}: {
  me: Me;
  membership: TenantMembershipSummary;
}) {
  const local = me.session.kind === 'support' || !me.preferredLocale;
  const code = staffLanguage(me, membership);
  useEffect(() => {
    const own = saved();
    const mine = local && own ? own : me.preferredLocale;
    // The person's own choice is kept for the sign-in pages; the school's default is only shown.
    if (mine && isLanguageCode(mine) && schoolLanguages(membership).includes(mine))
      showLanguage(mine);
    else setLanguage(code);
  }, [code, local, me.preferredLocale, membership]);
  return null;
}

/** Saves a staff member's language on the server. Support sessions keep it in this browser only (the server refuses). */
export function useChooseLanguage(isSupport: boolean) {
  const { client } = useApi();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (locale: LanguageCode) => {
      if (isSupport) return null;
      return unwrap(client.PATCH('/v1/auth/me/language', { body: { locale } }));
    },
    onSuccess: (me, locale) => {
      if (me) qc.setQueryData(meKey, me);
      showLanguage(locale);
    },
  });
}
