# ADR-0020: Phase 3 bridge — mock vs real gaps

- **Status**: Accepted (living record; update as gaps close)
- **Date**: 2026-11-28
- **Deciders**: architecture

## Context

Phase 3 connects the web apps and the guardian app to the real .NET API. In Phase 1 every app ran on
the in-browser/in-app mock (ADR-0018). This ADR records where real behaviour differs from the mock,
what was decided, and what is still open.

## Decisions

1. **One switch per app, not per module.** `NEXT_PUBLIC_HB_API_MODE=real` (web) and
   `EXPO_PUBLIC_HB_API_MODE=real` (guardian app) move a whole app to the real API. Mock and real data
   have different ids, so mixing modules in one app would show inconsistent screens. This is how the
   phase plan's "each module switched behind configuration" is met. Modules the backend does not serve
   yet return 404 in real mode (list below).
2. **Web BFF** (ADR-0016), implemented in `packages/web-core/src/bff` and mounted at
   `apps/web-{school,platform}/src/app/api/hb/[...path]/route.ts`:
   - Token pair in an AES-GCM encrypted, httpOnly cookie `__Host-hb_<app>_session` (one name per app,
     since apps share `localhost` in development). Key from `HB_SESSION_SECRET`.
   - `tokens` in `/v1/auth/*` responses are captured and blanked before the browser sees them.
     `tokens` in support-session responses are blanked too.
   - Refresh happens in the BFF, 30 s before access-token expiry or after `TOKEN_EXPIRED`. It is
     single-flight per refresh token, so parallel requests never replay a rotated token, which would
     trip reuse detection and revoke the session. Verified: 8 parallel requests caused 1 refresh.
   - CSRF: double-submit cookie `__Host-hb_<app>_csrf` plus `X-CSRF-Token` on mutating requests.
     `GET /api/hb/csrf` issues the cookie before the first sign-in. Requests with a foreign `Origin`
     are rejected.
   - Client IP: only the rightmost `X-Forwarded-For` entry is forwarded. Next.js keeps a
     browser-supplied header as is, so earlier entries can be forged.
3. **Invitation links** now point at the page the web app has: `/accept-invitation?token=`
   (was `/invite/staff`).
4. **`ITenantContext.Scope(tenantId)` suspends cross-tenant mode.** Platform requests run
   cross-tenant, and per-tenant reads inside `Scope` were counting every tenant (a new school showed
   2 active guardians). Covered by `PlatformTenantTests`.

5. **Phase 4 realtime (2026-11-29).** One transition engine (`PickupEngine`) writes state, history, the
   next queue seq (row-locked upsert), a `queue_event` row, audit and in-app notifications in one
   transaction; realtime messages are buffered and sent after commit. One open request per student per
   day is a partial unique index (`ux_pickup_one_open`). Hubs: `/hubs/queue` (staff, single-use 60 s
   ticket from `POST /v1/auth/realtime-tickets` via the BFF), `/hubs/display` (display token),
   `/hubs/guardian` (guardian JWT in `access_token`). Clients connect with WebSockets and
   `skipNegotiation`, reconnect with back-off and catch up over HTTP (`/queue/events`,
   `/display/feed/events`; more than 500 missed events → 410 and a full reload). Redis backplane when
   `ConnectionStrings:Redis` is set. A background sweep (`FOR UPDATE SKIP LOCKED`) sends the sent-out
   reminder, moves overdue sent-out requests and end-of-day leftovers to `exception`.

## Open gaps

| Gap                                                                                                                                                   | Where it closes                                                                                                                                                                                              |
| ----------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Live queue (`/queue`), pickup actions, display screens (`/displays`, pairing, TV feed): no backend endpoints yet, so real mode returns 404            | **Closed** (Phase 4) — Dismissal module serves them; see decision 5                                                                                                                                          |
| Reports (`/reports/*`): no backend endpoints                                                                                                          | **Closed** (2026-11-29) except `device-transfers` (Phase 6); `usage.otpSent` is always 0 until SMS sends are logged per school (Phase 7)                                                                     |
| Display app has no BFF. It holds a display token (ADR-0013); in real mode it needs a thin proxy or CORS                                               | **Closed** (Phase 4) — CORS policy `display-app` on `/v1/display/*` (`Dismissal:DisplayOrigins`)                                                                                                             |
| Platform → school support hand-off: real tokens are blanked, so the school app cannot take over the support session yet                               | **Closed** (2026-11-29) — the platform BFF adds a sealed one-time `handoffCode` (AES-GCM, 60 s); the school app redeems it at `/support`. Single use is per BFF process (needs Redis with several instances) |
| Staff password reset: the e-mail links to `/reset-password`, but neither web app had that page                                                        | **Closed** — `/forgot-password` and `/reset-password` added to both apps (verified against the real API)                                                                                                     |
| Single-flight refresh is per process. Several BFF instances need a shared lock (Redis)                                                                | Before production (Phase 7)                                                                                                                                                                                  |
| Backend `ForwardedHeaders` trusts loopback only. Production needs `KnownProxies`/`KnownNetworks` for the BFF and the load balancer                    | Phase 7 deployment                                                                                                                                                                                           |
| `Origin` check assumes the public origin equals the request URL origin. Behind a reverse proxy, configure the public origin                           | Phase 7 deployment                                                                                                                                                                                           |
| Guardian app on the Android emulator: Expo Go 58.0.6 crashes at start-up (`EventEmitter` of undefined) before app code runs                           | Test on a physical Android phone, or a dev build                                                                                                                                                             |
| iOS (Keychain, one-time-code autofill, E2E): no Mac or iPhone yet                                                                                     | When hardware is available                                                                                                                                                                                   |
| Real SMS (STC in Saudi Arabia, Jio in India): dev sends codes to Mailpit; production fails closed until a provider is configured                      | After contracts and sender-ID/DLT registration                                                                                                                                                               |
| Contract drift check in CI: no CI exists yet                                                                                                          | **Closed** — `.github/workflows/ci.yml` (`contracts:check`, typecheck, tests, backend tests) plus `ContractCoverageTests`; not run on GitHub yet                                                             |
| Phase 4: one-time guardian access does not expire on acknowledgment yet                                                                               | Phase 5 (with seats/invitations)                                                                                                                                                                             |
| Phase 4: the queue "stale" flag is computed on read; no event is sent when a request becomes stale, so open boards update on the next event or reload | Later Phase 4 slice                                                                                                                                                                                          |
| Phase 4: `queue.reset` at local midnight is not emitted; boards switch day on reload                                                                  | Later Phase 4 slice                                                                                                                                                                                          |
| Phase 4: `SubscribeClasses` is accepted but ignored; class filtering happens in the client                                                            | When per-class groups are needed (large schools)                                                                                                                                                             |
| Phase 4: guardian alerts are in-app notifications plus the guardian hub; no push delivery                                                             | Phase 7 (FCM)                                                                                                                                                                                                |
| Phase 4: realtime is sent after commit from memory; a crash between commit and send loses the live message (clients recover on catch-up)              | Accepted; transactional outbox if it shows in load tests                                                                                                                                                     |
| Phase 4: the display pairing token waits in plain text in `pairing_session` for at most 10 minutes until the TV collects it                           | Accepted (short-lived, single read)                                                                                                                                                                          |
| Phase 4: the guardian hub (`[Authorize]`, JWT) trusts the token's device (`did`) claim; it does not re-check the device on connect                    | Phase 6 (device transfer revokes sessions)                                                                                                                                                                   |
| Phase 4: `Dismissal:PublicApiBaseUrl` and `Dismissal:DisplayOrigins` must be set per environment (sa-central, in-west)                                | Phase 7 deployment                                                                                                                                                                                           |
| Phase 4: background/foreground reconnect on Android and iOS and the multi-school load test are not verified                                           | Device testing / Phase 7 load test                                                                                                                                                                           |

## Consequences

- To run real mode locally: start `infra/docker-compose.yml`, run the API (port 5080), copy
  `apps/web-*/.env.example` to `.env.local` with a random `HB_SESSION_SECRET`, and start the
  `web-school-real` / `web-platform-real` launch configurations. The owner's dev TOTP code comes from
  `node scripts/dev-totp.mjs`.
- Display app: copy `apps/web-display/.env.example` to `.env.local` (`NEXT_PUBLIC_HB_API_BASE_URL`
  must be a public API origin listed in `Dismissal:DisplayOrigins`).
- Guardian app: `EXPO_PUBLIC_HB_API_MODE=real` and `EXPO_PUBLIC_HB_API_BASE_URL` (for example
  `http://localhost:5080` with `adb reverse tcp:5080 tcp:5080` over USB).
