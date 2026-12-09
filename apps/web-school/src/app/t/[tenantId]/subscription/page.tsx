'use client';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { formatDate, formatNumber, labels, t } from '@homebell/copy';
import {
  Banner,
  Card,
  ErrorState,
  KeyValue,
  LoadingState,
  PageHeader,
  StateBadge,
} from '@homebell/ui-web';
import { messageFor, useApi } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';

export default function SubscriptionPage() {
  const { tenantId, entitlements } = useSchool();
  const { client } = useApi();
  const sub = useQuery({
    queryKey: schoolKey(tenantId, 'subscription'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/subscription', { params: { path: { tenantId } } })),
  });
  if (sub.isPending) return <LoadingState />;
  if (sub.error)
    return <ErrorState message={messageFor(sub.error)} onRetry={() => sub.refetch()} />;
  const s = sub.data;
  return (
    <>
      <PageHeader
        title={t('school.subscription.title')}
        description={t('school.subscription.description')}
        badge={<StateBadge group="tenant" value={s.state} label={labels.tenantState[s.state]} />}
      />
      {s.daysUntilExpiry != null && s.daysUntilExpiry <= 14 && s.daysUntilExpiry >= 0 && (
        <div className="mb-4">
          <Banner
            tone="warning"
            title={t('school.subscription.endsIn', { count: s.daysUntilExpiry })}
          >
            {t('school.subscription.renew')}
          </Banner>
        </div>
      )}
      <div className="grid gap-6 lg:grid-cols-2">
        <Card title={t('school.subscription.plan')}>
          <KeyValue
            items={[
              {
                label: t('school.subscription.plan'),
                value: s.planName ?? t('school.subscription.notAssigned'),
              },
              {
                label: t('school.subscription.status'),
                value: `${labels.tenantState[s.state]} · ${labels.operationalMode[s.operationalMode]}`,
              },
              {
                label: t('school.subscription.accessEnds'),
                value: s.expiresAt ? formatDate(s.expiresAt) : t('school.subscription.noEnd'),
              },
              {
                label: t('school.subscription.term'),
                value: t('school.subscription.range', {
                  from: formatDate(s.termStartDate),
                  to: formatDate(s.termEndDate),
                }),
              },
            ]}
          />
        </Card>
        <Card title={t('school.subscription.limits')}>
          <ul className="flex flex-col gap-2 text-sm">
            {s.limits.map((l) => (
              <li key={l.key} className="flex justify-between gap-2">
                <span className="text-text-muted">{labels.limit[l.key]}</span>
                <span className="tabular-nums" dir="ltr">
                  {l.used !== null && l.used !== undefined ? `${l.used} / ` : ''}
                  {formatNumber(l.value)}
                </span>
              </li>
            ))}
          </ul>
        </Card>
        <Card title={t('school.subscription.features')} className="lg:col-span-2">
          <ul className="grid gap-2 text-sm sm:grid-cols-2">
            {entitlements?.features
              .filter(
                (f) =>
                  ![
                    'audio.announcements',
                    'qr.verification',
                    'campus.multi',
                    'sso.enterprise',
                  ].includes(f.key),
              )
              .map((f) => (
                <li key={f.key} className="flex items-center gap-2">
                  <span aria-hidden className={f.enabled ? 'text-success-fg' : 'text-text-muted'}>
                    {f.enabled ? '✓' : '—'}
                  </span>
                  <span className={f.enabled ? '' : 'text-text-muted'}>
                    {labels.feature[f.key]}
                  </span>
                </li>
              ))}
          </ul>
        </Card>
      </div>
    </>
  );
}
