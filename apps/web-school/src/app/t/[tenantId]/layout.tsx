'use client';
import { useParams, usePathname, useRouter } from 'next/navigation';
import { useCallback, type ReactNode } from 'react';
import type { Me, Permission } from '@homebell/contracts';
import { en, labels, t } from '@homebell/copy';
import {
  AppShell,
  Banner,
  Button,
  EmptyState,
  Icon,
  Logo,
  LogoMark,
  type IconName,
} from '@homebell/ui-web';
import { RequireAuth, useLogout } from '@homebell/web-core';
import { LanguageSwitch } from '@/components/language-switch';
import { SchoolLanguage, schoolLanguages, useChooseLanguage } from '@/lib/language';
import { SchoolProvider } from '@/lib/school';

/** Menu pages; the label is `school.nav.<path>`, the heading `school.navGroup.<group>`. */
const NAV: Array<{
  path: keyof typeof en.school.nav;
  group: keyof typeof en.school.navGroup;
  icon: IconName;
  perm: Permission;
}> = [
  { path: 'queue', group: 'daily', icon: 'queue', perm: 'school.queue.read' },
  { path: 'overview', group: 'daily', icon: 'overview', perm: 'school.queue.read' },
  { path: 'students', group: 'people', icon: 'students', perm: 'school.students.read' },
  { path: 'guardians', group: 'people', icon: 'guardians', perm: 'school.guardians.read' },
  { path: 'staff', group: 'people', icon: 'staff', perm: 'school.staff.manage' },
  { path: 'reports', group: 'records', icon: 'reports', perm: 'school.reports.read' },
  { path: 'audit', group: 'records', icon: 'audit', perm: 'school.audit.read' },
  { path: 'displays', group: 'school', icon: 'displays', perm: 'school.displays.manage' },
  { path: 'settings', group: 'school', icon: 'settings', perm: 'school.settings.read' },
  { path: 'onboarding', group: 'school', icon: 'setup', perm: 'school.settings.write' },
  { path: 'subscription', group: 'school', icon: 'subscription', perm: 'school.subscription.read' },
];

function Shell({ me, tenantId, children }: { me: Me; tenantId: string; children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const logout = useLogout();
  const m = me.memberships.find((x) => x.tenantId === tenantId);
  const choose = useChooseLanguage(me.session.kind === 'support');
  if (!m) {
    return (
      <div className="mx-auto max-w-lg p-10">
        <EmptyState
          title={t('school.shell.notFound')}
          description={t('school.shell.notFoundText')}
          action={
            <Button onClick={() => router.push('/select')}>{t('school.select.title')}</Button>
          }
        />
      </div>
    );
  }
  const base = `/t/${tenantId}`;
  const isSupport = me.session.kind === 'support';
  const banners: ReactNode[] = [];
  if (isSupport)
    banners.push(
      <Banner key="support" tone="brand" title={t('school.shell.supportTitle')}>
        {t('school.shell.supportText', { school: m.tenantName })}
      </Banner>,
    );
  if (m.operationalMode === 'read_only')
    banners.push(
      <Banner
        key="ro"
        tone="warning"
        title={t('school.shell.readOnlyTitle', { state: labels.tenantState[m.tenantState] })}
      >
        {t('school.shell.readOnlyText')}
      </Banner>,
    );
  if (m.operationalMode === 'blocked')
    banners.push(
      <Banner
        key="blocked"
        tone="danger"
        title={t('school.shell.blockedTitle', { state: labels.tenantState[m.tenantState] })}
      >
        {t('school.shell.blockedText')}
      </Banner>,
    );
  if (m.operationalMode === 'export_only')
    banners.push(
      <Banner key="off" tone="neutral" title={t('school.shell.offboarding')}>
        {t('school.shell.exportOnly')}
      </Banner>,
    );
  if (m.tenantState === 'trial') banners.push(<TrialBanner key="trial" tenantId={tenantId} />);

  return (
    <SchoolProvider tenantId={tenantId} me={me} membership={m}>
      <SchoolLanguage me={me} membership={m} />
      <AppShell
        brand={<Logo product="" subtitle={m.tenantName} />}
        brandMark={<LogoMark />}
        userName={me.fullName}
        userRole={isSupport ? t('school.shell.support') : labels.schoolRole[m.role]}
        nav={NAV.filter((n) => m.permissions.includes(n.perm)).map((n) => ({
          href: `${base}/${n.path}`,
          label: t(`school.nav.${n.path}`),
          group: t(`school.navGroup.${n.group}`),
          icon: <Icon name={n.icon} />,
          active: pathname.startsWith(`${base}/${n.path}`),
        }))}
        banner={banners.length ? banners : undefined}
        user={
          <div className="flex flex-col gap-1">
            <LanguageSwitch
              codes={schoolLanguages(m)}
              onChoose={(code) => choose.mutate(code)}
              disabled={choose.isPending}
              className="mb-1"
            />
            {me.memberships.length > 1 && (
              <Button
                variant="ghost"
                className="w-full justify-start!"
                onClick={() => router.push('/select')}
              >
                <Icon name="switch" />
                {t('school.shell.switch')}
              </Button>
            )}
            <Button
              variant="ghost"
              className="w-full justify-start!"
              onClick={() =>
                logout.mutate(undefined, { onSettled: () => router.replace('/login') })
              }
            >
              <Icon name="signOut" className="size-5 rtl:-scale-x-100" />
              {t('school.select.signOut')}
            </Button>
          </div>
        }
      >
        {children}
      </AppShell>
    </SchoolProvider>
  );
}

function TrialBanner({ tenantId }: { tenantId: string }) {
  const router = useRouter();
  return (
    <Banner
      tone="info"
      title={t('school.shell.trial')}
      action={
        <Button
          size="sm"
          variant="secondary"
          onClick={() => router.push(`/t/${tenantId}/subscription`)}
        >
          {t('school.shell.viewSubscription')}
        </Button>
      }
    >
      {t('school.shell.trialText')}
    </Banner>
  );
}

export default function TenantLayout({ children }: { children: ReactNode }) {
  const { tenantId } = useParams<{ tenantId: string }>();
  const router = useRouter();
  const toLogin = useCallback(() => router.replace('/login'), [router]);
  return (
    <RequireAuth kinds={['staff', 'support']} onUnauthenticated={toLogin}>
      {(me) => (
        <Shell me={me} tenantId={tenantId}>
          {children}
        </Shell>
      )}
    </RequireAuth>
  );
}
