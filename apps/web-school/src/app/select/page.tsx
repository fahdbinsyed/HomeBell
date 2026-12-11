'use client';
import { useRouter } from 'next/navigation';
import { useCallback, useEffect } from 'react';
import { labels, t } from '@homebell/copy';
import { AuthLayout, Button, EmptyState, Logo, StateBadge } from '@homebell/ui-web';
import { RequireAuth, useLogout } from '@homebell/web-core';
import type { Me } from '@homebell/contracts';

function Picker({ me }: { me: Me }) {
  const router = useRouter();
  const logout = useLogout();
  const only = me.memberships.length === 1 ? me.memberships[0] : null;
  // Scanning a display's QR code lands here with ?pairDisplay=CODE.
  const target = (tenantId: string) => {
    const code =
      typeof window === 'undefined'
        ? null
        : new URLSearchParams(window.location.search).get('pairDisplay');
    return code
      ? `/t/${tenantId}/displays?pair=${encodeURIComponent(code)}`
      : `/t/${tenantId}/overview`;
  };
  useEffect(() => {
    if (only) router.replace(target(only.tenantId));
  }, [only, router]);
  if (only) return null;
  return (
    <AuthLayout
      brand={<Logo product={t('school.brand')} />}
      title={t('school.select.title')}
      subtitle={t('school.select.signedInAs', { name: me.fullName })}
      footer={
        <button
          type="button"
          className="underline"
          onClick={() => logout.mutate(undefined, { onSettled: () => router.replace('/login') })}
        >
          {t('school.select.signOut')}
        </button>
      }
    >
      {me.memberships.length === 0 ? (
        <EmptyState
          title={t('school.select.noAccess')}
          description={t('school.select.noAccessText')}
        />
      ) : (
        <ul className="flex flex-col gap-2">
          {me.memberships.map((m) => (
            <li key={m.membershipId}>
              <Button
                variant="secondary"
                className="h-auto w-full py-3"
                onClick={() => router.push(target(m.tenantId))}
              >
                {/* The Button centres its content; this row spreads it: name at the start, badge at the end. */}
                <span className="flex w-full items-center justify-between gap-3">
                  <span className="text-start">
                    <span className="block font-bold">{m.tenantName}</span>
                    <span className="block text-xs text-text-muted">
                      {labels.schoolRole[m.role]}
                    </span>
                  </span>
                  <StateBadge
                    group="tenant"
                    value={m.tenantState}
                    label={labels.tenantState[m.tenantState]}
                  />
                </span>
              </Button>
            </li>
          ))}
        </ul>
      )}
    </AuthLayout>
  );
}

export default function SelectSchoolPage() {
  const router = useRouter();
  const toLogin = useCallback(() => router.replace('/login'), [router]);
  return (
    <RequireAuth kinds={['staff', 'support']} onUnauthenticated={toLogin}>
      {(me) => <Picker me={me} />}
    </RequireAuth>
  );
}
