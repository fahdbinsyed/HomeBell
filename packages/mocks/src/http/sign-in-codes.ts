/**
 * School sign-in codes, invitation claims and device moves (ADR-0021). Active only in scenarios with the
 * `schoolCodes` flag; otherwise every operation answers SIGN_IN_METHOD_DISABLED, as a deployment with OTP does.
 */
import type {
  DeviceInfo,
  InvitationClaimRequest,
  InvitationClaimTokenRequest,
  InvitationLookupRequest,
  IssueSignInCodeRequest,
  OtpVerifyResult,
  PhoneApprovalRequest,
  SignInCode,
  SignInCodeBatchRequest,
  SignInCodeCreated,
  SignInCodePreviewRequest,
  SignInCodeRedeemRequest,
} from '@homebell/contracts';
import { http } from 'msw';
import type { GuardianRecord, InvitationRecord, SignInCodeRecord } from '../db/types';
import { returnSeat } from '../dismissal';
import {
  additionalGuardian,
  guardianProfiles,
  invitationClaim,
  nextTransferAllowedAt,
} from '../mappers';
import { notificationText } from '../languages';
import { activateDelegate } from '../rules/delegates';
import { completeGuardianSignIn } from './auth';
import {
  actorOf,
  body,
  fail,
  handle,
  invalid,
  json,
  noContent,
  requireGuardian,
  requireStaff,
  type MockContext,
} from './context';

const MAX_WRONG = 5;
const MINUTES = { desk: 15, link: 72 * 60, move: 10 } as const;
const LINK = 'https://homebell.app/sign-in#';
const INVALID = () => fail('SIGN_IN_CODE_INVALID');

export const normalizeCode = (code: string) => code.toUpperCase().replace(/[^0-9A-Z]/g, '');

export function requireMethod(ctx: MockContext, method: 'otp' | 'school_code'): void {
  const current = ctx.scenario.flags?.schoolCodes ? 'school_code' : 'otp';
  if (current !== method) fail('SIGN_IN_METHOD_DISABLED');
}

export function signInCodeHandlers(ctx: MockContext) {
  const db = ctx.db;
  const T = '*/v1/t/:tenantId';
  const demo = () => !!ctx.scenario.flags?.demoCodes;
  const codes = (): SignInCodeRecord[] => (db.state.signInCodes ??= []);
  const stateOf = (c: SignInCodeRecord): SignInCode['state'] =>
    c.state === 'open' && c.expiresAt <= db.nowIso() ? 'expired' : c.state;
  const guardianOf = (tenantId: string, id: string): GuardianRecord =>
    db.state.guardians.find((g) => g.id === id && g.tenantId === tenantId) ?? fail('NOT_FOUND');
  const profilesOf = (userId: string) => db.state.guardians.filter((g) => g.userId === userId);
  const deviceIdOf = (request: Request) =>
    request.headers.get('X-Device-Id') ?? fail('DEVICE_ID_REQUIRED');

  const dto = (c: SignInCodeRecord): SignInCode => ({
    id: c.id,
    kind: c.kind === 'move' ? 'desk' : c.kind,
    state: stateOf(c),
    createdAt: c.createdAt,
    createdBy: c.createdBy,
    expiresAt: c.expiresAt,
    usedAt: c.usedAt,
    usedOnModel: c.usedOnModel,
  });

  /** A code may be issued for a primary guardian, or an additional guardian who was already approved. */
  const issuable = (g: GuardianRecord) =>
    g.state === 'active' || (g.state === 'pending_activation' && g.kind === 'primary');

  const create = (
    g: GuardianRecord | null,
    userId: string,
    kind: SignInCodeRecord['kind'],
    createdBy: string,
  ): SignInCodeRecord => {
    for (const c of codes()) {
      const same =
        kind === 'move' ? c.kind === 'move' && c.userId === userId : c.guardianId === g?.id;
      if (same && c.state === 'open') c.state = 'revoked';
    }
    const c: SignInCodeRecord = {
      id: db.id(),
      tenantId: g?.tenantId ?? null,
      guardianId: g?.id ?? null,
      userId,
      kind,
      qr: kind === 'link' ? null : db.token('qr'),
      number:
        kind === 'desk' ? String(Math.floor(Math.random() * 100_000_000)).padStart(8, '0') : null,
      code: kind === 'link' ? db.crockford(10) : null,
      wrong: 0,
      state: 'open',
      createdAt: db.nowIso(),
      createdBy,
      expiresAt: db.addMinutes(MINUTES[kind]),
      usedAt: null,
      usedOnModel: null,
    };
    codes().unshift(c);
    return c;
  };

  const issue = (
    request: Request,
    tenantId: string,
    g: GuardianRecord,
    kind: 'desk' | 'link',
  ): SignInCodeCreated => {
    const s = requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes', true);
    const actor = actorOf(ctx, s);
    const c = create(g, g.userId, kind, actor.displayName ?? '');
    db.audit({
      tenantId,
      action: 'sign_in_code.issued',
      outcome: 'success',
      actor,
      targetType: 'guardian',
      targetId: g.id,
      targetLabel: g.fullName,
      data: { kind },
    });
    return {
      signInCode: dto(c),
      url: `${LINK}${c.qr ? `q=${c.qr}` : `c=${c.code}`}`,
      number: c.number,
      code: c.code,
      cooldownEndsAt: nextTransferAllowedAt(db, g.userId),
    };
  };

  const wrongTry = (c: SignInCodeRecord) => {
    if (++c.wrong >= MAX_WRONG && !demo()) c.state = 'locked';
    db.audit({
      tenantId: c.tenantId,
      action: 'sign_in_code.failed',
      outcome: 'failed',
      actor: { type: 'system', id: null, displayName: 'Sign-in code' },
      targetType: 'guardian',
      targetId: c.guardianId ?? undefined,
    });
    db.touch();
  };

  /** The open code a proof belongs to. One answer for everything that is wrong. */
  const find = (
    b: Pick<SignInCodePreviewRequest, 'proof' | 'secret' | 'phone'>,
    phone: string | null | undefined,
    phoneNeeded: boolean,
  ): SignInCodeRecord => {
    const open = codes().filter((c) => stateOf(c) === 'open');
    if (b.proof === 'qr') return open.find((c) => c.qr === b.secret) ?? INVALID();
    const phoneOf = (c: SignInCodeRecord) =>
      db.state.guardians.find((g) => g.id === c.guardianId)?.phone;
    if (b.proof === 'number') {
      const c = open.find((x) => x.number && phoneOf(x) === phone);
      if (c && c.number === b.secret) return c;
      if (c) wrongTry(c);
      return INVALID();
    }
    const c = open.find((x) => x.code && x.code === normalizeCode(b.secret)) ?? INVALID();
    if (phoneNeeded && phoneOf(c) !== phone) {
      wrongTry(c);
      return INVALID();
    }
    return c;
  };

  const usable = (c: SignInCodeRecord): GuardianRecord | null => {
    if (c.kind === 'move') return null;
    const g = db.state.guardians.find((x) => x.id === c.guardianId);
    return g && (issuable(g) || demo()) ? g : INVALID();
  };

  const use = (c: SignInCodeRecord, model: string | null) => {
    if (!demo()) c.state = 'used';
    c.usedAt = db.nowIso();
    c.usedOnModel = model;
    const user = db.user(c.userId)!;
    db.audit({
      tenantId: c.tenantId,
      action: 'sign_in_code.used',
      outcome: 'success',
      actor: { type: 'user', id: user.id, displayName: user.fullName },
      targetType: 'guardian',
      targetId: c.guardianId ?? undefined,
      data: { kind: c.kind, model },
    });
  };

  const activate = (g: GuardianRecord): boolean => {
    if (g.state !== 'pending_activation') return false;
    g.state = 'active';
    g.activatedAt = db.nowIso();
    g.validFrom = db.nowIso();
    return true;
  };

  const signIn = (
    request: Request,
    userId: string,
    device: DeviceInfo,
    activated: string[],
  ): OtpVerifyResult => {
    const r = completeGuardianSignIn(ctx, request, db.user(userId)!, device, false);
    if (r.outcome === 'authenticated')
      r.activatedProfiles = guardianProfiles(db, userId).filter((p) =>
        activated.includes(p.guardianId),
      );
    return r;
  };

  const claimable = (inv: InvitationRecord) => {
    if (inv.state === 'redeemed' || inv.state === 'awaiting_approval')
      return fail('INVITATION_ALREADY_USED');
    if (inv.state === 'revoked') return fail('INVITATION_REVOKED');
    if (inv.state !== 'pending' || inv.expiresAt <= db.nowIso()) return fail('INVITATION_EXPIRED');
  };

  /**
   * A claim from outside may only open a brand-new account: otherwise the inviter could keep the code and
   * open someone's account. Checked at claim, approval and completion, because another school can add the
   * number in between.
   */
  const requireNewAccount = (g: GuardianRecord) => {
    const known =
      profilesOf(g.userId).some((p) => p.id !== g.id) ||
      db.state.devices.some((d) => d.userId === g.userId) ||
      db.state.memberships.some((m) => m.userId === g.userId);
    if (known) fail('INVITATION_ACCOUNT_EXISTS');
  };

  const startClaim = (
    inv: InvitationRecord,
    deviceId: string,
    device: Pick<DeviceInfo, 'platform' | 'model'>,
    own: { fullName?: string; termsVersion?: string; token: string | null },
  ) => {
    inv.state = 'awaiting_approval';
    inv.claim = {
      claimId: db.id(),
      token: own.token,
      deviceId,
      platform: device.platform,
      model: device.model,
      claimedAt: db.nowIso(),
      fullName: own.fullName?.trim() || null,
      termsVersion: own.termsVersion ?? null,
      completed: false,
    };
    const owner = db.state.guardians.find((g) => g.id === inv.createdByGuardianId)!;
    db.state.notifications.unshift({
      id: db.id(),
      userId: owner.userId,
      tenantId: inv.tenantId,
      type: 'phone_approval_needed',
      ...notificationText(db, owner.userId, inv.tenantId, 'phoneApproval', {
        name: inv.fullName.split(' ')[0] ?? inv.fullName,
        device: device.model,
      }),
      data: { guardianId: inv.guardianId },
      createdAt: db.nowIso(),
      readAt: null,
    });
    db.audit({
      tenantId: inv.tenantId,
      action: 'invitation.claimed',
      outcome: 'success',
      actor: { type: 'system', id: null, displayName: inv.fullName },
      targetType: 'guardian',
      targetId: inv.guardianId,
      data: { model: device.model },
    });
    db.touch();
  };

  const decide = (
    g: GuardianRecord,
    b: PhoneApprovalRequest,
    actor: ReturnType<typeof actorOf>,
  ): void => {
    const inv = db.state.invitations.find(
      (i) =>
        i.guardianId === g.id && i.state === 'awaiting_approval' && i.claim?.claimId === b.claimId,
    );
    if (!inv || inv.expiresAt <= db.nowIso()) return fail('CONFLICT', 'No such phone is waiting');
    if (b.decision === 'refuse') {
      inv.state = 'revoked';
      g.state = 'revoked';
      g.stateReason = 'Phone refused';
      g.stateChangedAt = db.nowIso();
      returnSeat(db, g.seatId);
    } else {
      if (inv.claim!.token) requireNewAccount(g);
      const user = db.user(g.userId)!;
      if (inv.claim!.fullName) {
        g.fullName = inv.claim!.fullName;
        user.fullName = g.fullName;
      }
      if (inv.claim!.termsVersion) user.termsVersion = inv.claim!.termsVersion;
      activateDelegate(db, inv, g);
    }
    db.audit({
      tenantId: g.tenantId,
      action: b.decision === 'refuse' ? 'invitation.revoked' : 'invitation.redeemed',
      outcome: 'success',
      actor,
      targetType: 'guardian',
      targetId: g.id,
      targetLabel: g.fullName,
    });
    db.touch();
  };

  const claimOf = (request: Request, token: string): InvitationRecord => {
    const deviceId = deviceIdOf(request);
    const inv = db.state.invitations.find(
      (i) => i.claim && i.claim.token === token && i.claim.deviceId === deviceId,
    );
    if (!inv || inv.state === 'revoked') return fail('INVITATION_REVOKED');
    if (inv.expiresAt <= db.nowIso()) return fail('INVITATION_EXPIRED');
    return inv;
  };

  return [
    http.get(
      '*/v1/auth/guardian-sign-in-options',
      handle(() => json({ method: ctx.scenario.flags?.schoolCodes ? 'school_code' : 'otp' })),
    ),
    http.post(
      '*/v1/auth/sign-in-codes/preview',
      handle(async ({ request }) => {
        deviceIdOf(request);
        requireMethod(ctx, 'school_code');
        const b = await body<SignInCodePreviewRequest>(request);
        const c = find(b, b.phone, false);
        usable(c);
        return json({
          purpose: c.kind === 'move' ? 'device_move' : 'sign_in',
          tenantName: c.tenantId ? db.tenant(c.tenantId)!.name : null,
          phoneRequired: b.proof !== 'qr',
          expiresAt: c.expiresAt,
        });
      }),
    ),
    http.post(
      '*/v1/auth/sign-in-codes/redeem',
      handle(async ({ request }) => {
        deviceIdOf(request);
        requireMethod(ctx, 'school_code');
        const b = await body<SignInCodeRedeemRequest>(request);
        if (b.proof !== 'qr' && !b.phone) return invalid('phone', 'Phone is required');
        const c = find(b, b.phone, true);
        const g = usable(c);
        // A school code never opens an account that another school also uses. The code stays open, so the
        // guardian can still add it from inside the account.
        if (!demo() && g && profilesOf(g.userId).some((p) => p.tenantId !== g.tenantId))
          return fail('SIGN_IN_CODE_NEEDS_SUPPORT');
        use(c, b.device.model);
        const activated = g && activate(g) ? [g.id] : [];
        db.touch();
        return json(signIn(request, c.userId, b.device, activated));
      }),
    ),
    http.post(
      '*/v1/me/sign-in-codes/redeem',
      handle(async ({ request }) => {
        const s = requireGuardian(ctx, request);
        requireMethod(ctx, 'school_code');
        const b = await body<SignInCodePreviewRequest>(request);
        const c = find(b, db.user(s.userId)!.phone, true);
        const g = usable(c);
        if (!g || g.userId !== s.userId) return INVALID();
        const model = db.state.devices.find((d) => d.id === s.deviceId)?.model ?? null;
        use(c, model);
        const changed = activate(g) ? [g.id] : [];
        db.touch();
        return json({
          activatedProfiles: guardianProfiles(db, s.userId).filter((p) =>
            changed.includes(p.guardianId),
          ),
        });
      }),
    ),
    http.post(
      '*/v1/me/device-move-codes',
      handle(({ request }) => {
        const s = requireGuardian(ctx, request);
        requireMethod(ctx, 'school_code');
        const cooldownEndsAt = nextTransferAllowedAt(db, s.userId);
        if (cooldownEndsAt) return fail('DEVICE_TRANSFER_COOLDOWN', undefined, { cooldownEndsAt });
        const c = create(null, s.userId, 'move', db.user(s.userId)!.fullName);
        db.audit({
          tenantId: null,
          action: 'device.move_code_created',
          outcome: 'success',
          actor: actorOf(ctx, s),
        });
        db.touch();
        return json({ url: `${LINK}q=${c.qr}`, expiresAt: c.expiresAt }, 201);
      }),
    ),

    // ── staff ────────────────────────────────────────────────
    http.post(
      `${T}/sign-in-codes/batch`,
      handle(async ({ request, params }) => {
        const tenantId = params.tenantId as string;
        requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes', true);
        requireMethod(ctx, 'school_code');
        const b = await body<SignInCodeBatchRequest>(request);
        if (!b.guardianIds?.length || b.guardianIds.length > 100)
          return invalid('guardianIds', 'Choose 1 to 100 guardians');
        const items = [];
        const skipped: string[] = [];
        for (const id of b.guardianIds) {
          const g = db.state.guardians.find((x) => x.id === id && x.tenantId === tenantId);
          if (g && issuable(g))
            items.push({
              guardianId: id,
              fullName: g.fullName,
              created: issue(request, tenantId, g, 'link'),
            });
          else skipped.push(id);
        }
        db.touch();
        return json({ items, skipped }, 201);
      }),
    ),
    http.get(
      `${T}/guardians/:guardianId/sign-in-codes`,
      handle(({ request, params }) => {
        const tenantId = params.tenantId as string;
        requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes');
        const g = guardianOf(tenantId, params.guardianId as string);
        const inv = db.state.invitations.find(
          (i) => i.guardianId === g.id && i.state === 'awaiting_approval',
        );
        return json({
          items: codes()
            .filter((c) => c.guardianId === g.id)
            .map(dto),
          claim: invitationClaim(inv),
        });
      }),
    ),
    http.post(
      `${T}/guardians/:guardianId/sign-in-codes`,
      handle(async ({ request, params }) => {
        const tenantId = params.tenantId as string;
        requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes', true);
        requireMethod(ctx, 'school_code');
        const g = guardianOf(tenantId, params.guardianId as string);
        const b = await body<IssueSignInCodeRequest>(request);
        if (b.kind !== 'desk' && b.kind !== 'link') return invalid('kind', 'Choose desk or link');
        if (g.state === 'blocked') return fail('GUARDIAN_BLOCKED');
        if (g.state === 'deactivated') return fail('GUARDIAN_DEACTIVATED');
        if (!issuable(g)) return fail('CONFLICT', 'This guardian uses the invitation');
        const created = issue(request, tenantId, g, b.kind);
        db.touch();
        return json(created, 201);
      }),
    ),
    http.post(
      `${T}/guardians/:guardianId/sign-in-codes/:codeId/revoke`,
      handle(({ request, params }) => {
        const tenantId = params.tenantId as string;
        const s = requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes', true);
        const g = guardianOf(tenantId, params.guardianId as string);
        const c =
          codes().find((x) => x.id === params.codeId && x.guardianId === g.id) ?? fail('NOT_FOUND');
        if (stateOf(c) !== 'open') return fail('CONFLICT', 'This code is not open');
        c.state = 'revoked';
        db.audit({
          tenantId,
          action: 'sign_in_code.revoked',
          outcome: 'success',
          actor: actorOf(ctx, s),
          targetType: 'guardian',
          targetId: g.id,
          targetLabel: g.fullName,
        });
        db.touch();
        return json(dto(c));
      }),
    ),
    http.post(
      `${T}/guardians/:guardianId/phone-approval`,
      handle(async ({ request, params }) => {
        const tenantId = params.tenantId as string;
        const s = requireStaff(ctx, request, tenantId, 'school.guardians.sign_in_codes', true);
        const g = guardianOf(tenantId, params.guardianId as string);
        decide(g, await body<PhoneApprovalRequest>(request), actorOf(ctx, s));
        return noContent();
      }),
    ),

    // ── invitations without OTP ──────────────────────────────
    http.post(
      '*/v1/me/guardians/:guardianId/phone-approval',
      handle(async ({ request, params }) => {
        const s = requireGuardian(ctx, request);
        const g = db.state.guardians.find((x) => x.id === params.guardianId) ?? fail('NOT_FOUND');
        const owner = db.state.guardians.find((x) => x.id === g.invitedByGuardianId);
        if (owner?.userId !== s.userId) return fail('NOT_FOUND');
        if (owner.state !== 'active') return fail('FORBIDDEN');
        decide(g, await body<PhoneApprovalRequest>(request), actorOf(ctx, s));
        return json(additionalGuardian(db, g));
      }),
    ),
    http.post(
      '*/v1/me/invitation-claims',
      handle(async ({ request }) => {
        const s = requireGuardian(ctx, request);
        requireMethod(ctx, 'school_code');
        const b = await body<InvitationLookupRequest>(request);
        const inv = db.state.invitations.find((i) => i.code === normalizeCode(b.code));
        const g = inv && db.state.guardians.find((x) => x.id === inv.guardianId);
        if (!inv || g?.userId !== s.userId) return fail('INVITATION_NOT_FOUND');
        claimable(inv);
        const device = db.state.devices.find((d) => d.id === s.deviceId)!;
        startClaim(inv, device.id, device, { token: null });
        return json({ state: 'awaiting_approval', expiresAt: inv.expiresAt }, 202);
      }),
    ),
    http.post(
      '*/v1/invitations/claims/status',
      handle(async ({ request }) => {
        requireMethod(ctx, 'school_code');
        const b = await body<InvitationClaimTokenRequest>(request);
        const inv = claimOf(request, b.claimToken);
        return json({
          state: inv.state === 'redeemed' ? 'approved' : 'awaiting_approval',
          expiresAt: inv.expiresAt,
        });
      }),
    ),
    http.post(
      '*/v1/invitations/claims/complete',
      handle(async ({ request }) => {
        requireMethod(ctx, 'school_code');
        const b = await body<InvitationClaimTokenRequest>(request);
        const inv = claimOf(request, b.claimToken);
        if (inv.claim!.completed) return fail('INVITATION_ALREADY_USED');
        if (inv.state !== 'redeemed') return fail('INVITATION_NOT_APPROVED');
        const g = db.state.guardians.find((x) => x.id === inv.guardianId)!;
        if (g.state !== 'active') return fail('INVITATION_REVOKED');
        requireNewAccount(g);
        inv.claim!.completed = true;
        const device = { ...inv.claim!, osVersion: '', appVersion: '' };
        db.touch();
        return json(signIn(request, g.userId, device, [g.id]));
      }),
    ),
    http.post(
      '*/v1/invitations/:invitationId/claim',
      handle(async ({ request, params }) => {
        const deviceId = deviceIdOf(request);
        requireMethod(ctx, 'school_code');
        const b = await body<InvitationClaimRequest>(request);
        const inv =
          db.state.invitations.find(
            (i) => i.id === params.invitationId && i.code === normalizeCode(b.code),
          ) ?? fail('NOT_FOUND');
        claimable(inv);
        if (b.phone !== inv.phone) {
          inv.wrongPhones = (inv.wrongPhones ?? 0) + 1;
          if (inv.wrongPhones >= MAX_WRONG) inv.state = 'revoked';
          db.touch();
          return fail('INVITATION_PHONE_MISMATCH');
        }
        const g = db.state.guardians.find((x) => x.id === inv.guardianId)!;
        requireNewAccount(g);
        const token = db.token('claim');
        startClaim(inv, deviceId, b.device, {
          token,
          fullName: b.fullName,
          termsVersion: b.termsVersion,
        });
        return json({ claimToken: token, expiresAt: inv.expiresAt }, 202);
      }),
    ),
  ];
}
