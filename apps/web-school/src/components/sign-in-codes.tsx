'use client';
import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import type { Guardian, SignInCodeCreated, SignInCodeKind } from '@homebell/contracts';
import { formatDateTime, labels, pickLanguage, t } from '@homebell/copy';
import {
  Badge,
  Banner,
  Button,
  ConfirmDialog,
  Dialog,
  LoadingState,
  useToast,
} from '@homebell/ui-web';
import { ApiError, messageFor, useApi } from '@homebell/web-core';
import { PrintLetters, qrImage, type Letter } from '@/components/sign-in-letters';
import { canGetCode, spellCode, spellNumber, timeLeft } from '@/lib/sign-in-codes';
import { schoolLanguages } from '@/lib/language';
import { schoolKey, useSchool } from '@/lib/school';

const SHOWN = 5;

/** Sign-in codes of one guardian, and a phone waiting for approval (ADR-0021). School admins only. */
export function SignInCodes({
  guardian: g,
  onChanged,
  onEarlyTransfer,
  earlyAllowed,
}: {
  guardian: Guardian;
  onChanged: () => void;
  /** Opens the early-transfer dialog; undefined when not allowed or none are left. */
  onEarlyTransfer?: () => void;
  /** An early transfer is already allowed and not used. */
  earlyAllowed: boolean;
}) {
  const { tenantId, canWrite } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const path = { tenantId, guardianId: g.id };
  const key = schoolKey(tenantId, 'guardian', g.id, 'sign-in-codes');
  // The secret lives only here, and only while the dialog is open.
  const [created, setCreated] = useState<SignInCodeCreated | null>(null);
  const [replace, setReplace] = useState<SignInCodeKind | null>(null);
  const [revokeId, setRevokeId] = useState<string | null>(null);
  const [decision, setDecision] = useState<'approve' | 'refuse' | null>(null);
  const waits = g.kind === 'additional' && g.state === 'pending_activation';
  const list = useQuery({
    queryKey: key,
    queryFn: () =>
      unwrap(
        client.GET('/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes', { params: { path } }),
      ),
    refetchInterval: created ? 4_000 : waits ? 15_000 : false,
  });
  const reload = () => qc.invalidateQueries({ queryKey: key });

  const issue = useMutation({
    // Kept out of the mutation's own data, which would outlive the dialog.
    mutationFn: async (kind: SignInCodeKind) => {
      setCreated(
        await unwrap(
          client.POST('/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes', {
            params: { path },
            body: { kind },
          }),
        ),
      );
    },
    onSettled: () => {
      setReplace(null);
      void reload();
    },
  });
  const revoke = useMutation({
    mutationFn: async (codeId: string) => {
      await unwrap(
        client.POST('/v1/t/{tenantId}/guardians/{guardianId}/sign-in-codes/{codeId}/revoke', {
          params: { path: { ...path, codeId } },
        }),
      );
    },
    onSuccess: () => toast(t('school.codes.codeStopped')),
    onError: (e) => toast(messageFor(e), 'danger'),
    onSettled: () => {
      setRevokeId(null);
      void reload();
    },
  });
  const decide = useMutation({
    mutationFn: async (x: { claimId: string; decision: 'approve' | 'refuse' }) => {
      const r = await client.POST('/v1/t/{tenantId}/guardians/{guardianId}/phone-approval', {
        params: { path },
        body: x,
      });
      if (!r.response.ok) throw new ApiError(r.response.status, r.error ?? null);
    },
    onSuccess: (_r, x) => {
      toast(
        x.decision === 'approve' ? t('school.codes.phoneApproved') : t('school.codes.phoneRefused'),
      );
      onChanged();
    },
    onSettled: () => {
      setDecision(null);
      void reload();
    },
  });

  const items = list.data?.items ?? [];
  const claim = list.data?.claim ?? null;
  const current = created && items.find((c) => c.id === created.signInCode.id);
  const usedNow = current?.state === 'used';
  useEffect(() => {
    if (usedNow) onChanged();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, when the code becomes used
  }, [usedNow]);

  const open = items.some((c) => c.state === 'open');
  const start = (kind: SignInCodeKind) => (open ? setReplace(kind) : issue.mutate(kind));
  const issuable = canWrite && canGetCode(g);

  return (
    <section
      aria-label={t('school.codes.signIn')}
      className="flex flex-col gap-2 border-t border-line pt-3"
    >
      <h3 className="text-sm font-bold">{t('school.codes.signIn')}</h3>
      {claim && (
        <Banner tone="warning" title={t('school.codes.aPhoneIsWaiting')}>
          <p>
            {t('school.codes.claimText', {
              model: claim.model,
              platform: claim.platform === 'ios' ? 'iPhone' : 'Android',
              name: g.fullName,
              date: formatDateTime(claim.claimedAt),
            })}{' '}
            {g.invitedBy && t('school.codes.claimApprover', { name: g.invitedBy.fullName })}{' '}
            {t('school.codes.claimCheck')}
          </p>
          {canWrite && (
            <div className="mt-2 flex gap-2">
              <Button size="sm" onClick={() => setDecision('approve')}>
                {t('school.codes.approvePhone')}
              </Button>
              <Button size="sm" variant="secondary" onClick={() => setDecision('refuse')}>
                {t('school.codes.refuse')}
              </Button>
            </div>
          )}
        </Banner>
      )}
      {decide.error && (
        <Banner tone="danger">
          {decide.error instanceof ApiError && decide.error.code === 'INVITATION_ACCOUNT_EXISTS'
            ? t('school.codes.accountExists')
            : messageFor(decide.error)}
        </Banner>
      )}
      {issuable ? (
        <>
          <p className="text-xs text-text-muted">
            {t('school.codes.checkWho', { name: g.fullName })}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button
              loading={issue.isPending && issue.variables === 'desk'}
              disabled={issue.isPending || !list.data}
              onClick={() => start('desk')}
            >
              {t('school.codes.showSignInCode')}
            </Button>
            <Button
              variant="secondary"
              loading={issue.isPending && issue.variables === 'link'}
              disabled={issue.isPending || !list.data}
              onClick={() => start('link')}
            >
              {t('school.codes.linkOrLetter')}
            </Button>
          </div>
        </>
      ) : waits && !claim ? (
        <p className="text-xs text-text-muted">
          {t('school.codes.waitsInvite', {
            name: g.invitedBy?.fullName ?? t('school.codes.thePrimary'),
          })}
        </p>
      ) : null}
      {issue.error && <Banner tone="danger">{messageFor(issue.error)}</Banner>}
      {list.isPending ? (
        <LoadingState rows={1} />
      ) : list.error && !list.data ? (
        <p className="text-xs text-danger-fg">{messageFor(list.error)}</p>
      ) : (
        <ul>
          {items.slice(0, SHOWN).map((c) => (
            <li
              key={c.id}
              className="flex items-start justify-between gap-3 border-b border-line py-2 text-[13px]"
            >
              <span>
                <span className="flex flex-wrap items-center gap-1">
                  {labels.signInCodeKind[c.kind]}
                  <Badge
                    tone={
                      c.state === 'open' ? 'success' : c.state === 'locked' ? 'danger' : 'neutral'
                    }
                  >
                    {labels.signInCodeState[c.state]}
                  </Badge>
                </span>
                <span className="block text-xs text-text-muted">
                  {c.state === 'used'
                    ? t('school.codes.usedOn', {
                        model: c.usedOnModel ?? t('school.codes.aPhone'),
                        date: formatDateTime(c.usedAt),
                      })
                    : c.state === 'open'
                      ? t('school.codes.worksUntil', { date: formatDateTime(c.expiresAt) })
                      : t('school.codes.made', { date: formatDateTime(c.createdAt) })}
                  {c.createdBy && t('school.codes.by', { name: c.createdBy })}
                </span>
              </span>
              {c.state === 'open' && canWrite && (
                <Button
                  size="sm"
                  variant="ghost"
                  className="shrink-0 whitespace-nowrap"
                  onClick={() => setRevokeId(c.id)}
                >
                  {t('school.codes.stopCode')}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {items.some((c) => c.state === 'used') && (
        <p className="text-xs text-text-muted">{t('school.codes.ifTheWrongPerson')}</p>
      )}

      <ConfirmDialog
        open={!!replace}
        onClose={() => setReplace(null)}
        onConfirm={() => issue.mutate(replace!)}
        loading={issue.isPending}
        title={t('school.codes.makeANewCode')}
        description={t('school.codes.theEarlierCodeOr')}
        confirmLabel={t('school.codes.makeNewCode')}
      />
      <ConfirmDialog
        open={!!revokeId}
        onClose={() => setRevokeId(null)}
        onConfirm={() => revoke.mutate(revokeId!)}
        loading={revoke.isPending}
        tone="danger"
        title={t('school.codes.stopThisCode')}
        description={t('school.codes.itCanNoLonger')}
        confirmLabel={t('school.codes.stopCode')}
      />
      <ConfirmDialog
        open={!!decision && !!claim}
        onClose={() => setDecision(null)}
        onConfirm={() => decide.mutate({ claimId: claim!.claimId, decision: decision! })}
        loading={decide.isPending}
        tone={decision === 'refuse' ? 'danger' : 'primary'}
        title={
          decision === 'refuse'
            ? t('school.codes.refuseThisPhone')
            : t('school.codes.approveThisPhone')
        }
        description={
          decision === 'refuse'
            ? t('school.codes.refuseText', { name: g.fullName })
            : t('school.codes.approveText', {
                model: claim?.model ?? t('school.codes.thePhone'),
                name: g.fullName,
              })
        }
        confirmLabel={decision === 'refuse' ? t('school.codes.refuse') : t('school.codes.approve')}
      />
      {created && (
        <CodeDialog
          key={created.signInCode.id}
          created={created}
          state={current?.state ?? 'open'}
          usedOn={current?.usedOnModel ?? null}
          guardian={g}
          onClose={() => setCreated(null)}
          onEarlyTransfer={onEarlyTransfer}
          earlyAllowed={earlyAllowed}
        />
      )}
    </section>
  );
}

/** Shows a new code. It cannot be shown again: the server keeps only a hash. */
function CodeDialog({
  created,
  state,
  usedOn,
  guardian: g,
  onClose,
  onEarlyTransfer,
  earlyAllowed,
}: {
  created: SignInCodeCreated;
  state: 'open' | 'used' | 'expired' | 'revoked' | 'locked';
  usedOn: string | null;
  guardian: Guardian;
  onClose: () => void;
  onEarlyTransfer?: () => void;
  /** An early transfer is already allowed and not used. */
  earlyAllowed: boolean;
}) {
  const { membership } = useSchool();
  const { signInCode: code } = created;
  const desk = code.kind === 'desk';
  const [image, setImage] = useState<string | null>(null);
  // Shown on the button: a toast is hidden behind the dialog.
  const [copy, setCopy] = useState(() => t('school.codes.copyLink'));
  const [noImage, setNoImage] = useState(false);
  const [letters, setLetters] = useState<Letter[] | null>(null);
  const [request, setRequest] = useState(0);
  const [printing, setPrinting] = useState(false);
  // Counted from when it arrived, so a wrong clock on this computer does not matter.
  const [endsAt] = useState(
    () => Date.now() + Date.parse(code.expiresAt) - Date.parse(code.createdAt),
  );
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    let cancelled = false;
    qrImage(created.url)
      .then((x) => !cancelled && setImage(x))
      .catch(() => !cancelled && setNoImage(true));
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => {
      cancelled = true;
      clearInterval(timer);
    };
  }, [created.url]);
  const shown = state === 'open' && now >= endsAt ? 'expired' : state;
  // Sentences with a bold part in the middle, split around it so word order follows the language.
  const ask = t('school.codes.askScan', { name: g.fullName }).split('{button}');
  const send = t('school.codes.sendLink', { name: g.fullName }).split('{date}');
  return (
    <Dialog
      open
      onClose={onClose}
      size="lg"
      title={t('school.codes.dialogTitle', {
        kind: desk ? t('school.codes.signInCode') : t('school.codes.signInLink'),
        name: g.fullName,
      })}
      footer={
        <>
          {!desk && shown === 'open' && (
            <>
              <Button
                variant="secondary"
                onClick={() =>
                  navigator.clipboard.writeText(created.url).then(
                    () => setCopy(t('school.codes.copied')),
                    () => setCopy(t('school.codes.copyFailed')),
                  )
                }
              >
                {copy}
              </Button>
              <Button
                variant="secondary"
                loading={printing}
                onClick={() => {
                  setLetters((x) => x ?? [{ guardianId: g.id, fullName: g.fullName, created }]);
                  setPrinting(true);
                  setRequest((n) => n + 1);
                }}
              >
                {t('school.codes.printLetter')}
              </Button>
            </>
          )}
          <Button onClick={onClose}>{t('school.codes.close')}</Button>
        </>
      }
    >
      {shown === 'used' ? (
        <Banner tone="success" title={t('school.codes.codeUsed')}>
          {t('school.codes.usedBanner', { model: usedOn ?? t('school.codes.aPhone') })}
        </Banner>
      ) : shown !== 'open' ? (
        <Banner tone="warning" title={labels.signInCodeState[shown]}>
          {shown === 'locked'
            ? t('school.codes.thereWereTooMany')
            : t('school.codes.thisCodeNoLonger')}
        </Banner>
      ) : (
        <div className="flex flex-col gap-3">
          {desk ? (
            <>
              <p className="text-base">
                {ask[0]}
                <strong>{t('school.codes.confirm')}</strong>
                {ask[1]}
              </p>
              <div className="grid items-center gap-5 md:grid-cols-2">
                {image && (
                  // eslint-disable-next-line @next/next/no-img-element
                  <img
                    src={image}
                    alt={t('school.codes.qrAlt')}
                    width={240}
                    height={240}
                    className="mx-auto rounded-lg border border-border"
                  />
                )}
                {noImage && <Banner tone="warning">{t('school.codes.theQrCouldNot')}</Banner>}
                <div className="flex flex-col gap-3 text-center">
                  <p className="text-sm text-text-muted">
                    {t('school.codes.notWorkingInHomebell')}
                  </p>
                  <p
                    className="whitespace-nowrap font-mono text-4xl font-extrabold tracking-wider"
                    dir="ltr"
                  >
                    {spellNumber(created.number ?? '')}
                  </p>
                  <p className="text-sm">
                    {t('school.codes.worksFor', { time: timeLeft(endsAt - now) })}
                  </p>
                </div>
              </div>
            </>
          ) : (
            <>
              <p>
                {send[0]}
                <strong>{formatDateTime(code.expiresAt)}</strong>
                {send[1]}
              </p>
              <p className="text-center font-mono text-3xl font-extrabold tracking-wider" dir="ltr">
                {spellCode(created.code ?? '')}
              </p>
            </>
          )}
          {created.cooldownEndsAt &&
            (earlyAllowed ? (
              <Banner tone="success" title={t('school.codes.earlyTransferAllowed')}>
                {t('school.codes.theyCanUseThis')}
              </Banner>
            ) : (
              <Banner tone="warning" title={t('school.codes.isThisANew')}>
                <p>
                  {t('school.codes.theCodeWorksNow')}{' '}
                  {t('school.codes.waitUntil', { date: formatDateTime(created.cooldownEndsAt) })}
                </p>
                {onEarlyTransfer && (
                  <Button size="sm" variant="secondary" className="mt-2" onClick={onEarlyTransfer}>
                    {t('school.codes.allowEarlyTransfer')}
                  </Button>
                )}
              </Banner>
            ))}
          <p className="text-xs text-text-muted">{t('school.codes.thisIsShownOnce')}</p>
        </div>
      )}
      {letters && (
        <PrintLetters
          letters={letters}
          schoolName={membership.tenantName}
          lang={pickLanguage([membership.defaultLanguage], schoolLanguages(membership))}
          request={request}
          onPrinted={() => setPrinting(false)}
        />
      )}
    </Dialog>
  );
}
