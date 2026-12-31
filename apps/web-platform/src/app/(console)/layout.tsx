'use client';
import { usePathname, useRouter } from 'next/navigation';
import { useCallback, type ReactNode } from 'react';
import { labels } from '@homebell/copy';
import { AppShell, Button, Icon, Logo, LogoMark, type IconName } from '@homebell/ui-web';
import { RequireAuth, useLogout } from '@homebell/web-core';

const NAV: Array<{ href: string; label: string; group: string; icon: IconName }> = [
  { href: '/tenants', label: 'Schools', group: 'Customers', icon: 'schools' },
  { href: '/plans', label: 'Plans', group: 'Customers', icon: 'plans' },
  { href: '/support', label: 'Support sessions', group: 'Support', icon: 'support' },
  { href: '/device-transfers', label: 'Device transfers', group: 'Support', icon: 'transfer' },
  { href: '/feature-flags', label: 'Feature flags', group: 'System', icon: 'flag' },
  { href: '/users', label: 'Platform users', group: 'System', icon: 'users' },
  { href: '/audit', label: 'Audit log', group: 'System', icon: 'audit' },
];

export default function ConsoleLayout({ children }: { children: ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const logout = useLogout();
  const toLogin = useCallback(() => router.replace(`/login`), [router]);
  return (
    <RequireAuth kinds={['platform']} onUnauthenticated={toLogin}>
      {(me) => (
        <AppShell
          brand={<Logo product="Owner" endorsement={false} tone="accent" />}
          brandMark={<LogoMark tone="accent" />}
          tone="dark"
          userName={me.fullName}
          userRole={me.platformRoles.map((r) => labels.platformRole[r]).join(', ')}
          nav={NAV.map((n) => ({
            ...n,
            icon: <Icon name={n.icon} />,
            active: pathname === n.href || pathname.startsWith(`${n.href}/`),
          }))}
          user={
            <Button
              variant="ghost"
              className="w-full justify-start!"
              onClick={() => logout.mutate(undefined, { onSettled: toLogin })}
            >
              <Icon name="signOut" />
              Sign out
            </Button>
          }
        >
          {children}
        </AppShell>
      )}
    </RequireAuth>
  );
}
