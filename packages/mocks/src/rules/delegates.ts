import type { MockDb } from '../db/db';
import type { GuardianRecord, InvitationRecord } from '../db/types';
import { computeValidity } from './validity';

/** The invited person is in: the invitation is used up and their access window starts now. */
export function activateDelegate(db: MockDb, inv: InvitationRecord, g: GuardianRecord): void {
  inv.state = 'redeemed';
  inv.redeemedAt = db.nowIso();
  g.state = 'active';
  g.activatedAt = db.nowIso();
  const seat = db.state.seats.find((s) => s.id === g.seatId);
  const v = computeValidity(
    db,
    {
      mode: g.validityMode ?? 'permanent',
      durationDays: g.durationDays ?? undefined,
      validUntil: g.validUntil?.slice(0, 10),
    },
    seat?.termEndsAt ?? db.addDays(365),
  );
  g.validFrom = v?.validFrom ?? db.nowIso();
  g.validUntil = v?.validUntil ?? null;
}
