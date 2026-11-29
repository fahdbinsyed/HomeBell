# Overnight work log — 2026-11-28 → 29

Nothing is committed. All changes are in the working tree (`git status`). Review, then commit in
slices if you are happy with them.

## Done and verified

### Phase 4 — real-time dismissal engine

- New **Dismissal** module (backend): pickup requests, history, queue events and sequence, displays,
  pairing sessions; migration with RLS on all tenant tables.
- One transition engine (`PickupEngine`) writes state, history, queue seq, event, audit and in-app
  notifications in one transaction; realtime is sent after commit.
- Endpoints:
  - guardian: `/v1/me/pickup-requests` (create, list, get, acknowledge, cancel)
  - school: queue, `queue/events` catch-up, sent-out (single and bulk), cancel, resolve, displays
    (pair, patch, revoke)
  - TV: pairing sessions, feed, feed events, heartbeat
- SignalR hubs `/hubs/queue` (single-use 60 s ticket via `POST /v1/auth/realtime-tickets`),
  `/hubs/display`, `/hubs/guardian`; Redis backplane when Redis is configured.
- Timeout worker: sent-out reminder, sent-out → exception, end-of-day → exception (multi-instance
  safe with `FOR UPDATE SKIP LOCKED`).
- `/me/children` now shows the active pickup; the school overview uses real pickup and display counts.
- Frontend:
  - `packages/client-services/src/signalr.ts`: SignalR feeds with reconnect and back-off.
  - Web school dashboard and TV display use SignalR in real mode.
  - Guardian app uses `SignalRGuardianFeed` in real mode and reconnects when it returns to the
    foreground.
- Verified:
  - Backend: 88 tests green, including 6 new pickup tests (lifecycle, duplicates, rules, location,
    timeouts with a moved clock, display pairing, hub over WebSockets).
  - Typecheck of all web apps and the guardian app.
  - All JS tests.
  - Android Hermes bundle in real mode.
  - Live API: CORS for the display origin only, 401 without a token.
  - Live dashboard: gets realtime tickets through the BFF and shows "Live".

### Contract coverage, CI, reports

- `ContractCoverageTests` compares every OpenAPI operation with the API's endpoints. The 20
  operations not served yet are listed in `KnownMissing` with their phase. This is the exact backend
  backlog: Phase 5 has 14, Phase 6 has 6 including `reports/device-transfers`.
- `.github/workflows/ci.yml` (new, not pushed):
  - contract drift check
  - lint, typecheck and JS tests
  - backend build and tests, using Testcontainers on ubuntu
  - `pnpm contracts:check` passes locally.
- School reports (Phase 7):
  - `/reports/pickups`, `/reports/unresolved`, `/reports/guardian-activity` and `/reports/usage`
    serve JSON and CSV. CSV needs the export permission and the feature, has a file name, and guards
    against formula injection.
  - New `IGuardianRoster` contract in the Guardians module.
  - Covered by a new integration test.
- Hub tests: the guardian and display hubs now have their own test (events arrive; a display token
  is refused on the guardian hub; a revoked display cannot reconnect). `GuardianHub` now requires
  auth (`[Authorize]`), so a bad token gets 401 before the WebSocket opens.
- Reports load at most 366 days. A missing `from`/`to` is filled in: the default is the year up to
  today. Moving paging and totals into SQL is a Phase 7 performance item.
- `SignalRFeedBase`:
  - When the first connect fails, it retries with back-off.
  - It does not open a socket if `disconnect()` runs while a ticket is being fetched.
- Contract: the 400 response is now documented on `/reports/unresolved`,
  `/reports/guardian-activity` and `/reports/usage`; the generated files were regenerated.
  - Commit `packages/contracts/openapi`, `bundled` and `src/generated` together.
  - `pnpm contracts:check` compares against git, so it reports drift until they are committed.
- `pnpm install --frozen-lockfile` passes, so the lockfile already has `@microsoft/signalr`.
- **Final run:**
  - backend 91/91
  - typecheck 14/14 tasks
  - JS tests 10/10 tasks
  - Prettier clean

### Second session (2026-11-29): Phase 3 leftover and Phase 6

- **Phase 3 support hand-off** (platform app → school app):
  - The platform BFF adds a sealed `handoffCode` to the support-session response (AES-GCM under
    `HB_HANDOFF_SECRET`, 60 s, single use per BFF process). It is not part of the contract
    (ADR-0016).
  - The school app redeems it at `/support` through `POST /api/hb/support/redeem`.
  - `/auth/me` now returns one read-only membership for a support session.
  - Verified live: read-only banner shown, writes get 403 `SCOPE_INSUFFICIENT`, a reused code gets 400.
- **Phase 6 device transfer** (6 endpoints, ADR-0009/0010):
  - `POST /v1/auth/device-transfer`: single-use conflict token (5 min, nonce), 30-day cooldown
    (409 `DEVICE_TRANSFER_COOLDOWN`), old device marked transferred, its guardian sessions revoked.
    `session.revoked` goes only to the old device (new SignalR group `s:{sessionId}`).
  - `POST /v1/auth/device-conflict/limited-session`: purchase-only session, 30 minutes, primary
    guardians with `guardians.additional_purchase` only.
  - Cooldown overrides: school (`school.devices.override`, at most 2 per guardian per term,
    422 `COOLDOWN_OVERRIDE_LIMIT_REACHED`) and platform (no limit). Single use, valid 24 h. A transfer
    that uses one is flagged suspicious.
  - `GET /v1/platform/device-transfers`, `GET /v1/t/{tenantId}/reports/device-transfers` (JSON and
    CSV). The school guardian views now show real transfers, overrides and the next allowed transfer.
  - Migration `DeviceTransfers` (identity: `device_transfer`, `cooldown_override`, `consumed_token`).
  - Tests: `DeviceTransferTests` (2 new). Full backend run 93/93.
  - Gaps, closed later the same day:
    - A conflict token refused by the cooldown stays usable until its 5 minutes end, because the
      refusal rolls back the nonce. Kept on purpose and commented in `TransferAsync`: the token is
      bound to one install and succeeds once, and it lets the guardian retry after an override
      without a new SMS OTP.
    - The school override limit was count-then-insert. Grants for one account now run in a
      transaction behind `pg_advisory_xact_lock`. Test: `Concurrent_school_overrides_never_exceed_the_term_limit`
      (5 parallel grants, exactly 2 succeed; it fails with the lock removed).
    - The platform transfer list and the school report (JSON) loaded up to 5000 rows and paged in
      memory. They now page in the database (`IDeviceTransfers.PageAsync`, ordered by time then id).
      The CSV export still returns the whole window, capped at 5000 rows. Full backend run 103/103.
- **Phase 5, server side** (all 14 endpoints; the contract coverage backlog is now empty):
  - Slice 1–2: seats, invitations, redeem. `license_seat` and `guardian_invitation` (RLS). School
    grants, invite (code hashed, 3 days, deep link), lookup / OTP to the invited number / redeem,
    validity modes, expiry worker, revoke, resend. A one-time delegate ends on acknowledge.
    Tests: `LicensingTests` (2).
  - Slice 3: purchases. New `billing` schema (`purchase_intent`, `purchase_record`, RLS). Intent →
    complete, verified server side. A store simulator is used in Development and Testing only (tokens
    `invalid…`, `pending…`, `foreign…`). Unique (provider, store key) stops one purchase granting two
    seats.
  - Slice 4: webhooks. Play RTDN (Pub/Sub OIDC, else 401) and App Store V2 (JWS, else 400) void the
    seat and end the delegate's access; replays are no-ops. Tests: `BillingTests` (2).
  - Real store verification: Google fails closed (no service account yet). Apple JWS chain check is
    built but untried on sandbox, and revocation (OCSP) is not checked.
  - Known gaps: redeem does not replay through idempotency (on purpose: tokens are not stored);
    display price is unset.
  - Closed later the same day:
    - `guardian.access.changed` now goes to the guardian's devices when access changes: revoke,
      expiry (validity end, one-time use, store refund) and school block / unblock / deactivate /
      reactivate. It is sent after commit through a new `IUnitOfWork.AfterCommit` hook.
    - `lastPickupAt` is recorded when a guardian acknowledges a pickup (migration
      `GuardianLastPickup`).
    - Buying from a limited (device-conflict) session is tested in `BillingTests`.
- **Phase 7, code part**:
  - Push outbox: `IPushSender` (logging sender for now), `PushWorker` claims committed notifications
    with `SKIP LOCKED` (at most once), drops dead tokens, skips notifications older than 30 minutes.
    Migration `PushOutbox` marks existing notifications as already pushed. Test: `PushOutboxTests`.
  - OpenTelemetry over OTLP (traces and metrics), off unless an endpoint is configured. Packages pinned
    at 1.20.x.
- **Phase 8 hooks**: see `12-delivery-phases.md`. Migrations `FutureHooks` in dismissal, identity and
  schools (new `schools.campus` with RLS). No endpoints. Contract 1.5.0 (additive) reserves `campusId`, `DeviceSummary.attestationStatus` and the `X-Device-Signature` header; 1.6.0 adds `DeviceInfo.publicKey`.
- Final run: backend 100/100 (Release build, 0 warnings); `pnpm lint`, `typecheck`, `test` pass. `pnpm contracts:check` only fails
  because it diffs against HEAD and nothing is committed; regenerating changes no file.
- Seen, not changed: the dispatcher role gets 403 on `/entitlements` (it was like this before).

## Not done (next sessions)

- **Phase 5**: Play Developer API verification, store accounts and products, sandbox purchases, price
  display, guardian-management screens on both apps.
- **Phase 7, remaining**: FCM sender, dashboards and alerts, production config, release workflows,
  readiness checklist. Per-school OTP counts are done (see below); enforcing `otp.daily_budget` per
  school is a product decision and stays open.
- **Per-school OTP counts (done, later the same day)**: the platform tenant usage (`otp.sentToday`)
  showed the deployment-wide count; the school usage report's `otpSent` was always 0. Both now count
  sends to that school's guardians' phones (matched by the phone HMAC in the send log), the platform on
  the UTC day and the school report by school-local day. A guardian in two schools counts in both;
  sends to unknown numbers count in no school (the global daily breaker still guards those).
  `otp.daily_budget` is shown, not enforced. Test: `OtpUsageTests`. Full backend run 104/104.
  Still hard-coded to 0 in platform tenant usage: pickups, device transfers, seats available/assigned.
- **Config to set per region** (no secrets in the repo):
  - `Billing:GooglePlay:{PackageName,PubSubAudience,PubSubServiceAccount}`
  - `Billing:AppStore:{BundleId,RootCertificateBase64}` (Apple Root CA - G3)
  - `Billing:DisplayPriceMinor`
  - `Telemetry:{OtlpEndpoint,Region}`
  - `Notifications:Push:{WorkerEnabled,SweepSeconds,MaxAgeMinutes,BatchSize}`
  - `ForwardedHeaders:{KnownProxies,KnownNetworks,ForwardLimit}`: the load balancer / ingress (and the
    web BFF hosts) in front of the API. Without it every client shares the proxy's IP, so the auth
    rate limit (20/min/IP) and the OTP per-IP limit (10/h) hit all users at once. The API logs a
    warning at startup when it is empty outside Development. List only your own proxy addresses or
    private subnets; never a broad range such as `0.0.0.0/0`, or any client can forge its IP. Not yet
    tried behind a real load balancer.
  - Development uses the store simulator, so any purchase token grants a seat there. Never run a
    shared server as Development.
- **Phase 8**: nothing beyond the hooks; the features themselves are later work.

## Readiness review (2026-11-29, later)

Bugs found and fixed (commit `d47e047` and the next one):

- `GET /v1/t/{tenantId}/entitlements` needed `school.settings.read`, so dispatchers, front desk and
  reporting staff got 403 and the school web app treated every feature as off for them. Now any school
  role (queue read). Test in `SchoolTests`.
- Platform tenant usage showed 0 for pickups, device transfers and seats; now counted. Tests in
  `PickupTests`, `DeviceTransferTests`, `LicensingTests`.
- Forwarded headers trusted only loopback proxies, so behind a load balancer all clients would share
  one IP for rate limits and OTP per-IP limits. Now configurable per region (see the config list).

## Deploy setup (2026-11-29, later)

- **Fixed (would have locked out all staff on the first redeploy):** the Data Protection key ring was kept
  inside the container. It now lives in `identity.data_protection_key` outside Development (never purge
  it). Test: `DataProtectionKeyTests` (a fresh provider reads a secret the running API protected).
- `/health/ready` (database + Redis), `Otp:HashKey` must be base64 (checked at startup), console log level
  configurable (Info in containers).
- Dockerfiles: `infra/docker/api.Dockerfile`, `infra/docker/web.Dockerfile` (Next.js standalone).
  Release workflow `.github/workflows/release.yml` publishes to GHCR on a `v*` tag; web images per region.
- Runbook: `docs/runbooks/deployment.md` (rollout order, settings, instance limits, backups).
- Verified locally: the API image migrates, starts as Production, `/health/ready` is 200, a restart reuses
  the stored key. The web-school image builds. Not verified: the release workflow on GitHub (needs the
  `ksa` / `india` environments), the platform and display images, a real load balancer.

## Small things changed that you did not ask for

- `StaffAuthTests`: the seeded admin's membership count is now "at least 2". `SchoolTests` invites that
  admin to a new school, so the exact count depended on test order (CI's Release order hit it).
- **Fixed: time-of-day test flake.** 2 of 5 Release runs failed in pickup tests
  (`OUTSIDE_DISMISSAL_WINDOW`; a request in `exception` instead of `sent_out`). Cause: every test school
  used `America/New_York`, and those runs were at 23:55–00:00 there. Tests open dismissal until 23:59,
  end the day at 23:59 and move the clock forward up to 16 minutes, so they crossed local midnight.
  Test schools now get the zone closest to midday at run time (`PlatformTestData.Timezone`, resolved
  with NodaTime like the API); `TestTimezoneTests` checks the choice is 9:00–15:00 local for every 15
  minutes of a day. After the fix: 3 full Release runs, 100/100 each.

- `apps/web-{display,school,platform}/package.json`: `vitest run --passWithNoTests`. These apps have no
  test files yet, so `pnpm test` used to fail.
- `apps/web-display/.env.example` added (`NEXT_PUBLIC_HB_API_BASE_URL`).
- Prettier rewrote six files touched earlier in the night (whitespace and line endings only):
  - both `reset-password` pages
  - `packages/api-client/src/index.ts`
  - `packages/client-services/package.json`
  - `packages/web-core/package.json`
  - `packages/design-tokens/tokens.css` (no diff left)
- The `web-school-real` dev server (port 3000) is still running from the live check; the API is
  stopped.

## Needs you (cannot be done or verified overnight)

- Android/iOS device runs: guardian app realtime, background/foreground reconnect, OTP autofill.
- Load test of a multi-school dismissal spike (Phase 4 acceptance).
- Store work (Phase 5): Play Console / App Store Connect products, service-account keys, sandbox
  purchases, RTDN / App Store notification URLs.
- FCM/APNs keys (Phase 7 push), STC/Jio SMS contracts and sender-ID/DLT registration.
- Production settings per region (sa-central, in-west): `Dismissal:PublicApiBaseUrl`,
  `Dismissal:DisplayOrigins`, proxy settings (see ADR-0020).

## Docs updated

- `docs/adr/0020-phase3-mock-vs-real-gaps.md`: Phase 4 decision and new gaps.
- `docs/architecture/12-delivery-phases.md`: Phase 4, 5, 6 status tables; Phase 7 and 8 status.
- `docs/adr/0016-web-bff-authentication.md`: support hand-off note (`handoffCode` comes from the BFF).
