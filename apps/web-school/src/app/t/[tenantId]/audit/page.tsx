'use client';
import { useState } from 'react';
import { unwrap } from '@homebell/api-client';
import { auditActionValues, type AuditAction, type AuditLogEntry } from '@homebell/contracts';
import { auditLabel, formatDateTime, t } from '@homebell/copy';
import { Badge, DataTable, Input, LoadMore, PageHeader, Select } from '@homebell/ui-web';
import { messageFor, useApi, usePagedList } from '@homebell/web-core';
import { schoolKey, useSchool } from '@/lib/school';

export default function SchoolAuditPage() {
  const { tenantId } = useSchool();
  const { client } = useApi();
  const [action, setAction] = useState<AuditAction | ''>('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const query = { action: action || undefined, from: from || undefined, to: to || undefined };
  const list = usePagedList<AuditLogEntry>(schoolKey(tenantId, 'audit', query), (cursor) =>
    unwrap(
      client.GET('/v1/t/{tenantId}/audit-logs', {
        params: { path: { tenantId }, query: { ...query, cursor } },
      }),
    ),
  );
  return (
    <>
      <PageHeader title={t('school.audit.title')} description={t('school.audit.description')} />
      <div className="mb-4 grid gap-3 sm:grid-cols-[1fr_170px_170px]">
        <Select
          aria-label={t('school.audit.action')}
          value={action}
          onChange={(e) => setAction(e.target.value as AuditAction | '')}
          placeholder={t('school.audit.allActions')}
          options={auditActionValues.map((a) => ({ value: a, label: auditLabel(a) }))}
        />
        <Input
          aria-label={t('school.audit.from')}
          type="date"
          value={from}
          onChange={(e) => setFrom(e.target.value)}
        />
        <Input
          aria-label={t('school.audit.to')}
          type="date"
          value={to}
          onChange={(e) => setTo(e.target.value)}
        />
      </div>
      <DataTable
        caption={t('school.audit.title')}
        rows={list.items}
        loading={list.isPending}
        error={list.error ? messageFor(list.error) : null}
        rowKey={(a) => a.id}
        empty={{ title: t('school.audit.noMatch') }}
        columns={[
          {
            key: 'at',
            header: t('school.audit.when'),
            cell: (a) => <span className="whitespace-nowrap">{formatDateTime(a.occurredAt)}</span>,
          },
          {
            key: 'a',
            header: t('school.audit.action'),
            cell: (a) => <span className="font-medium">{auditLabel(a.action)}</span>,
          },
          {
            key: 'o',
            header: t('school.audit.outcomeCol'),
            cell: (a) => (
              <Badge
                tone={
                  a.outcome === 'success'
                    ? 'success'
                    : a.outcome === 'denied'
                      ? 'warning'
                      : 'danger'
                }
              >
                {t(`school.audit.outcome.${a.outcome}`)}
              </Badge>
            ),
          },
          {
            key: 'w',
            header: t('school.audit.by'),
            cell: (a) => (
              <span>
                <bdi>{a.actor.displayName}</bdi>
                {a.actor.type === 'support' && (
                  <Badge tone="brand" className="ms-1">
                    {t('school.audit.support')}
                  </Badge>
                )}
              </span>
            ),
          },
          {
            key: 't',
            header: t('school.audit.target'),
            cell: (a) => (a.targetLabel ? <bdi>{a.targetLabel}</bdi> : '—'),
            hideOnMobile: true,
          },
          {
            key: 'r',
            header: t('school.audit.reason'),
            cell: (a) => a.reasonCode ?? '—',
            hideOnMobile: true,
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
    </>
  );
}
