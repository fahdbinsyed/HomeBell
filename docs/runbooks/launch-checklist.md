# Launch checklist (what is left before the pilots)

For a developer picking up HomeBell. Status as of 2026-11-29, branch `phases-3-8-server` (PR #1).
Pilots: Saudi Arabia (`ksa`, hosted in KSA, sign-in method: item 1) and India (`india`, hosted in India, sign-in method: item 1).

Read first: `docs/architecture/00-overview.md`, `docs/runbooks/deployment.md`,
`docs/OVERNIGHT-2026-11-29.md` (what was built and what is known to be open).

**The code works end to end with simulators.** What is missing is mostly accounts, keys and contracts that
only the business can provide, plus the adapters that use them. Each item below says what you need,
where it goes in the code, and when it is done.

## Must have before any real user

### 1. SMS adapters (STC, Jio) — blocks guardian sign-in

> December 2026: the team no longer wants STC or Jio. Proposed replacement: school codes
> ([plan](../architecture/14-school-codes-plan.md), ADR-0021). The server,
> school portal and parent app are built (set `GuardianSignIn__Method=school_code` in both regions). Nothing has run on a
> real phone yet: scan, letter link, invitation approval and move QR must pass on Android and iPhone first. The stores'
> reviewers also need a sign-in code that works during the review. Steps: [pilot guide](pilot-school-codes.md).

Without them, every OTP send returns `OTP_TEMPORARILY_UNAVAILABLE` and no guardian can sign in.

- **Needed from the business**, for each provider: the signed contract, the send API documentation
  (endpoint, authentication, request/response, error codes), the registered sender name, a sandbox or
  test account if one exists. India also needs DLT registration: the header (sender ID) and every content
  template with its template ID and exact approved text.
- **Code**: write one `ISmsGateway` per provider (`Name` = `stc` / `jio`) next to
  `backend/src/Modules/Identity/HomeBell.Modules.Identity.Infrastructure/Sms.cs` and register it in
  `IdentityModule`. Throw `SmsTransientException` for timeouts, 5xx and throttling; any other exception
  for permanent rejections. Templates, retries, masked logging and the generic error already exist
  (`SmsOtpSender`, tests in `SmsOtpSenderTests`).
- **Config** per region: `Sms__Provider`, `Sms__SenderId`, `Sms__Templates__<purpose>__Text` /
  `__TemplateId`, plus the provider's credentials (environment variables, never the repository).
- **Done when**: a real phone in each country receives the login code, the invitation code and the
  welcome message, and a wrong number or a provider outage gives the app the generic error.

### 2. Production settings and hosting for each region

- **Needed from the business**: the hosting provider and region for KSA and for India (data must stay in
  the country), PostgreSQL 17 and Redis 7 instances, a load balancer, domain names and TLS certificates,
  an SMTP relay for staff email (password reset, staff invitations).
- **Generate per region** (never reuse between regions, never commit): `Auth__SigningKeyPem` (ECDSA P-256),
  `Otp__HashKey` (base64, 32 bytes; never change after launch), `HB_SESSION_SECRET` (web-school and
  web-platform), `HB_HANDOFF_SECRET` (same value in both web apps), database passwords for the owner and
  application roles.
- **Set**: everything in the "API configuration" table of `docs/runbooks/deployment.md`. Easy to miss:
  `Otp__AllowedCountryCodes` (default is `+1` only: KSA `+966`, India `+91`), `Dismissal__DisplayOrigins`,
  `ForwardedHeaders__KnownProxies` / `KnownNetworks`.
- **GitHub**: create Environments `ksa` and `india` with `NEXT_PUBLIC_HB_API_BASE_URL`,
  `NEXT_PUBLIC_SCHOOL_APP_URL`, `NEXT_PUBLIC_DISPLAY_APP_URL`. The release workflow refuses to build
  without them.
- **Not done yet in code**: an actual deploy step (it depends on the host), dashboards and alerts on the
  OpenTelemetry data, a backup and restore test.
- **Done when**: a `v*` tag publishes the images, a deploy runs `--migrate` and then the API and web apps,
  `/health/ready` is 200, and a restore from backup has been tried once.

### 3. Real Android and iOS device runs

The guardian app has only run in simulators and with mocks for store and push.

- **Needed from the business**: an Apple Developer account (organisation), a Google Play Console account,
  test phones (at least one Android and one iPhone per country, on local carriers).
- **Code / build**: EAS builds (`apps/mobile-guardian/eas.json`). The `production` profile has
  `EXPO_PUBLIC_HB_API_MODE=real` but no `EXPO_PUBLIC_HB_API_BASE_URL`; see the decision "One app, two
  regions" below. Universal links need `apple-app-site-association` and `assetlinks.json` served on
  `homebell.app` (`app.json` already declares `applinks:homebell.app`), for `/invite` and `/sign-in`, and a page at
  `/sign-in` that says how to install the app, for people who scan without it.
- **Run**: the Maestro flows in `apps/mobile-guardian/e2e/` (sign-in and pickup, invitation, device
  conflict) on real phones against a staging API; then the manual checks in Phase 4 of
  `docs/architecture/12-delivery-phases.md` (location rule, background and lock screen, poor network).
  With school codes, the SMS sign-in flows do not apply: run the real-phone checks in the
  [pilot guide](pilot-school-codes.md).
- **Done when**: every flow passes on both platforms in both countries, against staging.

## Needed for paid seats

### 4. Store accounts and products (Google Play, App Store)

Today purchases work only with the simulator (Development and Testing). In production Google Play
verification fails closed, and App Store verification has never run against Apple's sandbox.

- **Needed from the business**: the store accounts above, the in-app product (one extra guardian seat for
  the current term) created and approved in both stores, the price (item 6), a Google Cloud service
  account with Play Developer API access, a Pub/Sub topic for Real-time Developer Notifications, an App
  Store Server Notifications V2 URL, sandbox/licence testers.
- **Backend**: implement `GooglePlayBillingProvider` in
  `backend/src/Modules/Billing/HomeBell.Modules.Billing.Infrastructure/Stores.cs` (call the Play Developer
  API with the service account; today it always refuses). Try `AppStoreBillingProvider` against the
  sandbox. Revocation (OCSP) of Apple certificates is not checked yet. Config: `Billing__GooglePlay__*`,
  `Billing__AppStore__*`, `Billing__DisplayPriceMinor`.
- **Mobile**: `apps/mobile-guardian/src/platform/billing/index.ios.ts` and `index.android.ts` still use the
  mock sheet. Replace them with a real store library (StoreKit 2 / Play Billing through an Expo-compatible
  in-app purchase library). That needs an EAS development build; Expo Go cannot do purchases.
- **Done when**: a sandbox purchase on each platform grants one seat, and a refund in the store voids the
  seat and ends the delegate's access (the webhook handling exists and is tested with the simulator).

### 5. Push notifications (Firebase / FCM)

Notifications are queued in an outbox and shown in the app while it is open (realtime), but nothing
reaches a phone that is closed.

- **Needed from the business**: a Firebase project, its service account key, the APNs authentication key
  from the Apple account (uploaded to Firebase for iOS).
- **Backend**: an FCM `IPushSender` in
  `backend/src/Modules/Notifications/HomeBell.Modules.Notifications.Infrastructure/Push.cs`; only
  `LoggingPushSender` exists. The worker, claiming and dead-token handling are done.
- **Mobile**: `apps/mobile-guardian/src/platform/push.ts` is a mock that returns a fake token. Replace it
  with `expo-notifications` (already a dependency), register the token with the API, handle taps (deep
  link to the pickup). Needs `google-services.json` / the iOS push entitlement in the EAS build.
- **Done when**: a guardian with the app closed gets "sent out", "reminder" and "access ended" pushes, and
  tapping one opens the right screen; the old phone is signed out by push after a device transfer.

## Decisions the business must make

### 6. Seat price

The app shows `Billing__DisplayPriceMinor`; the store charges the price set on the product. Decide the
price per country (SAR, INR) and keep the two in step.

### 7. Per-school SMS budget

Each school has an `otp.daily_budget` limit that is shown but not enforced. Decide whether to enforce it,
and what happens to a guardian who belongs to two schools when only one is over budget. The global
per-region breaker (`Otp__DailyGlobalBudget`) is enforced.

### 8. One app, two regions

The guardian app takes one API address at build time, but each country has its own API. Choose either
two store listings (one per country), or one app that picks the API from the phone number's country code
(+966 → KSA, +91 → India) before sign-in. The second needs a small client change and a decision for
numbers from other countries.

## Should do before scaling past the pilot

- **Encrypt the Data Protection key ring** (`identity.data_protection_key`) with a certificate. Today a
  database dump exposes the keys together with the staff TOTP secrets they protect.
- **Load test** the pickup queue (end of school day: many requests in a few minutes) against the Docker
  images; size the API and database from it.
- **More than one instance**: the auth rate limiter is per instance (in memory) and the support hand-off
  code is single use only per web process. Move both to Redis before running several instances.
- **Readiness checklist** from Phase 7 of `docs/architecture/12-delivery-phases.md`: alerts, on-call,
  incident and data-request runbooks, privacy policy and terms per country.

## Order that unblocks the most

1. Production settings and hosting (2) and guardian sign-in (1) in parallel: nothing can be tried with
   real people before both. With school codes, follow [the pilot guide](pilot-school-codes.md): new app
   build, `homebell.app` link files, real-phone runs, then 5 to 10 older parents per school.
2. Device runs (3) as soon as a staging API exists.
3. Push (5), then store purchases (4, 6): the pilot can start with school-granted seats only.
4. Decisions 7 and 8 before the second country goes live.

## Where things are

| Area               | Location                                                                                                   |
| ------------------ | ---------------------------------------------------------------------------------------------------------- |
| API contract       | `packages/contracts/openapi`, changelog `packages/contracts/CHANGELOG.md`                                  |
| Backend modules    | `backend/src/Modules/*` (Identity, Schools, Guardians, Dismissal, Billing, Notifications, Platform, Audit) |
| Web apps           | `apps/web-school` (3000), `apps/web-platform` (3001), `apps/web-display` (3002)                            |
| Guardian app       | `apps/mobile-guardian` (Expo)                                                                              |
| Tests              | `backend/tests/HomeBell.IntegrationTests` (Testcontainers), `pnpm test`                                    |
| Images and release | `infra/docker`, `.github/workflows/release.yml`                                                            |
| Local setup        | `infra/docker-compose.yml`, `README.md`                                                                    |
