'use client';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type {
  DeviceTransferReportRow,
  GuardianActivityRow,
  PickupReportPage,
  PickupReportRow,
  UsageReport,
} from '@homebell/contracts';
import { formatDate, formatDateTime, formatRelative, formatTime, labels, t } from '@homebell/copy';
import {
  Badge,
  Button,
  DataTable,
  Input,
  LoadMore,
  PageHeader,
  StatCard,
  StateBadge,
  useToast,
} from '@homebell/ui-web';
import { messageFor, useApi, usePagedList } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';

type Report = 'pickups' | 'unresolved' | 'guardian-activity' | 'device-transfers' | 'usage';
const TABS: Report[] = ['pickups', 'unresolved', 'guardian-activity', 'device-transfers', 'usage'];
const tabLabel = (r: Report) => t(`school.reports.tabs.${r}`);
const iso = (d: Date) => d.toISOString().slice(0, 10);

function PickupColumns() {
  return [
    {
      key: 'd',
      header: t('school.reports.date'),
      cell: (r: PickupReportRow) => formatDate(r.queueDate),
    },
    {
      key: 's',
      header: t('school.reports.student'),
      cell: (r: PickupReportRow) => (
        <div>
          <span className="block font-medium">
            <bdi>{r.studentName}</bdi>
          </span>
          <span className="block text-xs text-text-muted">
            <bdi>{r.className}</bdi>
          </span>
        </div>
      ),
    },
    {
      key: 'g',
      header: t('school.reports.guardian'),
      cell: (r: PickupReportRow) => (
        <div>
          <span className="block">
            <bdi>{r.guardianName}</bdi>
          </span>
          <p className="text-xs text-text-muted">{t(`school.reports.kind.${r.guardianKind}`)}</p>
        </div>
      ),
      hideOnMobile: true,
    },
    {
      key: 'st',
      header: t('school.reports.outcome'),
      cell: (r: PickupReportRow) => (
        <div className="flex flex-col gap-1">
          <StateBadge group="pickup" value={r.state} label={labels.pickupState[r.state]} />
          {r.resolution && (
            <span className="text-xs text-text-muted">{labels.resolution[r.resolution]}</span>
          )}
        </div>
      ),
    },
    {
      key: 't',
      header: t('school.reports.requestedConfirmed'),
      cell: (r: PickupReportRow) =>
        t('school.reports.timeRange', {
          from: formatTime(r.requestedAt),
          to: r.acknowledgedAt ? formatTime(r.acknowledgedAt) : '—',
        }),
      hideOnMobile: true,
    },
    {
      key: 'm',
      header: t('school.reports.minutes'),
      cell: (r: PickupReportRow) => r.minutesToAcknowledge ?? '—',
    },
  ];
}

export default function ReportsPage() {
  const { tenantId, can, has } = useSchool();
  const { client } = useApi();
  const toast = useToast();
  const [report, setReport] = useState<Report>('pickups');
  const [from, setFrom] = useState(iso(new Date(Date.now() - 6 * 86_400_000)));
  const [to, setTo] = useState(iso(new Date()));
  const range = { from: from || undefined, to: to || undefined };
  const path = { tenantId };
  const pickups = usePagedList<PickupReportRow>(
    schoolKey(tenantId, 'report', report, range),
    (cursor) =>
      (report === 'unresolved'
        ? unwrap(
            client.GET('/v1/t/{tenantId}/reports/unresolved', {
              params: { path, query: { ...range, cursor } },
            }),
          )
        : unwrap(
            client.GET('/v1/t/{tenantId}/reports/pickups', {
              params: { path, query: { ...range, cursor } },
            }),
          )) as Promise<PickupReportPage>,
    report === 'pickups' || report === 'unresolved',
  );
  const totals = useQuery({
    queryKey: schoolKey(tenantId, 'report-totals', report, range),
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/reports/pickups', {
          params: { path, query: { ...range, limit: 1 } },
        }),
      ) as Promise<PickupReportPage>,
    enabled: report === 'pickups',
  });
  const activity = usePagedList<GuardianActivityRow>(
    schoolKey(tenantId, 'report', 'activity', range),
    (cursor) =>
      unwrap(
        client.GET('/v1/t/{tenantId}/reports/guardian-activity', {
          params: { path, query: { ...range, cursor } },
        }),
      ) as never,
    report === 'guardian-activity',
  );
  const transfers = usePagedList<DeviceTransferReportRow>(
    schoolKey(tenantId, 'report', 'transfers', range),
    (cursor) =>
      unwrap(
        client.GET('/v1/t/{tenantId}/reports/device-transfers', {
          params: { path, query: { ...range, cursor } },
        }),
      ) as never,
    report === 'device-transfers',
  );
  const usage = useQuery({
    queryKey: schoolKey(tenantId, 'report', 'usage', range),
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/reports/usage', { params: { path, query: range } }),
      ) as Promise<UsageReport>,
    enabled: report === 'usage',
  });

  const exportCsv = async () => {
    const url = `/v1/t/{tenantId}/reports/${report}` as '/v1/t/{tenantId}/reports/pickups';
    const r = await client.GET(url, {
      params: { path, query: { ...range, format: 'csv' } },
      parseAs: 'text',
    });
    if (!r.response.ok) return toast(messageFor(r.error), 'danger');
    const href = URL.createObjectURL(new Blob([r.data as unknown as string], { type: 'text/csv' }));
    Object.assign(document.createElement('a'), {
      href,
      download: `${report}-${from}-to-${to}.csv`,
    }).click();
    URL.revokeObjectURL(href);
  };

  const sum = totals.data?.totals;
  const maxRequests = Math.max(1, ...(usage.data?.days.map((d) => d.requests) ?? [1]));
  return (
    <>
      <PageHeader
        title={t('school.reports.reports')}
        description={t('school.reports.dismissalHistoryAndAccountability')}
        actions={
          can('school.reports.export') &&
          has('reports.export') && (
            <Button variant="secondary" onClick={exportCsv}>
              {t('school.reports.exportCsv')}
            </Button>
          )
        }
      />
      <div className="mb-4 flex flex-wrap items-end gap-3">
        <div
          role="tablist"
          aria-label={t('school.reports.report')}
          className="flex flex-wrap gap-1.5"
        >
          {TABS.map((k) => (
            <button
              key={k}
              role="tab"
              aria-selected={report === k}
              type="button"
              onClick={() => setReport(k)}
              className={`h-[34px] rounded-full border px-3 text-[13px] font-bold ${report === k ? 'border-primary bg-primary text-primary-text' : 'border-border-strong bg-surface text-text hover:bg-row-hover'}`}
            >
              {tabLabel(k)}
            </button>
          ))}
        </div>
        <label className="text-sm">
          {t('school.reports.from')}{' '}
          <Input
            type="date"
            value={from}
            max={to}
            onChange={(e) => setFrom(e.target.value)}
            className="mt-1 w-40"
          />
        </label>
        <label className="text-sm">
          {t('school.reports.to')}{' '}
          <Input
            type="date"
            value={to}
            min={from}
            onChange={(e) => setTo(e.target.value)}
            className="mt-1 w-40"
          />
        </label>
      </div>
      {report === 'pickups' && sum && (
        <div className="mb-4 grid gap-4 sm:grid-cols-2 lg:grid-cols-5">
          <StatCard label={t('school.reports.requests')} value={sum.requests} />
          <StatCard label={t('school.reports.pickedUp')} value={sum.acknowledged} tone="success" />
          <StatCard label={t('school.reports.cancelled')} value={sum.cancelled} />
          <StatCard
            label={t('school.reports.needsFollowUp')}
            value={sum.exceptions}
            tone={sum.exceptions ? 'danger' : undefined}
          />
          <StatCard
            label={t('school.reports.medianMinutesToConfirm')}
            value={sum.medianMinutesToAcknowledge ?? '—'}
          />
        </div>
      )}
      {(report === 'pickups' || report === 'unresolved') && (
        <DataTable
          caption={tabLabel(report)}
          rows={pickups.items}
          loading={pickups.isPending}
          error={pickups.error ? messageFor(pickups.error) : null}
          rowKey={(r) => r.requestId}
          empty={{
            title:
              report === 'unresolved'
                ? t('school.reports.noUnresolvedAcknowledgmentsIn')
                : t('school.reports.noPickupsInThis'),
          }}
          columns={PickupColumns()}
          footer={
            <LoadMore
              hasMore={!!pickups.hasNextPage}
              loading={pickups.isFetchingNextPage}
              onClick={() => pickups.fetchNextPage()}
              shown={pickups.items?.length}
              total={pickups.total}
            />
          }
        />
      )}
      {report === 'guardian-activity' && (
        <DataTable
          caption={t('school.reports.guardianActivity')}
          rows={activity.items}
          loading={activity.isPending}
          error={activity.error ? messageFor(activity.error) : null}
          rowKey={(r) => r.guardianId}
          columns={[
            {
              key: 'n',
              header: t('school.reports.guardian'),
              cell: (r) => (
                <div>
                  <p className="font-medium">{r.fullName}</p>
                  <p className="text-xs text-text-muted">{r.kind}</p>
                </div>
              ),
            },
            {
              key: 's',
              header: t('school.reports.status'),
              cell: (r) => (
                <StateBadge
                  group="guardian"
                  value={r.state}
                  label={labels.guardianState[r.state]}
                />
              ),
            },
            { key: 'r', header: t('school.reports.requests'), cell: (r) => r.requests },
            { key: 'a', header: t('school.reports.confirmed'), cell: (r) => r.acknowledged },
            {
              key: 'u',
              header: t('school.reports.unresolved'),
              cell: (r) => (r.unresolved ? <Badge tone="danger">{r.unresolved}</Badge> : 0),
            },
            {
              key: 'l',
              header: t('school.reports.lastActive'),
              cell: (r) => formatRelative(r.lastActiveAt),
              hideOnMobile: true,
            },
          ]}
          footer={
            <LoadMore
              hasMore={!!activity.hasNextPage}
              loading={activity.isFetchingNextPage}
              onClick={() => activity.fetchNextPage()}
            />
          }
        />
      )}
      {report === 'device-transfers' && (
        <DataTable
          caption={t('school.reports.deviceTransfers')}
          rows={transfers.items}
          loading={transfers.isPending}
          error={transfers.error ? messageFor(transfers.error) : null}
          rowKey={(r) => r.transfer.id}
          empty={{ title: t('school.reports.noDeviceTransfersIn') }}
          columns={[
            {
              key: 'at',
              header: t('school.reports.when'),
              cell: (r) => formatDateTime(r.transfer.at),
            },
            {
              key: 'g',
              header: t('school.reports.guardian'),
              cell: (r) => <bdi>{r.guardianName}</bdi>,
            },
            {
              key: 'm',
              header: t('school.reports.move'),
              cell: (r) =>
                t('school.reports.deviceMove', {
                  from: r.transfer.fromDevice?.model ?? '—',
                  to: r.transfer.toDevice.model,
                }),
            },
            {
              key: 'f',
              header: t('school.reports.flags'),
              cell: (r) => (
                <span className="flex gap-1">
                  {r.transfer.suspicious && (
                    <Badge tone="danger">{t('school.reports.suspicious')}</Badge>
                  )}
                  {r.transfer.viaOverride && (
                    <Badge tone="warning">{t('school.reports.override')}</Badge>
                  )}
                </span>
              ),
            },
          ]}
        />
      )}
      {report === 'usage' && usage.data && (
        <div className="rounded-lg border border-border bg-surface p-5">
          <p className="mb-4 text-sm text-text-muted">
            {t('school.reports.requestsPerDay', {
              from: formatDate(usage.data.from),
              to: formatDate(usage.data.to),
            })}
          </p>
          <ol className="flex flex-col gap-2">
            {usage.data.days.map((d) => (
              <li
                key={d.date}
                className="grid grid-cols-[90px_1fr_80px] items-center gap-3 text-sm"
              >
                <span className="text-text-muted">
                  {formatDate(d.date, { weekday: 'short', day: 'numeric', month: 'short' })}
                </span>
                <span className="h-3 rounded bg-surface-muted" aria-hidden>
                  <span
                    className="block h-3 rounded bg-primary"
                    style={{ width: `${(d.requests / maxRequests) * 100}%` }}
                  />
                </span>
                <span className="tabular-nums">
                  {t('school.reports.dayCount', { requests: d.requests, exceptions: d.exceptions })}
                </span>
              </li>
            ))}
          </ol>
        </div>
      )}
    </>
  );
}
