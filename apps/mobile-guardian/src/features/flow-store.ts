import type { DeviceConflict, InvitationPreview, OtpChallenge } from '@homebell/contracts';

/**
 * Short-lived, in-memory hand-off between sign-in screens (never persisted; no secrets beyond the
 * 5-minute conflict token, which is single use).
 */
export const flow: {
  phone: string;
  challenge: OtpChallenge | null;
  conflict: DeviceConflict | null;
  invitation: (InvitationPreview & { code: string }) | null;
} = { phone: '', challenge: null, conflict: null, invitation: null };

export const resetFlow = () => {
  flow.phone = '';
  flow.challenge = null;
  flow.conflict = null;
  flow.invitation = null;
};
