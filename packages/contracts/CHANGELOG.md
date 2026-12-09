# HomeBell API contract changelog

Versioning follows ADR-0004: additive changes bump the minor `info.version` within `/v1`; breaking
changes need an ADR and a `/v2` path for the affected resources.

## 1.10.0 — 2026-12-05 (additive; ADR-0022, proposed)

- `DisplayFeed.settings.language`: the school's default language, for the TV board's labels.

## 1.9.0 — 2026-12-04 (additive; ADR-0022, proposed)

- Languages: `LanguageCode` (`en`, `ar`, `ta`). `TenantSettings.languages` (omitted on save keeps the saved list);
  `locale` is the school's default and must be one of them.
- `Me.preferredLocale` (null until the person chooses); `languages` and `defaultLanguage` on memberships and
  guardian profiles.
- `GuardianProfileUpdate.locale` and the new `PATCH /v1/auth/me/language` (staff) accept only languages this
  deployment offers; draft languages are offered in development only.
- Notification `title` and `body` are written in the recipient's language when the notification is created.

## 1.8.0 — 2026-12-03 (additive; ADR-0021, proposed)

- School sign-in codes: `GET /v1/auth/guardian-sign-in-options`, `POST /v1/auth/sign-in-codes/{preview,redeem}`,
  `POST /v1/me/sign-in-codes/redeem`, staff issue / list / revoke / batch under `/v1/t/{tenantId}`, permission
  `school.guardians.sign_in_codes`.
- Invitations without OTP: `claim`, `claims/status`, `claims/complete`, `POST /v1/me/invitation-claims`, approval by
  the primary guardian or the school, `InvitationState.awaiting_approval`, `InvitationStatus.claim`.
- `POST /v1/me/device-move-codes`: the old phone starts a move.
- OTP operations and `send-welcome` document `409 SIGN_IN_METHOD_DISABLED`. Claims are checked again at approval and
  completion (`INVITATION_ACCOUNT_EXISTS`). Rate limits `sign-in-code` and `claim-status`. Five new error codes, audit actions, and notification type
  `phone_approval_needed`.

## 1.7.0 — 2026-12-03 (additive)

- New `GET /v1/me/invitation-options`: schools and children (first name and class only) the caller can invite
  an additional guardian for. The limited `guardian.license_purchase` session cannot read `/v1/me/children`,
  so it had no school to buy for and no child to invite for.
- `GET /v1/me/profile` documents that the limited scope may read it (the mock already allowed it).

## 1.6.0 — 2026-11-29 (additive)

- Phase 8 reservation completed: `DeviceInfo.publicKey` (optional, nullable, max 1024), so a later app
  can register its device key at sign-in. Not sent in the MVP and ignored by the server. With 1.5.0 this
  covers every contract item in `docs/architecture/11-future-hooks.md`.

## 1.5.0 — 2026-11-29 (additive)

- Phase 8 reservations (`docs/architecture/11-future-hooks.md`), all optional and unused in the MVP:
  `campusId` (nullable) on `QueueItem`, `Student` and `Display`; `attestationStatus` (nullable) on
  `DeviceSummary`; header parameter component `DeviceSignature` (`X-Device-Signature`), referenced by no
  operation yet.

## 1.4.0 — 2026-11-25 (additive)

- `QueueSnapshot` (`GET /v1/t/{tenantId}/queue`) gains `sentOutStepEnabled`. The Live queue must hide the
  optional "sent out" step when a school turns it off, and dispatchers cannot read school settings.
  Guardians confirming pickup straight from `requested` is unchanged (ADR-0008). It also gains
  `followUpAfterMinutes`, so the Live queue can move a request to "Needs follow-up" the moment it
  passes the school's limit, without waiting for a new event.
- `DisplayFeed` (`GET /v1/display/feed`) gains `classLabels` (every grade/class row in school order, so
  the board can show empty rows) and `settings.followUpAfterMinutes` (flag requests waiting too long).

## 1.3.0 — 2026-11-24 (additive)

- Five tenant-plane create operations (`POST …/classes`, `…/students`, `…/imports`, `…/guardians`,
  `…/staff-invitations`) now document `404`. A foreign or unknown tenant always returns `404 NOT_FOUND`
  (02-multitenancy §3); the responses were missing. Found by the backend tenant-isolation suite
  (Phase 2c). Enforced by a contract rule test for every `/v1/t/{tenantId}/**` operation.

## 1.2.0 — 2026-11-23 (additive)

- Every operation that takes `Idempotency-Key` now documents all three idempotency outcomes: `400`
  (`IDEMPOTENCY_KEY_REQUIRED`), `409` (`IDEMPOTENCY_IN_PROGRESS`) and `422` (`IDEMPOTENCY_KEY_REUSED`).
  Ten operations were missing one or two of them (e.g. `POST /v1/platform/tenants` lacked `422`).
  Found by the backend's contract-conformance tests (Phase 2b). Enforced by a contract rule test.

## 1.1.0 — 2026-11-23 (additive)

- Every `/v1/me/**` guardian operation now documents `400` (`DEVICE_ID_REQUIRED`, `VALIDATION_FAILED`)
  and `403` (`SCOPE_INSUFFICIENT` for limited purchase sessions, guardian/tenant state codes). The
  server already behaved this way per the design; the responses were missing from the spec.
  Found by the Phase 1 mock conformance test. Enforced by a contract rule test.
- `POST /v1/auth/staff/invitations/accept` documents `401 INVALID_CREDENTIALS` (existing account,
  wrong password).

## 1.0.0 — 2026-11-22

- Initial v1 contract (Phase 0).
