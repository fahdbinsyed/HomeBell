'use client';
import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { cooldownOverrideReasonValues, type CooldownOverrideReason } from '@homebell/contracts';
import {
  formatDate,
  formatDateTime,
  formatPhone,
  formatRelative,
  labels,
  t,
  toAsciiDigits,
} from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  Dialog,
  ErrorState,
  Field,
  Input,
  LoadingState,
  Panel,
  Select,
  StateBadge,
  Textarea,
  useLink,
  useToast,
} from '@homebell/ui-web';
import { messageFor, useApi, useIdempotencyKey } from '@homebell/web-core';
import { SignInCodes } from '@/components/sign-in-codes';
import { useSignInMethod } from '@/lib/sign-in-codes';
import { schoolKey, useSchool } from '@/lib/school';

type StateAction = 'block' | 'unblock' | 'deactivate' | 'reactivate';
/** Text is `school.guardianDetail.actions.<action>` (verb, title, body). */
const ACTION_TONE: Record<StateAction, 'danger' | 'primary'> = {
  block: 'danger',
  unblock: 'primary',
  deactivate: 'danger',
  reactivate: 'primary',
};

/** A guardian's details and actions: side panel on the list, and the body of the guardian's own page. */
export function GuardianDetail({ guardianId }: { guardianId: string }) {
  const { tenantId, can, canWrite, has } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const Link = useLink();
  const idem = useIdempotencyKey();
  const method = useSignInMethod();
  const schoolCodes = method === 'school_code';
  const key = schoolKey(tenantId, 'guardian', guardianId);
  const g = useQuery({
    queryKey: key,
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/guardians/{guardianId}', {
          params: { path: { tenantId, guardianId } },
        }),
      ),
  });
  const devices = useQuery({
    queryKey: [...key, 'devices'],
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/guardians/{guardianId}/devices', {
          params: { path: { tenantId, guardianId } },
        }),
      ),
  });
  const refresh = () => {
    void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'overview') });
    void qc.invalidateQueries({ queryKey: key });
    void qc.invalidateQueries({ queryKey: schoolKey(tenantId, 'guardians') });
  };
  const [action, setAction] = useState<StateAction | null>(null);
  const [reason, setReason] = useState('');
  const [overrideOpen, setOverrideOpen] = useState(false);
  const [overrideReason, setOverrideReason] = useState<CooldownOverrideReason>('lost_device');
  const [overrideNote, setOverrideNote] = useState('');
  const [seatOpen, setSeatOpen] = useState(false);
  const [seatCount, setSeatCount] = useState('1');
  const [seatNote, setSeatNote] = useState('');
  const [editOpen, setEditOpen] = useState(false);
  const [name, setName] = useState('');
  const [phone, setPhone] = useState('');

  const change = useMutation({
    mutationFn: () => {
      const opts = { params: { path: { tenantId, guardianId } }, body: { reason: reason.trim() } };
      switch (action!) {
        case 'block':
          return unwrap(client.POST('/v1/t/{tenantId}/guardians/{guardianId}/block', opts));
        case 'unblock':
          return unwrap(client.POST('/v1/t/{tenantId}/guardians/{guardianId}/unblock', opts));
        case 'deactivate':
          return unwrap(client.POST('/v1/t/{tenantId}/guardians/{guardianId}/deactivate', opts));
        case 'reactivate':
          return unwrap(client.POST('/v1/t/{tenantId}/guardians/{guardianId}/reactivate', opts));
      }
    },
    onSuccess: (r) => {
      toast(
        t('school.guardianDetail.nowState', {
          name: r.fullName,
          state: labels.guardianState[r.state].toLowerCase(),
        }),
      );
      setAction(null);
      setReason('');
      refresh();
    },
  });
  const override = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/guardians/{guardianId}/cooldown-overrides', {
          params: { path: { tenantId, guardianId } },
          body: { reasonCode: overrideReason, note: overrideNote.trim() },
        }),
      ),
    onSuccess: () => {
      toast(t('school.guardianDetail.earlyTransferAllowedOnce'));
      setOverrideOpen(false);
      setOverrideNote('');
      void qc.invalidateQueries({ queryKey: [...key, 'devices'] });
    },
  });
  const grant = useMutation({
    mutationFn: () =>
      unwrap(
        client.POST('/v1/t/{tenantId}/license-seats/grants', {
          params: { path: { tenantId }, header: { 'Idempotency-Key': idem.key() } },
          body: { primaryGuardianId: guardianId, count: Number(seatCount), note: seatNote.trim() },
        }),
      ),
    onSuccess: (r) => {
      idem.next();
      toast(t('school.guardianDetail.seatsGranted', { count: r.items.length }));
      setSeatOpen(false);
      setSeatNote('');
    },
  });
  const edit = useMutation({
    mutationFn: () =>
      unwrap(
        client.PATCH('/v1/t/{tenantId}/guardians/{guardianId}', {
          params: { path: { tenantId, guardianId } },
          body: {
            fullName: name.trim() || undefined,
            phone: phone && phone !== g.data?.phone ? phone.replace(/[\s()-]/g, '') : undefined,
          },
        }),
      ),
    onSuccess: () => {
      toast(t('school.guardianDetail.guardianUpdated'));
      setEditOpen(false);
      refresh();
    },
  });
  const welcome = useMutation({
    mutationFn: () =>
      client.POST('/v1/t/{tenantId}/guardians/{guardianId}/send-welcome', {
        params: { path: { tenantId, guardianId } },
      }),
    onSuccess: () => toast(t('school.guardianDetail.welcomeSmsQueued')),
  });

  if (g.isPending) return <LoadingState rows={6} />;
  if (g.error) return <ErrorState message={messageFor(g.error)} onRetry={() => g.refetch()} />;
  const x = g.data;
  const writable = canWrite && can('school.guardians.write');
  const blockable = canWrite && can('school.guardians.block');
  const actions: StateAction[] =
    x.state === 'blocked'
      ? ['unblock', 'deactivate']
      : x.state === 'deactivated'
        ? ['reactivate']
        : x.state === 'revoked'
          ? []
          : ['block', 'deactivate'];
  const d = devices.data;
  const earlyTransfer =
    blockable && can('school.devices.override') && (d?.remainingSchoolOverridesThisTerm ?? 0) > 0
      ? () => setOverrideOpen(true)
      : undefined;

  const relations = [...new Set(x.students.map((s) => labels.relationship[s.relationship]))];
  const history = [
    ...(d?.transfers ?? []).map((tr) => ({
      id: tr.id,
      at: tr.at,
      text: t('school.guardianDetail.moved', {
        from: tr.fromDevice?.model ?? t('school.guardianDetail.noPhone'),
        to: tr.toDevice.model,
      }),
      suspicious: tr.suspicious,
      override: tr.viaOverride,
    })),
    ...(x.activatedAt
      ? [
          {
            id: 'activated',
            at: x.activatedAt,
            text: t('school.guardianDetail.firstActivation'),
            suspicious: false,
            override: false,
          },
        ]
      : []),
  ].sort((a, b) => b.at.localeCompare(a.at));

  return (
    <Panel
      title={x.fullName}
      extra={<StateBadge group="guardian" value={x.state} label={labels.guardianState[x.state]} />}
    >
      <p className="text-sm text-text-muted">
        {[
          ...relations,
          x.kind === 'primary'
            ? t('school.guardianDetail.primary')
            : t('school.guardianDetail.additional'),
          x.validity &&
            (x.validity.validUntil
              ? t('school.guardianDetail.validUntil', {
                  mode: labels.validityMode[x.validity.mode],
                  date: formatDate(x.validity.validUntil),
                })
              : labels.validityMode[x.validity.mode]),
        ]
          .filter(Boolean)
          .join(' · ')}
      </p>
      <p className="text-sm font-bold" dir="ltr">
        {x.phone ? formatPhone(x.phone) : x.maskedPhone}
      </p>
      {x.stateReason && <p className="text-xs text-text-muted">Reason: {x.stateReason}</p>}
      {x.invitedBy && <p className="text-xs text-text-muted">Invited by {x.invitedBy.fullName}</p>}
      <ul className="flex flex-col gap-1">
        {x.students.map((s) => (
          <li key={s.studentId} className="text-sm">
            <Link href={`/t/${tenantId}/students/${s.studentId}`} className="hover:underline">
              {s.fullName}
            </Link>{' '}
            · {s.className} · {labels.relationship[s.relationship]}{' '}
            {s.isPrimary && <Badge tone="brand">{t('school.guardianDetail.primary')}</Badge>}
          </li>
        ))}
      </ul>
      <div className="flex flex-wrap gap-2">
        {blockable &&
          actions.map((a) => (
            <Button
              key={a}
              variant={a === 'block' ? 'danger' : 'secondary'}
              onClick={() => setAction(a)}
            >
              {t(`school.guardianDetail.actions.${a}.verb`)}
            </Button>
          ))}
        {blockable && can('school.devices.override') && (
          <Button variant="secondary" disabled={!earlyTransfer} onClick={earlyTransfer}>
            {t('school.guardianDetail.allowEarlyTransfer')}
          </Button>
        )}
        {writable && (
          <Button
            variant="secondary"
            onClick={() => {
              setName(x.fullName);
              setPhone(x.phone ?? '');
              setEditOpen(true);
            }}
          >
            {t('school.guardianDetail.edit')}
          </Button>
        )}
        {writable && method === 'otp' && x.state === 'pending_activation' && (
          <Button variant="secondary" loading={welcome.isPending} onClick={() => welcome.mutate()}>
            {t('school.guardianDetail.sendWelcomeSms')}
          </Button>
        )}
        {x.kind === 'primary' && has('guardians.school_granted_seats') && writable && (
          <Button variant="secondary" onClick={() => setSeatOpen(true)}>
            {t('school.guardianDetail.grantSeats')}
          </Button>
        )}
      </div>
      {schoolCodes && can('school.guardians.sign_in_codes') && (
        <SignInCodes
          guardian={x}
          onChanged={refresh}
          onEarlyTransfer={earlyTransfer}
          earlyAllowed={
            !!d?.overrides.some((o) => !o.usedAt && Date.parse(o.expiresAt) > Date.now())
          }
        />
      )}
      {devices.error ? (
        <p className="text-xs text-danger-fg">{messageFor(devices.error)}</p>
      ) : !d ? (
        <LoadingState rows={2} />
      ) : (
        <p className="text-xs text-text-muted">
          {d.activeDevice
            ? t('school.guardianDetail.deviceSince', {
                model: d.activeDevice.model,
                platform: d.activeDevice.platform === 'ios' ? 'iPhone' : 'Android',
                date: formatDate(d.activeDevice.activatedAt),
              })
            : t('school.guardianDetail.noActivePhone')}{' '}
          ·{' '}
          {d.nextTransferAllowedAt
            ? t('school.guardianDetail.nextChangeFrom', {
                date: formatDateTime(d.nextTransferAllowedAt),
              })
            : t('school.guardianDetail.nextChangeNow')}{' '}
          {t('school.guardianDetail.transfersLeft', {
            count: d.remainingSchoolOverridesThisTerm ?? 0,
          })}
        </p>
      )}
      <p className="text-xs text-text-muted">
        {x.activatedAt
          ? t('school.guardianDetail.lastActive', { when: formatRelative(x.lastActiveAt) })
          : t(
              method === 'otp'
                ? 'school.guardianDetail.activateOtp'
                : schoolCodes && x.kind === 'primary'
                  ? 'school.guardianDetail.activateCode'
                  : 'school.guardianDetail.notActivated',
            )}
      </p>
      {history.length > 0 && (
        <div>
          <h3 className="pb-1 text-sm font-bold">
            {t('school.guardianDetail.deviceAndAccessHistory')}
          </h3>
          <ul>
            {history.map((h) => (
              <li
                key={h.id}
                className="grid grid-cols-[90px_1fr] gap-3 border-b border-line py-2 text-[13px]"
              >
                <span className="text-text-muted">{formatDate(h.at)}</span>
                <span className="flex flex-wrap items-center gap-1">
                  {h.text}
                  {h.suspicious && (
                    <Badge tone="danger">{t('school.guardianDetail.suspicious')}</Badge>
                  )}
                  {h.override && (
                    <Badge tone="warning">{t('school.guardianDetail.earlyTransfer')}</Badge>
                  )}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}

      <Dialog
        open={!!action}
        onClose={() => setAction(null)}
        title={
          action
            ? t('school.guardianDetail.actionTitle', {
                action: t(`school.guardianDetail.actions.${action}.title`),
                name: x.fullName,
              })
            : ''
        }
        description={action ? t(`school.guardianDetail.actions.${action}.body`) : undefined}
        footer={
          <>
            <Button variant="secondary" onClick={() => setAction(null)}>
              {t('school.guardianDetail.cancel')}
            </Button>
            <Button
              variant={action && ACTION_TONE[action] === 'danger' ? 'danger' : 'primary'}
              loading={change.isPending}
              disabled={reason.trim().length < 3}
              onClick={() => change.mutate()}
            >
              {action ? t(`school.guardianDetail.actions.${action}.verb`) : ''}
            </Button>
          </>
        }
      >
        {change.error && (
          <div className="mb-3">
            <Banner tone="danger">{messageFor(change.error)}</Banner>
          </div>
        )}
        <Field
          label={t('school.guardianDetail.reason')}
          required
          hint={t('school.guardianDetail.recordedInTheAudit')}
        >
          {(p) => <Textarea {...p} value={reason} onChange={(e) => setReason(e.target.value)} />}
        </Field>
      </Dialog>
      <Dialog
        open={overrideOpen}
        onClose={() => setOverrideOpen(false)}
        title={t('school.guardianDetail.allowEarlyTransfer')}
        description={t(
          schoolCodes ? 'school.guardianDetail.overrideCode' : 'school.guardianDetail.overrideSms',
        )}
        footer={
          <>
            <Button variant="secondary" onClick={() => setOverrideOpen(false)}>
              {t('school.guardianDetail.cancel')}
            </Button>
            <Button
              loading={override.isPending}
              disabled={!overrideNote.trim()}
              onClick={() => override.mutate()}
            >
              {t('school.guardianDetail.allowOnce')}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          {override.error && <Banner tone="danger">{messageFor(override.error)}</Banner>}
          <Field label={t('school.guardianDetail.reason')}>
            {(p) => (
              <Select
                {...p}
                value={overrideReason}
                onChange={(e) => setOverrideReason(e.target.value as CooldownOverrideReason)}
                options={cooldownOverrideReasonValues.map((r) => ({
                  value: r,
                  label: labels.cooldownReason[r],
                }))}
              />
            )}
          </Field>
          <Field label={t('school.guardianDetail.howDidYouVerify')} required>
            {(p) => (
              <Textarea
                {...p}
                value={overrideNote}
                onChange={(e) => setOverrideNote(e.target.value)}
                placeholder={t('school.guardianDetail.eGParentCame')}
              />
            )}
          </Field>
        </div>
      </Dialog>
      <Dialog
        open={seatOpen}
        onClose={() => setSeatOpen(false)}
        title={t('school.guardianDetail.grantAdditionalGuardianSeats')}
        footer={
          <>
            <Button variant="secondary" onClick={() => setSeatOpen(false)}>
              {t('school.guardianDetail.cancel')}
            </Button>
            <Button
              loading={grant.isPending}
              disabled={!seatNote.trim()}
              onClick={() => grant.mutate()}
            >
              {t('school.guardianDetail.grant')}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          {grant.error && <Banner tone="danger">{messageFor(grant.error)}</Banner>}
          <Field label={t('school.guardianDetail.seats')}>
            {(p) => (
              <Select
                {...p}
                value={seatCount}
                onChange={(e) => setSeatCount(e.target.value)}
                options={['1', '2', '3', '4', '5'].map((n) => ({ value: n, label: n }))}
              />
            )}
          </Field>
          <Field label={t('school.guardianDetail.note')} required>
            {(p) => (
              <Textarea
                {...p}
                value={seatNote}
                onChange={(e) => setSeatNote(e.target.value)}
                placeholder={t('school.guardianDetail.eGPaidBy')}
              />
            )}
          </Field>
        </div>
      </Dialog>
      <Dialog
        open={editOpen}
        onClose={() => setEditOpen(false)}
        title={t('school.guardianDetail.editGuardian')}
        description={
          !schoolCodes
            ? t('school.guardianDetail.phoneAudited')
            : x.kind === 'primary'
              ? t('school.guardianDetail.changingThePhoneNumber')
              : t('school.guardianDetail.theNumberOfAn')
        }
        footer={
          <>
            <Button variant="secondary" onClick={() => setEditOpen(false)}>
              {t('school.guardianDetail.cancel')}
            </Button>
            <Button loading={edit.isPending} onClick={() => edit.mutate()}>
              {t('school.guardianDetail.save')}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-4">
          {edit.error && <Banner tone="danger">{messageFor(edit.error)}</Banner>}
          <Field label={t('school.guardianDetail.fullName')}>
            {(p) => <Input {...p} value={name} onChange={(e) => setName(e.target.value)} />}
          </Field>
          <Field label={t('school.guardianDetail.mobileNumber')}>
            {(p) => (
              <Input
                {...p}
                type="tel"
                value={phone}
                disabled={schoolCodes && x.kind === 'additional'}
                onChange={(e) => setPhone(toAsciiDigits(e.target.value))}
              />
            )}
          </Field>
        </div>
      </Dialog>
    </Panel>
  );
}
