'use client';
import { useRouter } from 'next/navigation';
import { useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { decodeSupportHandoff } from '@homebell/mocks';
import { AuthLayout, Banner, Logo, Spinner } from '@homebell/ui-web';
import { useApi } from '@homebell/web-core';
import { t } from '@homebell/copy';

/** The only error; the text is `school.support.invalid`. */
const INVALID = 'invalid';

const readCookie = (name: string) =>
  document.cookie
    .split('; ')
    .find((c) => c.startsWith(`${name}=`))
    ?.slice(name.length + 1);

/**
 * Entry point for platform support sessions (read-only "view as school"). The hand-off arrives in the
 * URL fragment, which browsers never send to a server, and is single-use.
 * - Mock mode: imports the payload into this app's mock DB.
 * - Real mode: the BFF exchanges the sealed code for the support session cookie.
 */
export default function SupportEntryPage() {
  const { mock } = useApi();
  const router = useRouter();
  const qc = useQueryClient();
  const [error, setError] = useState<string | null>(null);
  // The hand-off is single-use: read it once even though React (dev Strict Mode) runs effects twice.
  const handled = useRef(false);
  useEffect(() => {
    if (handled.current) return;
    handled.current = true;
    const fragment = window.location.hash.slice(1);
    window.history.replaceState(null, '', '/support');
    if (mock) {
      const payload = decodeSupportHandoff(fragment);
      if (!payload || !mock.importSupportSession(payload)) return setError(INVALID);
      void qc.invalidateQueries();
      return router.replace(`/t/${payload.tenantId}/overview`);
    }
    if (!fragment) return setError(INVALID);
    void (async () => {
      const csrfName = '__Host-hb_school_csrf';
      if (!readCookie(csrfName)) await fetch('/api/hb/csrf', { credentials: 'same-origin' });
      const res = await fetch('/api/hb/support/redeem', {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json', 'X-CSRF-Token': readCookie(csrfName) ?? '' },
        body: JSON.stringify({ code: fragment }),
      }).catch(() => null);
      const body = res?.ok
        ? ((await res.json().catch(() => null)) as { tenantId?: string } | null)
        : null;
      if (!body?.tenantId) return setError(INVALID);
      qc.clear();
      router.replace(`/t/${body.tenantId}/overview`);
    })();
  }, [mock, qc, router]);
  return (
    <AuthLayout brand={<Logo product={t('school.brand')} />} title={t('school.support.title')}>
      {error ? (
        <Banner tone="danger">{t('school.support.invalid')}</Banner>
      ) : (
        <Spinner label={t('school.support.starting')} />
      )}
    </AuthLayout>
  );
}
