# Delivery Phases and Acceptance Criteria

Frontend-first, contract-first. The OpenAPI/AsyncAPI contract in `packages/contracts` governs every phase
(ADR-0004). **Mobile rule (ADR-0017): every mobile deliverable targets Android and iOS from the single
`apps/mobile-guardian` codebase. A mobile feature is accepted only when it passes on both platforms.**

## Definition of done — mobile (applies to every phase that touches the app)

1. Same feature code on both platforms; platform differences only inside `src/platform/**`.
2. Unit/component tests green; Maestro E2E flow green on an Android emulator **and** an iOS simulator
   (macOS CI) or physical iPhone dev build.
3. Manually exercised on at least one physical Android and one physical iOS device for flows involving
   secure storage, push, deep links, OTP autofill, device transfer or purchases.
4. Accessibility check on both (TalkBack / VoiceOver labels, dynamic type / font scaling).
5. No new permission without a usage string (iOS `Info.plist`) and a just-in-time explanation screen.

---

## Phase 0 — Solution blueprint, monorepo, API contract ✅ (this phase)

**Acceptance**

- Monorepo (pnpm + Turborepo) and .NET modular-monolith skeleton build cleanly; architecture tests pass.
- OpenAPI v1 covers every section-18 API area; Redocly lint passes; contract rule tests pass.
- AsyncAPI realtime contract validates; realtime TS constants/types generated with parity checks.
- All state enums, error catalog and permission catalog are in the contract.
- ADRs recorded for the stack and every open decision (ADR-0012 pending the target market).
- Mobile strategy documented for Android + iOS (ADR-0017), including builds, signing, permissions and
  release workflow; contract includes both billing providers and both store webhooks.

## Phase 1 — Complete frontend on mock API

**Scope**: Platform portal, School dashboard, Display, Guardian app (Android + iOS), MSW mocks +
scenarios, mock realtime, design tokens, tests.
**Prerequisites**: Apple Developer Program account, iOS test device and/or macOS CI runner, Android
emulator; EAS project with `development` and `preview` profiles for both platforms.
**Acceptance**

- Every screen in brief sections 4, 11 and 12 works end to end on mocks, including every non-happy-path
  scenario (blocked/deactivated guardian, tenant states, trial expiry, device conflict + cooldown,
  OTP resend limit + lockout, invitation expired/used, duplicate tap, permission denied, network failure,
  slow responses).
- Guardian app: development builds install and run on **Android and iOS**; all guardian flows (OTP
  onboarding, children, request pickup, confirm pickup, history, notifications, add guardian, invitation
  acceptance via deep link on both App Links and Universal Links config, transfer-or-buy, account/device
  status, blocked/expired handling, settings) pass Maestro E2E on both platforms against mocks.
- Mock `BillingService` covers success/cancel/pending/failure for both store adapters' UI paths.
- Loading/empty/error states and accessibility basics on every screen (web + both mobile platforms).
- Does not claim server-side verification.

**Status (2026-11-23)** — built; acceptance partially verified:

| Item                                                                                                                                                                                                            | Status                                                                 |
| --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------- |
| Mock layer: every contract operation (except 2 store webhooks) exercised; every response schema-validated                                                                                                       | Verified (`packages/mocks` tests)                                      |
| Platform portal, School dashboard, Display: production builds; key flows clicked through in a browser (MFA sign-in, lifecycle reinstate, live queue + sent out, guardians, reports, display pairing + TV board) | Verified                                                               |
| Guardian app: typecheck, jest-expo tests (data flow, platform adapters, a11y components), Metro production bundles for **Android and iOS**                                                                      | Verified                                                               |
| Guardian app on a physical **Android** phone (Expo Go): OTP sign-in and invitation flows exercised manually by the product owner                                                                                | Verified (manual, 2026-11-23)                                          |
| Guardian app on **iOS** (Simulator/iPhone); Maestro flows (`apps/mobile-guardian/e2e`) on both platforms                                                                                                        | **Not yet verified** — no Mac or iPhone available yet                  |
| Web screen-level automated tests (beyond shared component tests)                                                                                                                                                | Not yet written                                                        |
| Cross-app pairing / support hand-off in mock mode                                                                                                                                                               | Simulated (each app keeps its own mock data); real exchange in Phase 3 |

## Phase 2 — .NET backend core and multi-tenant foundation

**Acceptance**: tenant resolution + scope enforcement on every tenant-owned resource; RBAC; auth/session
(issue, refresh/rotation, revocation); OTP with all limits/lockouts; audit; entitlements; core entities +
migrations; platform/school/student/guardian APIs conform to the contract; integration tests incl. the
tenant-isolation suite; `DevicePlatform` handled for `android` and `ios` alike.

**Status (2026-11-24)** — done: all acceptance items verified by integration tests against real PostgreSQL + Redis. Delivered in slices (2a foundation → 2b platform → 2c school → 2d guardian + full isolation suite):

| Slice         | Scope                                                                                                                                                                                                                                                                                                                                                                                                                                                                 | Status                                                                                                           |
| ------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| 2a Foundation | Persistence per module + migrations, RLS (app role, forced policies, cross-tenant scope), tenant context + EF filters + write guard, audit in transaction (append-only), contract Problem responses, ES256 JWT + Redis revocation, refresh rotation + reuse detection, staff login + TOTP MFA + recovery codes + password reset, guardian OTP with all limits/lockouts, profile activation, one-device conflict detection, /auth/me, logout, file logging (LogHelper) | Done — 46 integration tests against PostgreSQL + Redis containers, every response validated against the contract |
| 2b Platform   | Tenants (list, create with Idempotency-Key + school-admin invitation, ETag / If-Match), lifecycle transitions + history, plans/versions, subscriptions, entitlement resolver + overrides, feature flags, usage, notes, platform audit + CSV, support sessions, platform users                                                                                                                                                                                         | Done — 14 more integration tests (60 total); contract 1.2.0 adds idempotency responses these tests found missing |
| 2c School     | Settings (ETag, validation, location-rule gate), overview, entitlements + subscription view, staff + invitations (preview/accept, last-admin rule), classes/sections, students (limits, If-Match, restricted notes), CSV import (validate → preview → commit), guardian management (links, block/deactivate, welcome SMS), tenant audit; school-plane isolation suite                                                                                                 | Done — 10 more integration tests (70 total); contract 1.3.0 adds 404 to five tenant-plane creates                |
| 2d Guardian   | `/me` profile + terms + device, children across schools with pickup eligibility (school-local dismissal windows via NodaTime), notifications + push tokens, device binding (`X-Device-Id` must match the session)                                                                                                                                                                                                                                                     | Done — 5 more integration tests (75 total, 82 with architecture rules)                                           |

## Phase 3 — Bridge: connect frontend to real backend

**Acceptance**

- Each module switched from mock to real behind configuration; contract tests in CI fail on drift.
- Real auth/session lifecycle on web (BFF) and on the guardian app on **both Android and iOS**: tokens in
  Keystore/Keychain via secure store, refresh, forced logout, revocation handling.
- Real OTP flow verified on both platforms (including iOS one-time-code autofill and Android autofill).
- E2E: platform admin creates and activates a school → school admin imports students/guardians →
  guardian activates via OTP **on Android and on iOS**.
- Gaps between mock and real behaviour recorded in ADRs.

## Phase 4 — Real-time dismissal engine

**Acceptance**: server pickup lifecycle with idempotency and duplicate protection; SignalR hubs per the
realtime contract with tenant-scoped groups; Redis backplane; reconnect + catch-up; `QueueFeed` and
`GuardianFeed` switched to SignalR in dashboard, display and the guardian app on **both platforms**
(including app background/foreground reconnect behaviour on Android and iOS); unresolved workflow +
timeout worker; load test of a multi-school dismissal spike meets the targets in 04-realtime.

**Status (2026-11-29)** — server side and web clients built (on branch `phases-3-8-server`, PR #1); device and load items open:

| Item                                                                                | Status                                                                                                                                              |
| ----------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| Pickup lifecycle, idempotent create, duplicate protection (DB partial unique index) | Done — `PickupTests` (lifecycle, replay, duplicates, rules, cancel/resolve, school isolation)                                                       |
| SignalR hubs (queue, display, guardian) with tenant groups; Redis backplane         | Done — hub test over WebSockets (single-use tickets); backplane enabled when Redis is set                                                           |
| Reconnect + catch-up                                                                | Done — `/queue/events`, `/display/feed/events` (410 beyond 500 events); client back-off                                                             |
| `QueueFeed` on SignalR in the school dashboard; display feed on SignalR             | Done — all three hubs deliver events in `PickupTests` (TestServer WebSockets); live: dashboard gets realtime tickets through the BFF and shows Live |
| `GuardianFeed` on SignalR in the guardian app, foreground reconnect                 | Code done; not run on Android/iOS devices yet                                                                                                       |
| Unresolved workflow + timeout worker                                                | Done — reminder, sent-out timeout, end of day (`PickupTimeoutSweeper`, test with moved clock)                                                       |
| Load test of a multi-school dismissal spike                                         | Open                                                                                                                                                |

Remaining gaps are listed in ADR-0020.

## Phase 5 — Additional guardian paid access

**Acceptance**

- Seat/license model, invitations (single-use, expiring, deep link) and redemption with OTP to the invited
  number only, on both platforms.
- Purchases verified server-side on **Google Play Billing (Android)** and **Apple In-App Purchase /
  StoreKit 2 (iOS)**; store refund notifications (Play RTDN, App Store Server Notifications V2) void seats
  and are audited; HomeBell never initiates refunds.
- Purchase tested in Play internal testing and App Store sandbox/TestFlight; IAP product approved in both
  consoles.
- School block/deactivate enforced server-side; guardian-management screens connected on both platforms.

**Status (2026-11-29)**: server side built and tested against a store simulator (on branch `phases-3-8-server`, PR #1). Store
accounts, real verification and the app screens are open.

| Item                                                                | Status                                                                                                     |
| ------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------- |
| Seats (school grant, purchase), 5 reassignments, term end           | Done: `LicensingTests`                                                                                     |
| Invitations: single use, 3 days, deep link, OTP to invited number   | Done: code stored hashed, lookup/OTP/redeem rate limited, invitation OTP is not a login OTP                |
| Validity modes, expiry worker, revoke, resend                       | Done: one-time ends on acknowledge; `GuardianExpiryWorker`                                                 |
| Purchase intent and server-side completion                          | Done with the store simulator (Development/Testing only): `BillingTests`                                   |
| One store purchase grants one seat                                  | Done: unique (provider, store key); replay on a new intent gets 409                                        |
| Play RTDN and App Store Server Notifications V2 void seats          | Done: Pub/Sub OIDC check (401), JWS check (400), replays are no-ops; delegate access ends                  |
| Google Play Developer API verification                              | Open: fails closed until the service account exists                                                        |
| App Store JWS verification                                          | Built (x5c chain to the configured Apple root, ES256); revocation (OCSP) not checked; not tried on sandbox |
| Price display, product approval, sandbox/internal-testing purchases | Open (product decision and store accounts)                                                                 |
| Guardian-management screens on both platforms                       | Open                                                                                                       |

## Phase 6 — Device transfer and anti-sharing

**Acceptance**: one-active-device rule, transfer-or-buy, old-session revocation (including push/realtime
sign-out of the old device), 30-day cooldown and override path, suspicious-transfer visibility, audit —
all verified with **cross-platform transfers** (Android→iOS, iOS→Android, same-platform), plus the iOS
reinstall-on-same-phone case (ADR-0017 §2).

**Status (2026-11-29)**: server side built and tested (on branch `phases-3-8-server`, PR #1). Device runs are still open.

| Item                                                                  | Status                                                                                       |
| --------------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| One active device; transfer or buy; conflict token single use (5 min) | Done: `DeviceTransferTests`                                                                  |
| Old-session revocation with realtime sign-out of the old device only  | Done: `session.revoked` to the `s:{sessionId}` group, tested over WebSockets                 |
| 30-day cooldown; school override (2 per term) and platform override   | Done: 409 cooldown, 422 limit, override used once and the transfer flagged suspicious        |
| Suspicious-transfer visibility; audit                                 | Done: school report (JSON/CSV), platform list, guardian devices view; audit on each transfer |
| Push sign-out of the old device                                       | Open (push outbox exists; FCM sender not configured)                                         |
| Cross-platform transfers and the iOS reinstall case on real devices   | Open                                                                                         |

## Phase 7 — Notifications, reports, hardening, production readiness

**Acceptance**

- FCM push replaces the mock `PushService` on Android and iOS (APNs key configured in Firebase); deep
  links from notifications open the right screen on both.
- Reports complete; observability (Serilog, OpenTelemetry, dashboards, alerts); OTP abuse + cost review;
  API rate limiting; retry-safety, performance, security and dependency reviews.
- **Release workflows** live for both platforms: EAS Build/Submit production profiles, signing credentials
  in EAS (Play App Signing; Apple distribution cert + profiles), EAS Update channels, store listings,
  privacy disclosures (Play Data safety; App Store privacy labels), account-deletion path.
- Production readiness checklist and rollout plan. Each platform may be published independently once its
  release-readiness checklist passes.

**Status (2026-11-29)** — started: school reports (`/reports/pickups`, `unresolved`,
`guardian-activity`, `usage`; JSON and CSV) are served and tested. A CI workflow exists in
`.github/workflows/ci.yml` but has not run on GitHub yet. Auth rate limiting and Serilog were already
in place.

- Push: notifications are the outbox. `PushWorker` claims committed rows (`FOR UPDATE SKIP LOCKED`, at
  most once) and sends through `IPushSender`. Only the logging sender exists; the FCM sender needs the
  Firebase credentials. Notifications older than 30 minutes are not pushed.
- OpenTelemetry: traces and metrics over OTLP (ASP.NET Core, HttpClient, Npgsql, runtime), on only when
  `Telemetry:OtlpEndpoint` or `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Dashboards and alerts are open.
- Per-school OTP counts: platform tenant usage and the school usage report count sends to that
  school's guardians' phones (a guardian in two schools counts in both). `otp.daily_budget` is shown,
  not enforced per school.
- Open: FCM sender and deep links on devices, release workflows, readiness checklist, per-school OTP
  budget enforcement (product decision).

## Phase 8 — Future feature hooks

**Acceptance**: extension-safe hooks for audio announcements, QR verification, stronger device identity
(Play Integrity + App Attest on both platforms), multi-campus and enterprise billing — hooks/placeholders
only unless structurally required. (iOS is no longer a Phase 8 item; it ships in the MVP.)

**Status (2026-11-29)**: backend hooks from `11-future-hooks.md` are in place (on branch `phases-3-8-server`, PR #1):
`IAnnouncementSink` (Dismissal.Contracts, not called), stored `PickupRequest.verificationMethod`
(always `none`), `DeviceRegistration.publicKey` / `attestationStatus` (null), `Campus` table with RLS
and nullable `campusId` on student, pickup request and display. Contract 1.5.0 reserves `campusId`,
`DeviceSummary.attestationStatus` and the `X-Device-Signature` header (optional, unused); 1.6.0 adds
`DeviceInfo.publicKey` (sent at sign-in later; ignored now).
