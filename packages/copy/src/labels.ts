import type {
  AuditAction,
  DismissalEligibility,
  LifecycleReasonCode,
  NoteCategory,
  OperationalMode,
  SignInCodeKind,
  SignInCodeState,
  PickupResolution,
  PlatformRole,
  RefundStatus,
  SchoolRole,
  TenantLifecycleAction,
  TenantLifecycleState,
  CooldownOverrideReason,
  FeatureKey,
  LimitKey,
} from '@homebell/contracts';
import { en, t, type TextKey } from './i18n';

type Shown = typeof en.labels;
/** The values of a label group: its keys, with nested keys joined by dots ("school.admin"). */
type Leaves<T, P extends string = ''> = {
  [K in keyof T & string]: T[K] extends string ? `${P}${K}` : Leaves<T[K], `${P}${K}.`>;
}[keyof T & string];
const leaves = (node: object, p = ''): string[] =>
  Object.entries(node).flatMap(([k, v]) =>
    typeof v === 'string' ? [p + k] : leaves(v as object, `${p}${k}.`),
  );
/** A label group in the chosen language, read each time it is used (so a language change shows at once). */
const shown = <G extends keyof Shown>(g: G): Record<Leaves<Shown[G]>, string> =>
  Object.fromEntries(
    leaves(en.labels[g]).map((v) => [v, t(`labels.${g}.${v}` as TextKey)]),
  ) as Record<Leaves<Shown[G]>, string>;
/** Fails the typecheck unless a nested group has exactly the contract's values. */
type Exact<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
const nested: [
  Exact<Leaves<Shown['schoolRole']>, SchoolRole>,
  Exact<Leaves<Shown['feature']>, FeatureKey>,
  Exact<Leaves<Shown['limit']>, LimitKey>,
  Exact<Leaves<Shown['auditAction']>, AuditAction>,
] = [true, true, true, true];
void nested;

/**
 * Human labels for every enum shown in UI, typed exhaustively against the contract. Groups the parent app shows are
 * read from the language catalogs, except the groups only the owner panel shows (it stays English, ADR-0022).
 */
export const labels = {
  get operationalMode(): Record<OperationalMode, string> {
    return shown('operationalMode');
  },
  get schoolRole(): Record<SchoolRole, string> {
    return shown('schoolRole');
  },
  get eligibility(): Record<DismissalEligibility, string> {
    return shown('eligibility');
  },
  get signInCodeKind(): Record<SignInCodeKind, string> {
    return shown('signInCodeKind');
  },
  get signInCodeState(): Record<SignInCodeState, string> {
    return shown('signInCodeState');
  },
  get resolution(): Record<PickupResolution, string> {
    return shown('resolution');
  },
  get cooldownReason(): Record<CooldownOverrideReason, string> {
    return shown('cooldownReason');
  },
  get feature(): Record<FeatureKey, string> {
    return shown('feature');
  },
  get limit(): Record<LimitKey, string> {
    return shown('limit');
  },
  get tenantState(): Record<TenantLifecycleState, string> {
    return shown('tenantState');
  },
  get pickupState() {
    return shown('pickupState');
  },
  get guardianState() {
    return shown('guardianState');
  },
  get relationship() {
    return shown('relationship');
  },
  get invitationState() {
    return shown('invitationState');
  },
  get seatState() {
    return shown('seatState');
  },
  get seatSource() {
    return shown('seatSource');
  },
  get validityMode() {
    return shown('validityMode');
  },
  get pickupActorType() {
    return shown('pickupActorType');
  },
  lifecycleAction: {
    activate: 'Activate',
    start_trial: 'Start trial',
    convert_to_paid: 'Convert to paid',
    grant_free: 'Grant free / pilot access',
    apply_manual_override: 'Apply manual override',
    extend_expiry: 'Extend expiry',
    suspend: 'Suspend',
    deactivate: 'Deactivate',
    cancel: 'Cancel service',
    start_offboarding: 'Start offboarding',
    reinstate: 'Reinstate',
  } satisfies Record<TenantLifecycleAction, string>,
  reasonCode: {
    contract_signed: 'Contract signed',
    trial_requested: 'Trial requested',
    renewal: 'Renewal',
    pilot_program: 'Pilot program',
    charity: 'Charity / free access',
    non_payment: 'Non-payment',
    school_request: 'School request',
    policy_violation: 'Policy violation',
    security_incident: 'Security incident',
    operational_error: 'Operational correction',
    data_request: 'Data request',
    other: 'Other',
  } satisfies Record<LifecycleReasonCode, string>,
  refundStatus: {
    none: 'None',
    refund_requested: 'Refund requested',
    refund_handled_manually: 'Refund handled manually',
    no_refund_due: 'No refund due',
  } satisfies Record<RefundStatus, string>,
  platformRole: {
    'platform.super_admin': 'Super admin',
    'platform.ops_admin': 'Operations admin',
    'platform.billing_ops': 'Billing operations',
    'platform.support_analyst': 'Support analyst',
  } satisfies Record<PlatformRole, string>,
  noteCategory: {
    general: 'General',
    billing: 'Billing',
    refund: 'Refund',
    support: 'Support',
    lifecycle: 'Lifecycle',
    security: 'Security',
  } satisfies Record<NoteCategory, string>,
};

/** An audit action in the chosen language. */
export const auditLabel = (a: AuditAction): string => t(`labels.auditAction.${a}` as TextKey);
