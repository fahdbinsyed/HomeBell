'use client';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { Card, LoadingState, PageHeader, useLink } from '@homebell/ui-web';
import { useApi } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';
import { useSignInMethod } from '@/lib/sign-in-codes';
import { t } from '@homebell/copy';

interface Step {
  done: boolean;
  title: string;
  body: string;
  href: string;
  cta: string;
}

export default function OnboardingPage() {
  const { tenantId, has } = useSchool();
  const { client } = useApi();
  const Link = useLink();
  const method = useSignInMethod();
  const path = { tenantId };
  const q = useQuery({
    queryKey: schoolKey(tenantId, 'onboarding'),
    queryFn: async () => {
      const [classes, overview, staff, displays, settings] = await Promise.all([
        unwrap(client.GET('/v1/t/{tenantId}/classes', { params: { path } })),
        unwrap(client.GET('/v1/t/{tenantId}/overview', { params: { path } })),
        unwrap(client.GET('/v1/t/{tenantId}/staff', { params: { path } })),
        unwrap(client.GET('/v1/t/{tenantId}/displays', { params: { path } })),
        unwrap(client.GET('/v1/t/{tenantId}/settings', { params: { path } })),
      ]);
      return { classes, overview, staff, displays, settings };
    },
  });
  if (q.isPending || !q.data) return <LoadingState rows={6} />;
  const { classes, overview, staff, displays, settings } = q.data;
  const base = `/t/${tenantId}`;
  const totalGuardians = overview.guardians.active + overview.guardians.pendingActivation;
  const steps: Step[] = [
    {
      done: classes.items.length > 0,
      title: t('school.onboarding.classes.title'),
      body: t('school.onboarding.classes.body'),
      href: `${base}/settings`,
      cta: t('school.onboarding.classes.cta'),
    },
    {
      done: overview.students.active > 0,
      title: t('school.onboarding.students.title'),
      body: t('school.onboarding.students.body'),
      href: `${base}/students/import`,
      cta: t('school.onboarding.students.cta'),
    },
    {
      done: settings.dismissal.windows.length > 0,
      title: t('school.onboarding.windows.title'),
      body: t('school.onboarding.windows.body'),
      href: `${base}/settings`,
      cta: t('school.onboarding.windows.cta'),
    },
    {
      done: staff.members.length + staff.pendingInvitations.length > 1,
      title: t('school.onboarding.team.title'),
      body: t('school.onboarding.team.body'),
      href: `${base}/staff`,
      cta: t('school.onboarding.team.cta'),
    },
    ...(has('dismissal.display')
      ? [
          {
            done: displays.items.some((d) => d.state === 'active'),
            title: t('school.onboarding.display.title'),
            body: t('school.onboarding.display.body'),
            href: `${base}/displays`,
            cta: t('school.onboarding.display.cta'),
          },
        ]
      : []),
    {
      done: totalGuardians > 0 && overview.guardians.active / totalGuardians >= 0.5,
      title: t('school.onboarding.appTitle'),
      body: t(
        method === 'school_code' ? 'school.onboarding.appBodyCode' : 'school.onboarding.appBody',
        { active: overview.guardians.active, total: totalGuardians },
      ),
      href: `${base}/guardians`,
      cta: t('school.onboarding.appCta'),
    },
  ];
  const done = steps.filter((s) => s.done).length;
  return (
    <>
      <PageHeader
        title={t('school.onboarding.title')}
        description={t('school.onboarding.progress', { done, total: steps.length })}
      />
      <div
        className="mb-6 h-2 rounded-full bg-surface-muted"
        role="progressbar"
        aria-valuenow={done}
        aria-valuemin={0}
        aria-valuemax={steps.length}
        aria-label={t('school.onboarding.progressLabel')}
      >
        <div
          className="h-2 rounded-full bg-success-fg"
          style={{ width: `${(done / steps.length) * 100}%` }}
        />
      </div>
      <ol className="flex flex-col gap-3">
        {steps.map((s, i) => (
          <li key={s.title}>
            <Card>
              <div className="flex flex-wrap items-center justify-between gap-4">
                <div className="flex items-start gap-3">
                  <span
                    aria-hidden
                    className={`flex size-7 shrink-0 items-center justify-center rounded-full text-sm font-semibold ${s.done ? 'bg-success-bg text-success-fg' : 'bg-surface-muted text-text-muted'}`}
                  >
                    {s.done ? '✓' : i + 1}
                  </span>
                  <div>
                    <p className="font-medium">
                      {s.title}
                      <span className="sr-only">
                        {' '}
                        {s.done ? t('school.onboarding.done') : t('school.onboarding.todo')}
                      </span>
                    </p>
                    <p className="text-sm text-text-muted">{s.body}</p>
                  </div>
                </div>
                <Link href={s.href} className="text-sm font-medium text-primary hover:underline">
                  {s.cta}
                </Link>
              </div>
            </Card>
          </li>
        ))}
      </ol>
    </>
  );
}
