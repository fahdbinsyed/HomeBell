'use client';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { QueueItem } from '@homebell/contracts';
import {
  Badge,
  Button,
  EmptyState,
  ErrorState,
  LoadingState,
  StatCard,
  cn,
  useToast,
  stacked,
} from '@homebell/ui-web';
import { formatDate, formatTime, labels, minutesSince, t } from '@homebell/copy';
import { messageFor, useApi, useLiveQueue } from '@homebell/web-core';
import {
  CancelDialog,
  ConnectionPill,
  PickupBadge,
  RequestDetailDialog,
  ResolveDialog,
  useNow,
  useQueueActions,
} from '@/components/queue-parts';
import { schoolKey, useSchool } from '@/lib/school';

const nameOf = (i: QueueItem) =>
  `${i.student.preferredName ?? i.student.firstName} ${i.student.lastName}`;

const classOf = (i: QueueItem) =>
  `${i.student.className}${i.student.sectionName ? ` ${i.student.sectionName}` : ''}`;

type StatusFilter = 'all' | 'waiting' | 'sent_out' | 'follow_up' | 'closed';

const control =
  'h-10 min-w-0 rounded-md border border-border-strong bg-surface text-[13px] text-text focus-within:outline-2 focus-within:outline-offset-1 focus-within:outline-focus';

function AlertCard({
  tone,
  title,
  children,
  action,
}: {
  tone: 'danger' | 'warning' | 'brand';
  title: string;
  children: React.ReactNode;
  action?: { label: string; ariaLabel: string; onClick: () => void };
}) {
  const color = {
    danger: 'bg-danger-bg text-danger-deep',
    warning: 'bg-warning-bg text-warning-fg',
    brand: 'bg-brand-bg text-brand-fg',
  }[tone];
  return (
    <li className={cn('flex flex-col items-start gap-1 rounded-lg p-3.5', color)}>
      <h3 className="text-base font-bold leading-5">{title}</h3>
      <p className="text-[13px] leading-[19px]">{children}</p>
      {action && (
        <button
          type="button"
          onClick={action.onClick}
          aria-label={action.ariaLabel}
          className="text-[13px] font-bold underline underline-offset-2"
        >
          {action.label}
        </button>
      )}
    </li>
  );
}

export default function LiveQueuePage() {
  const { tenantId, can, canWrite, has } = useSchool();
  const { client } = useApi();
  const q = useLiveQueue(tenantId);
  const now = useNow();
  const overview = useQuery({
    queryKey: schoolKey(tenantId, 'overview', 'queue'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/overview', { params: { path: { tenantId } } })),
    refetchInterval: 60_000,
  });
  const { sendOut, bulk } = useQueueActions(tenantId);
  const classes = useQuery({
    queryKey: schoolKey(tenantId, 'classes'),
    queryFn: () =>
      unwrap(client.GET('/v1/t/{tenantId}/classes', { params: { path: { tenantId } } })),
  });
  const [classId, setClassId] = useState('');
  const [status, setStatus] = useState<StatusFilter>('all');
  const [search, setSearch] = useState('');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [cancelling, setCancelling] = useState<QueueItem | null>(null);
  const [resolving, setResolving] = useState<QueueItem | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);
  const dispatch = canWrite && can('school.queue.dispatch');
  // "Sent out" is optional (ADR-0008): guardians confirm pickup in the app, which closes the request.
  // Shown only when the plan includes it and the school has it switched on.
  const sentOutStep =
    has('dismissal.sent_out_step') && (q.snapshot.data?.sentOutStepEnabled ?? false);

  const filtered = useMemo(() => {
    const s = search.trim().toLowerCase();
    return q.items.filter(
      (i) =>
        (!classId || i.student.classId === classId) &&
        (!s ||
          `${i.student.firstName} ${i.student.lastName} ${i.guardian.fullName}`
            .toLowerCase()
            .includes(s)),
    );
  }, [q.items, classId, search]);
  // A request waiting past the school's limit is a late pickup. Worked out against the clock
  // so it moves on time even when no new event arrives. Its state stays `requested`.
  const followUpMs = (q.snapshot.data?.followUpAfterMinutes ?? 10) * 60_000;
  const isOverdue = (i: QueueItem) =>
    i.state === 'requested' && now.getTime() - Date.parse(i.requestedAt) > followUpMs;
  const byTime =
    (pick: (i: QueueItem) => string | null | undefined) => (a: QueueItem, b: QueueItem) =>
      (pick(a) ?? '').localeCompare(pick(b) ?? '');
  const allRequested = filtered
    .filter((i) => i.state === 'requested')
    .sort(byTime((i) => i.requestedAt));
  const overdue = allRequested.filter(isOverdue);
  const exceptions = filtered
    .filter((i) => i.state === 'exception')
    .sort(byTime((i) => i.requestedAt));
  const waiting = allRequested.filter((i) => !isOverdue(i));
  const sentOut = filtered.filter((i) => i.state === 'sent_out').sort(byTime((i) => i.sentOutAt));
  const closed = filtered
    .filter((i) => ['acknowledged', 'cancelled', 'resolved'].includes(i.state))
    .sort(byTime((i) => i.closedAt))
    .reverse();
  const rows = {
    // The full day's closed requests are one filter away; here only the latest, so open ones stay in view.
    all: [...exceptions, ...overdue, ...waiting, ...sentOut, ...closed.slice(0, 12)],
    waiting: [...overdue, ...waiting],
    sent_out: sentOut,
    follow_up: [...exceptions, ...overdue],
    closed,
  }[status];
  const toggle = (id: string, v: boolean) =>
    setSelected((s) => {
      const n = new Set(s);
      if (v) n.add(id);
      else n.delete(id);
      return n;
    });
  const selectedRequested = allRequested.filter((i) => selected.has(i.id)).map((i) => i.id);

  // Tell staff on this page when a request newly passes the limit. Requests already overdue when the page
  // opens are only shown in the table, so opening the page doesn't fire a burst of toasts.
  const toast = useToast();
  const seenOverdue = useRef<Set<string> | null>(null);
  const overdueAll = q.items.filter(isOverdue);
  const overdueKey = overdueAll.map((i) => i.id).join(',');
  useEffect(() => {
    if (!q.snapshot.data) return;
    if (!seenOverdue.current) {
      seenOverdue.current = new Set(overdueAll.map((i) => i.id));
      return;
    }
    const fresh = overdueAll.filter((i) => !seenOverdue.current!.has(i.id));
    fresh.forEach((i) => seenOverdue.current!.add(i.id));
    if (fresh.length === 0) return;
    const mins = Math.round(followUpMs / 60_000);
    const first = fresh[0]!;
    const name = nameOf(first);
    toast(
      fresh.length === 1
        ? t('school.queue.overdueOne', { name, minutes: mins })
        : t('school.queue.overdueMany', { count: fresh.length, minutes: mins }),
      'warning',
    );
  }, [overdueKey, q.snapshot.data]);

  const actionsFor = (i: QueueItem) => {
    if (i.state === 'requested' && dispatch)
      return (
        <>
          {sentOutStep && (
            <Button
              className="whitespace-nowrap"
              size="sm"
              loading={sendOut.isPending && sendOut.variables === i.id}
              onClick={() => sendOut.mutate(i.id)}
            >
              {t('school.queue.sentOut')}
            </Button>
          )}
          <Button
            size="sm"
            variant={sentOutStep ? 'ghost' : 'secondary'}
            onClick={() => setCancelling(i)}
          >
            {t('school.queue.cancel')}
          </Button>
        </>
      );
    if (i.state === 'sent_out' && dispatch)
      return (
        <Button size="sm" variant="secondary" onClick={() => setCancelling(i)}>
          {t('school.queue.cancel')}
        </Button>
      );
    if (i.state === 'exception' && canWrite && can('school.queue.resolve'))
      return (
        <Button size="sm" variant="secondary" onClick={() => setResolving(i)}>
          {t('school.queue.resolve')}
        </Button>
      );
    return (
      <Button size="sm" variant="secondary" onClick={() => setOpenId(i.id)}>
        {t('school.queue.details')}
      </Button>
    );
  };
  const statusBadge = (i: QueueItem) => {
    if (isOverdue(i)) return <Badge tone="danger">{t('school.queue.latePickup')}</Badge>;
    if (i.state === 'sent_out')
      return <Badge tone="warning">{t('school.queue.sentOutAwaitingConfirmation')}</Badge>;
    if (i.state === 'acknowledged')
      return (
        <Badge tone="success">
          {t('school.queue.pickedUpAt', { time: formatTime(i.closedAt) })}
        </Badge>
      );
    return <PickupBadge state={i.state} />;
  };

  if (q.snapshot.isPending) return <LoadingState rows={8} />;
  if (q.snapshot.error)
    return <ErrorState message={messageFor(q.snapshot.error)} onRetry={() => q.refresh()} />;

  const count = (state: QueueItem['state']) => q.items.filter((i) => i.state === state).length;
  const lateMins = Math.round(followUpMs / 60_000);
  const exceptionsAll = q.items.filter((i) => i.state === 'exception');
  const reminded = q.items.filter((i) => i.state === 'sent_out' && i.reminderSentAt);
  const selectable = dispatch && sentOutStep;
  const online = overview.data?.displays.online;
  const th =
    'whitespace-nowrap [&:lang(ta)]:whitespace-normal border-b border-border px-3 py-2.5 text-start font-bold';

  return (
    <div className="flex flex-col gap-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-[26px] font-extrabold leading-[33px] text-text">
            {t('school.queue.title', {
              date: formatDate(q.snapshot.data.queueDate, {
                weekday: 'long',
                day: 'numeric',
                month: 'long',
              }),
            })}
          </h1>
          <p className="mt-0.5 text-sm text-text-muted">
            {t('school.queue.nowLine', { time: formatTime(now.toISOString()) })}
          </p>
        </div>
        <ConnectionPill
          state={q.connection}
          detail={
            online === undefined
              ? undefined
              : t('school.queue.displaysConnected', { count: online })
          }
        />
      </div>
      <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
        <StatCard label={t('school.queue.requestsToday')} value={q.items.length} />
        <StatCard label={t('school.queue.pickedUp')} value={count('acknowledged')} tone="success" />
        <StatCard label={t('school.queue.waitingNow')} value={count('requested')} />
        <StatCard
          label={t('school.queue.awaitingParentConfirmation')}
          value={count('sent_out')}
          tone="warning"
        />
        <StatCard
          label={t('school.queue.latePickups', { minutes: lateMins })}
          value={overdueAll.length}
          tone={overdueAll.length ? 'danger' : undefined}
        />
        <StatCard
          label={t('school.queue.needsFollowUp')}
          value={exceptionsAll.length}
          tone={exceptionsAll.length ? 'danger' : undefined}
        />
      </div>
      <div className="flex flex-wrap items-start gap-5">
        <section
          aria-labelledby="queue-title"
          className="flex min-w-0 flex-[999_1_min-content] flex-col gap-3 rounded-xl border border-border bg-surface p-4"
        >
          <div className="flex flex-wrap items-center justify-between gap-3">
            <h2 id="queue-title" className="text-lg font-extrabold">
              {t('school.queue.livePickupQueue')}
            </h2>
            <div className="flex min-w-0 max-w-full flex-wrap items-center gap-2">
              {selectable && selectedRequested.length > 0 && (
                <Button
                  size="sm"
                  loading={bulk.isPending}
                  onClick={() =>
                    bulk.mutate(selectedRequested, { onSuccess: () => setSelected(new Set()) })
                  }
                >
                  {t('school.queue.sendSelected', { count: selectedRequested.length })}
                </Button>
              )}
              <label
                className={cn(control, 'flex min-w-[210px] max-w-full items-center gap-2 px-3')}
              >
                <svg
                  width="16"
                  height="16"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2"
                  strokeLinecap="round"
                  className="shrink-0 text-text-muted"
                  aria-hidden
                >
                  <circle cx="11" cy="11" r="7" />
                  <path d="m20 20-3.5-3.5" />
                </svg>
                {/* As wide as its hint in every language (Tamil's is long), and steady while typing: an
                    invisible copy of the hint sets the width and the input fills the same cell. */}
                <span className="grid min-w-0 flex-1">
                  <span
                    aria-hidden
                    className="invisible col-start-1 row-start-1 whitespace-pre pe-2"
                  >
                    {t('school.queue.studentOrGuardian')}
                  </span>
                  <input
                    type="search"
                    size={1}
                    className="col-start-1 row-start-1 w-full min-w-0 bg-transparent outline-none placeholder:text-text-muted"
                    placeholder={t('school.queue.studentOrGuardian')}
                    aria-label={t('school.queue.searchTheQueue')}
                    value={search}
                    onChange={(e) => setSearch(e.target.value)}
                  />
                </span>
              </label>
              <select
                className={cn(control, 'max-w-full px-3 font-bold')}
                aria-label={t('school.queue.filterByClass')}
                value={classId}
                onChange={(e) => setClassId(e.target.value)}
              >
                <option value="">{t('school.queue.allClasses')}</option>
                {(classes.data?.items ?? []).map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
              <select
                className={cn(control, 'max-w-full px-3 font-bold')}
                aria-label={t('school.queue.filterByStatus')}
                value={status}
                onChange={(e) => setStatus(e.target.value as StatusFilter)}
              >
                <option value="all">{t('school.queue.allStatuses')}</option>
                <option value="waiting">{t('school.queue.waiting')}</option>
                <option value="sent_out">{t('school.queue.awaitingConfirmation')}</option>
                <option value="follow_up">{t('school.queue.lateOrFollowUp')}</option>
                <option value="closed">{t('school.queue.closed')}</option>
              </select>
            </div>
          </div>
          {rows.length === 0 ? (
            q.items.length === 0 ? (
              <EmptyState
                title={t('school.queue.quietSoFar')}
                description={t('school.queue.requestsAppearHereThe')}
              />
            ) : (
              <p className="p-6 text-center text-sm text-text-muted">
                {t('school.queue.noRequestsMatchThese')}
              </p>
            )
          ) : (
            <div className="overflow-x-auto">
              <table role="table" className={cn('w-full text-start text-sm', stacked.table)}>
                <caption className="sr-only">{t('school.queue.pickupRequestsForToday')}</caption>
                <thead role="rowgroup" className={cn('text-xs text-text-muted', stacked.head)}>
                  <tr role="row">
                    {selectable && (
                      <th role="columnheader" scope="col" className={cn(th, 'w-8')}>
                        <span className="sr-only">{t('school.queue.select')}</span>
                      </th>
                    )}
                    <th role="columnheader" scope="col" className={th}>
                      {t('school.queue.student')}
                    </th>
                    <th role="columnheader" scope="col" className={cn(th, 'max-xl:hidden')}>
                      {t('school.queue.class')}
                    </th>
                    <th role="columnheader" scope="col" className={th}>
                      {t('school.queue.pickedUpBy')}
                    </th>
                    <th
                      role="columnheader"
                      scope="col"
                      className={cn(th, 'md:max-lg:[&:lang(ta)]:hidden')}
                    >
                      {t('school.queue.requested')}
                    </th>
                    <th role="columnheader" scope="col" className={th}>
                      {t('school.queue.waiting')}
                    </th>
                    <th role="columnheader" scope="col" className={th}>
                      {t('school.queue.status')}
                    </th>
                    <th role="columnheader" scope="col" className={th}>
                      {t('school.queue.action')}
                    </th>
                  </tr>
                </thead>
                <tbody role="rowgroup" className={stacked.body}>
                  {rows.map((i) => {
                    const late = isOverdue(i);
                    const open = i.state === 'requested' || i.state === 'exception';
                    return (
                      <tr
                        role="row"
                        key={i.id}
                        className={cn(
                          'border-b border-line',
                          stacked.row,
                          (late || i.state === 'exception') && 'bg-danger-bg/25',
                        )}
                      >
                        {selectable && (
                          <td role="cell" className="p-3 max-md:absolute max-md:end-0 max-md:top-0">
                            {i.state === 'requested' && (
                              <input
                                type="checkbox"
                                className="block size-4 accent-primary"
                                aria-label={t('school.queue.selectName', { name: nameOf(i) })}
                                checked={selected.has(i.id)}
                                onChange={(e) => toggle(i.id, e.target.checked)}
                              />
                            )}
                          </td>
                        )}
                        <td role="cell" className={cn('p-3', stacked.title)}>
                          <button
                            type="button"
                            onClick={() => setOpenId(i.id)}
                            className="block text-start font-bold hover:underline"
                          >
                            <bdi>{nameOf(i)}</bdi>
                          </button>
                          {/* Smaller screens have no class column. */}
                          <span className="block text-xs text-text-muted xl:hidden">
                            <bdi>{classOf(i)}</bdi>
                          </span>
                          {i.note && (
                            <span className="block text-xs font-semibold text-warning-fg">
                              <bdi>{i.note}</bdi>
                            </span>
                          )}
                        </td>
                        <td role="cell" className="whitespace-nowrap p-3 max-xl:hidden">
                          <bdi>{classOf(i)}</bdi>
                        </td>
                        <td
                          role="cell"
                          data-label={t('school.queue.pickedUpBy')}
                          className={cn('p-3', stacked.cell)}
                        >
                          <div className={stacked.value}>
                            <span className="block">
                              <bdi>{i.guardian.fullName}</bdi>
                            </span>
                            <span className="block text-xs font-medium text-text-muted">
                              {labels.relationship[i.guardian.relationship]}
                              {i.guardian.kind === 'additional' ? t('school.queue.additional') : ''}
                            </span>
                          </div>
                        </td>
                        {/* Tamil on a tablet: the waiting time says enough. */}
                        <td
                          role="cell"
                          data-label={t('school.queue.requested')}
                          className={cn(
                            'whitespace-nowrap p-3',
                            stacked.cell,
                            'md:max-lg:[&:lang(ta)]:hidden',
                          )}
                        >
                          {formatTime(i.requestedAt)}
                        </td>
                        <td
                          role="cell"
                          data-label={t('school.queue.waiting')}
                          className={cn('whitespace-nowrap p-3', stacked.cell)}
                        >
                          {open
                            ? t('school.queue.minutes', {
                                minutes: minutesSince(i.requestedAt, now),
                              })
                            : '—'}
                        </td>
                        {/* Long labels (Tamil) wrap here rather than push the buttons out of view. */}
                        <td
                          role="cell"
                          data-label={t('school.queue.status')}
                          className={cn(
                            'min-w-28 p-3 lg:min-w-32 xl:min-w-40 [&>span]:whitespace-normal!',
                            stacked.cell,
                          )}
                        >
                          {statusBadge(i)}
                        </td>
                        <td
                          role="cell"
                          className="p-3 max-md:block max-md:px-0 max-md:pt-2 max-md:pb-0"
                        >
                          <div className="flex gap-1 [&:lang(ta)]:min-w-32 [&:lang(ta)]:flex-wrap">
                            {actionsFor(i)}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </section>
        <aside aria-labelledby="alerts-title" className="flex flex-[1_1_250px] flex-col gap-3">
          <h2 id="alerts-title" className="text-lg font-extrabold">
            {t('school.queue.alerts')}
          </h2>
          <ul className="flex flex-col gap-3">
            {exceptionsAll.map((i) => (
              <AlertCard
                key={i.id}
                tone="danger"
                title={t('school.queue.notConfirmedTitle', { name: nameOf(i), class: classOf(i) })}
                action={{
                  label: t('school.queue.openDetails'),
                  ariaLabel: t('school.queue.openDetailsFor', { name: nameOf(i) }),
                  onClick: () => setOpenId(i.id),
                }}
              >
                {t('school.queue.theGuardianDidNot')}
              </AlertCard>
            ))}
            {overdueAll.map((i) => (
              <AlertCard
                key={i.id}
                tone="danger"
                title={t('school.queue.lateTitle', { name: nameOf(i), class: classOf(i) })}
                action={{
                  label: t('school.queue.openDetails'),
                  ariaLabel: t('school.queue.openDetailsFor', { name: nameOf(i) }),
                  onClick: () => setOpenId(i.id),
                }}
              >
                {t('school.queue.waitingMin', { minutes: minutesSince(i.requestedAt, now) })}
              </AlertCard>
            ))}
            {reminded.length > 0 && (
              <AlertCard
                tone="warning"
                title={t('school.queue.reminded', { count: reminded.length })}
              >
                {t('school.queue.sentOutButNot')}
              </AlertCard>
            )}
            {exceptionsAll.length + overdueAll.length + reminded.length === 0 && (
              <AlertCard tone="brand" title={t('school.queue.noAlerts')}>
                {t('school.queue.nothingNeedsAttentionRight')}
              </AlertCard>
            )}
          </ul>
        </aside>
      </div>
      <CancelDialog tenantId={tenantId} item={cancelling} onClose={() => setCancelling(null)} />
      <ResolveDialog tenantId={tenantId} item={resolving} onClose={() => setResolving(null)} />
      <RequestDetailDialog tenantId={tenantId} requestId={openId} onClose={() => setOpenId(null)} />
    </div>
  );
}
