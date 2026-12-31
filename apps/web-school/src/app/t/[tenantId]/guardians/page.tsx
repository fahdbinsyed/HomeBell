'use client';
import { useRouter } from 'next/navigation';
import { useState } from 'react';
import { unwrap } from '@homebell/api-client';
import {
  guardianStateValues,
  type Guardian,
  type GuardianKind,
  type GuardianState,
} from '@homebell/contracts';
import { formatDate, formatList, labels, t } from '@homebell/copy';
import {
  Badge,
  Button,
  Card,
  DataTable,
  Input,
  LoadMore,
  PageHeader,
  PanelHint,
  Select,
  SplitLayout,
  StateBadge,
  Switch,
} from '@homebell/ui-web';
import { messageFor, useApi, usePagedList } from '@homebell/web-core';
import { GuardianDetail } from '@/components/guardian-detail';
import { countLine, useOverviewCounts } from '@/lib/overview';
import { schoolKey, useSchool } from '@/lib/school';
import { useSignInMethod } from '@/lib/sign-in-codes';
import { useSelection } from '@/lib/selection';

export default function GuardiansPage() {
  const { tenantId, can, canWrite } = useSchool();
  const { client } = useApi();
  const router = useRouter();
  const sel = useSelection((id) => `/t/${tenantId}/guardians/${id}`);
  const counts = useOverviewCounts()?.guardians;
  const method = useSignInMethod();
  const [q, setQ] = useState('');
  const [state, setState] = useState<GuardianState | ''>('');
  const [kind, setKind] = useState<GuardianKind | ''>('');
  const [suspiciousOnly, setSuspiciousOnly] = useState(false);
  const filters = { q, state, kind, suspiciousOnly };
  const list = usePagedList<Guardian>(schoolKey(tenantId, 'guardians', filters), (cursor) =>
    unwrap(
      client.GET('/v1/t/{tenantId}/guardians', {
        params: {
          path: { tenantId },
          query: {
            q: q || undefined,
            state: state || undefined,
            kind: kind || undefined,
            suspiciousOnly: suspiciousOnly || undefined,
            cursor,
            limit: 25,
          },
        },
      }),
    ),
  );
  return (
    <>
      <PageHeader
        title={t('school.guardians.title')}
        description={
          counts
            ? countLine([
                [counts.active, t('school.guardians.countPrimary', { count: counts.active })],
                [
                  counts.additionalActive,
                  t('school.guardians.countAdditional', { count: counts.additionalActive }),
                ],
                [
                  counts.pendingActivation,
                  t('school.guardians.countPending', { count: counts.pendingActivation }),
                ],
                [counts.blocked, t('school.guardians.countBlocked', { count: counts.blocked })],
              ])
            : t('school.guardians.description')
        }
        actions={
          canWrite && (
            <>
              {method === 'school_code' && can('school.guardians.sign_in_codes') && (
                <Button
                  variant="secondary"
                  onClick={() => router.push(`/t/${tenantId}/guardians/letters`)}
                >
                  {t('school.guardians.printLetters')}
                </Button>
              )}
              {can('school.guardians.write') && (
                <Button onClick={() => router.push(`/t/${tenantId}/guardians/new`)}>
                  {t('school.guardians.add')}
                </Button>
              )}
            </>
          )
        }
      />
      <SplitLayout
        aside={
          sel.selected ? (
            <GuardianDetail key={sel.selected} guardianId={sel.selected} />
          ) : (
            <PanelHint>{t('school.guardians.choose')}</PanelHint>
          )
        }
      >
        <Card>
          <div className="mb-3 grid items-center gap-2 md:grid-cols-[minmax(0,1fr)_auto_auto]">
            <Input
              type="search"
              placeholder={t('school.guardians.search')}
              aria-label={t('school.guardians.searchLabel')}
              value={q}
              onChange={(e) => setQ(e.target.value)}
            />
            <Select
              aria-label={t('school.guardians.state')}
              value={state}
              onChange={(e) => setState(e.target.value as GuardianState | '')}
              placeholder={t('school.guardians.anyState')}
              options={guardianStateValues.map((s) => ({
                value: s,
                label: labels.guardianState[s],
              }))}
            />
            <Select
              aria-label={t('school.guardians.type')}
              value={kind}
              onChange={(e) => setKind(e.target.value as GuardianKind | '')}
              placeholder={t('school.guardians.anyType')}
              options={[
                { value: 'primary', label: t('school.guardians.primary') },
                { value: 'additional', label: t('school.guardians.additional') },
              ]}
            />
          </div>
          <div className="mb-3 max-w-64">
            <Switch
              label={t('school.guardians.suspicious')}
              checked={suspiciousOnly}
              onChange={setSuspiciousOnly}
            />
          </div>
          <DataTable
            caption={t('school.guardians.title')}
            rows={list.items}
            loading={list.isPending}
            error={list.error ? messageFor(list.error) : null}
            onRetry={() => list.refetch()}
            rowKey={(g) => g.id}
            bare
            selectedKey={sel.selected}
            onRowClick={(g) => sel.select(g.id)}
            empty={{ title: t('school.guardians.noMatch') }}
            columns={[
              {
                key: 'n',
                header: t('school.guardians.guardian'),
                // Keep short names on one line; the children column takes the wrapping instead.
                className: 'min-w-36',
                cell: (g) => (
                  <>
                    <span className="block font-bold">
                      <bdi>{g.fullName}</bdi>
                    </span>
                    <span className="block text-xs text-text-muted" dir="ltr">
                      {g.maskedPhone}
                    </span>
                  </>
                ),
              },
              {
                key: 'r',
                header: t('school.guardians.relation'),
                cell: (g) =>
                  [...new Set(g.students.map((s) => labels.relationship[s.relationship]))].join(
                    ', ',
                  ) || '—',
                hideOnMobile: true,
              },
              {
                key: 'c',
                header: t('school.guardians.children'),
                cell: (g) =>
                  formatList(
                    g.students.map((s) =>
                      t('school.guardians.child', { name: s.fullName, class: s.className }),
                    ),
                  ) || '—',
                hideOnMobile: true,
              },
              {
                key: 'k',
                header: t('school.guardians.typeAccess'),
                cell: (g) =>
                  [
                    g.kind === 'primary'
                      ? t('school.guardians.primary')
                      : t('school.guardians.additional'),
                    g.validity &&
                      (g.validity.validUntil
                        ? t('school.guardians.until', { date: formatDate(g.validity.validUntil) })
                        : labels.validityMode[g.validity.mode]),
                  ]
                    .filter(Boolean)
                    .join(' · '),
              },
              {
                key: 's',
                header: t('school.guardians.status'),
                cell: (g) => (
                  <span className="flex flex-wrap gap-1">
                    <StateBadge
                      group="guardian"
                      value={g.state}
                      label={labels.guardianState[g.state]}
                    />
                    {(g.suspiciousTransfersLast30Days ?? 0) > 0 && (
                      <Badge tone="danger">{t('school.guardians.suspiciousOne')}</Badge>
                    )}
                  </span>
                ),
              },
            ]}
            footer={
              <LoadMore
                hasMore={!!list.hasNextPage}
                loading={list.isFetchingNextPage}
                onClick={() => list.fetchNextPage()}
                shown={list.items?.length}
                total={list.total}
              />
            }
          />
        </Card>
      </SplitLayout>
    </>
  );
}
