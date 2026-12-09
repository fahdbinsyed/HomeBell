'use client';
import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { pickupResolutionValues, type PickupResolution, type QueueItem } from '@homebell/contracts';
import type { ConnectionState } from '@homebell/client-services';
import { formatDateTime, formatTime, labels, t } from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  Dialog,
  Field,
  LoadingState,
  Select,
  StateBadge,
  Textarea,
  useToast,
} from '@homebell/ui-web';
import { messageFor, queueKey, useApi, useIdempotencyKey } from '@homebell/web-core';

export const PickupBadge = ({ state }: { state: QueueItem['state'] }) => (
  <StateBadge group="pickup" value={state} label={labels.pickupState[state]} />
);

/** Re-render every 30 s so "waiting N min" stays current. */
export function useNow(intervalMs = 30_000) {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const h = setInterval(() => setNow(new Date()), intervalMs);
    return () => clearInterval(h);
  }, [intervalMs]);
  return now;
}

export function ConnectionPill({ state, detail }: { state: ConnectionState; detail?: string }) {
  const map = {
    connected: ['success', t('school.queueParts.live')],
    connecting: ['info', t('school.queueParts.connecting')],
    reconnecting: ['warning', t('school.queueParts.reconnecting')],
    disconnected: ['danger', t('school.queueParts.offline')],
    idle: ['neutral', '…'],
  } as const;
  const [tone, text] = map[state];
  return (
    <span role="status" aria-live="polite">
      <Badge tone={tone} className="gap-2 px-3 py-2 text-[13px]">
        <span
          className={`inline-block size-2 rounded-full ${state === 'connected' ? 'animate-pulse bg-success-fg' : 'bg-current'}`}
          aria-hidden
        />
        {text}
        {detail ? ` · ${detail}` : ''}
      </Badge>
    </span>
  );
}

export function useQueueActions(tenantId: string) {
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const idem = useIdempotencyKey();
  const after = () => {
    idem.next();
    void qc.invalidateQueries({ queryKey: queueKey(tenantId) });
    void qc.invalidateQueries({ queryKey: ['school', tenantId, 'overview'] });
  };
  const sendOut = useMutation({
    mutationFn: (id: string) =>
      unwrap(
        client.POST('/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out', {
          params: { path: { tenantId, requestId: id }, header: { 'Idempotency-Key': idem.key() } },
        }),
      ),
    onSuccess: (i) => {
      after();
      toast(t('school.queueParts.sentOut', { name: i.student.firstName }));
    },
    onError: (e) => toast(messageFor(e), 'danger'),
  });
  const bulk = useMutation({
    mutationFn: (ids: string[]) =>
      unwrap(
        client.POST('/v1/t/{tenantId}/pickup-requests/sent-out', {
          params: { path: { tenantId }, header: { 'Idempotency-Key': idem.key() } },
          body: { requestIds: ids },
        }),
      ),
    onSuccess: (r) => {
      after();
      toast(
        r.failed.length
          ? t('school.queueParts.bulkSentSkipped', {
              count: r.succeeded.length,
              skipped: r.failed.length,
            })
          : t('school.queueParts.bulkSent', { count: r.succeeded.length }),
        r.failed.length ? 'warning' : 'success',
      );
    },
    onError: (e) => toast(messageFor(e), 'danger'),
  });
  return { sendOut, bulk, refresh: after };
}

export function CancelDialog({
  tenantId,
  item,
  onClose,
}: {
  tenantId: string;
  item: QueueItem | null;
  onClose: () => void;
}) {
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const [reason, setReason] = useState('');
  const cancel = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/pickup-requests/{requestId}/cancel', {
          params: { path: { tenantId, requestId: item!.id } },
          body: { reason: reason.trim() },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: queueKey(tenantId) });
      toast(t('school.queueParts.requestCancelled'));
      setReason('');
      onClose();
    },
  });
  return (
    <Dialog
      open={!!item}
      onClose={onClose}
      title={t('school.queueParts.cancelTitle', { name: item?.student.firstName ?? '' })}
      description={t('school.queueParts.theGuardianIsNotified')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            {t('school.queueParts.keepRequest')}
          </Button>
          <Button
            variant="danger"
            loading={cancel.isPending}
            disabled={reason.trim().length < 3}
            onClick={() => cancel.mutate()}
          >
            {t('school.queueParts.cancelRequest')}
          </Button>
        </>
      }
    >
      {cancel.error && (
        <div className="mb-3">
          <Banner tone="danger">{messageFor(cancel.error)}</Banner>
        </div>
      )}
      <Field label={t('school.queueParts.reason')} required>
        {(p) => (
          <Textarea
            {...p}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            placeholder={t('school.queueParts.eGDuplicateRequest')}
          />
        )}
      </Field>
    </Dialog>
  );
}

export function ResolveDialog({
  tenantId,
  item,
  onClose,
}: {
  tenantId: string;
  item: QueueItem | null;
  onClose: () => void;
}) {
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const [resolution, setResolution] = useState<PickupResolution>('guardian_confirmed_offline');
  const [note, setNote] = useState('');
  const resolve = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/pickup-requests/{requestId}/resolve', {
          params: { path: { tenantId, requestId: item!.id } },
          body: { resolution, note: note.trim() },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: queueKey(tenantId) });
      toast(t('school.queueParts.followUpResolved'));
      setNote('');
      onClose();
    },
  });
  return (
    <Dialog
      open={!!item}
      onClose={onClose}
      title={t('school.queueParts.resolveTitle', { name: item?.student.firstName ?? '' })}
      description={t('school.queueParts.theGuardianDidntConfirm')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            {t('school.queueParts.cancel')}
          </Button>
          <Button
            loading={resolve.isPending}
            disabled={!note.trim()}
            onClick={() => resolve.mutate()}
          >
            {t('school.queueParts.resolve')}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        {resolve.error && <Banner tone="danger">{messageFor(resolve.error)}</Banner>}
        <Field label={t('school.queueParts.outcome')}>
          {(p) => (
            <Select
              {...p}
              value={resolution}
              onChange={(e) => setResolution(e.target.value as PickupResolution)}
              options={pickupResolutionValues.map((r) => ({
                value: r,
                label: labels.resolution[r],
              }))}
            />
          )}
        </Field>
        <Field label={t('school.queueParts.note')} required>
          {(p) => (
            <Textarea
              {...p}
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder={t('school.queueParts.eGCalledThe')}
            />
          )}
        </Field>
      </div>
    </Dialog>
  );
}

export function RequestDetailDialog({
  tenantId,
  requestId,
  onClose,
}: {
  tenantId: string;
  requestId: string | null;
  onClose: () => void;
}) {
  const { client } = useApi();
  const detail = useQuery({
    queryKey: ['school', tenantId, 'pickup', requestId],
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/pickup-requests/{requestId}', {
          params: { path: { tenantId, requestId: requestId! } },
        }),
      ),
    enabled: !!requestId,
  });
  const d = detail.data;
  return (
    <Dialog
      open={!!requestId}
      onClose={onClose}
      size="lg"
      title={
        d ? `${d.student.firstName} ${d.student.lastName}` : t('school.queueParts.pickupRequest')
      }
      footer={
        <Button variant="secondary" onClick={onClose}>
          {t('school.queueParts.close')}
        </Button>
      }
    >
      {!d ? (
        <LoadingState rows={3} />
      ) : (
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-center gap-2">
            <PickupBadge state={d.state} />
            <span className="text-sm text-text-muted">
              {t('school.queueParts.requestedBy', {
                date: formatDateTime(d.requestedAt),
                name: d.guardian.fullName,
              })}
            </span>
          </div>
          {d.acknowledgment && (
            <Banner tone="success">
              {t(
                d.acknowledgment.viaSentOut
                  ? 'school.queueParts.confirmedBy'
                  : 'school.queueParts.confirmedEarly',
                { name: d.acknowledgment.guardianName, time: formatTime(d.acknowledgment.at) },
              )}
            </Banner>
          )}
          <ol className="relative ms-2 border-s border-border ps-5">
            {d.history.map((h, i) => (
              <li key={i} className="mb-4">
                <span
                  className="absolute -start-1.5 mt-1.5 size-3 rounded-full bg-primary"
                  aria-hidden
                />
                <p className="text-sm font-medium">{labels.pickupState[h.toState]}</p>
                <p className="text-xs text-text-muted">
                  {formatDateTime(h.at)} ·{' '}
                  {h.actor && h.actorType !== 'system' ? (
                    <bdi>{h.actor.displayName}</bdi>
                  ) : (
                    labels.pickupActorType[h.actorType]
                  )}
                </p>
                {h.reason && <p className="mt-1 text-sm">{h.reason}</p>}
              </li>
            ))}
          </ol>
          <p className="text-xs text-text-muted">
            {t('school.queueParts.homebellRecordsRequestsAnd')}
          </p>
        </div>
      )}
    </Dialog>
  );
}
