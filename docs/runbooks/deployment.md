# Deploying HomeBell

One deployment per country (ADR-0012): Saudi Arabia (`ksa`, hosted in KSA) and India (`india`, hosted in
India). Each has its own PostgreSQL 17, Redis 7, API and web apps. No data crosses regions.

## Images

Built by `.github/workflows/release.yml` on a `v*` tag (or by hand from the Actions tab), pushed to
`ghcr.io/<owner>/`:

| Image                            | Per region | Port | Health                                 |
| -------------------------------- | ---------- | ---- | -------------------------------------- |
| `homebell-api`                   | no         | 8080 | `/health/live`, `/health/ready`        |
| `homebell-web-school-<region>`   | yes        | 3000 | `GET /` answers (a redirect is normal) |
| `homebell-web-platform-<region>` | yes        | 3000 | `GET /` answers (a redirect is normal) |
| `homebell-web-display-<region>`  | yes        | 3000 | `GET /` answers                        |

Web images are per region because `NEXT_PUBLIC_*` values are compiled into the browser code. Set them as
variables of the GitHub Environment `ksa` / `india` (see the comment at the top of `release.yml`).

Tag only commits on `main` that passed CI: the release workflow builds images but runs no tests. If the
GHCR packages are private, each host pulling them needs a token with `read:packages`.

Local build: `docker build -f infra/docker/api.Dockerfile -t homebell-api backend` and
`docker build -f infra/docker/web.Dockerfile --build-arg APP=web-school -t homebell-web-school .`

## Rollout order (every release)

1. **Migrate** with the new API image, once, before anything else:
   `docker run --rm <env> homebell-api:<version> --migrate`. It runs as the database owner role, applies
   every module's migrations, creates the application role if missing and refreshes its grants, then exits.
   Rule: keep migrations additive (no dropped or renamed columns in the same release), so the old API keeps
   working against the new schema while it is replaced.
2. **API**: roll out the new image. The load balancer sends traffic only when `/health/ready` is 200
   (database and Redis reachable).
3. **Web apps**: roll out the three web images.

Rollback: redeploy the previous images. Do not roll back migrations.

First start of a new region only: `docker run --rm <env> homebell-api:<version> --invite-owner <email> "<name>"`
emails the first platform super admin an invitation. It refuses once any super admin exists.

Staging for UAT runs from `infra/staging/` on one server: see [staging.md](staging.md).

## Instances

Run **one API instance and one instance of each web app per region** for the pilot:

- The auth rate limit (20 requests per minute per IP) is counted in each API instance's memory.
- The support hand-off code ("View as school") is single use only within one web-platform process.

Realtime (SignalR) already uses Redis as a backplane, and the Data Protection key ring is in PostgreSQL,
so more API instances work otherwise.

## Logs

Containers log to stdout (Info and up); collect them there. The log files under `/tmp/homebell-logs` are
lost on every restart, which is fine: the audit trail is the `audit.audit_log` table, not a file.

## API configuration (environment variables)

`__` separates sections, e.g. `ConnectionStrings__Database`. Never put these in images or the repository.

| Setting                                                                        | Notes                                                                                                                                                                       |
| ------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ConnectionStrings__Database`                                                  | Application role (no ownership, no BYPASSRLS). Needs Username and Password                                                                                                  |
| `ConnectionStrings__DatabaseOwner`                                             | Owner role. Only the `--migrate` run needs it; leave it out of the long-running API                                                                                         |
| `ConnectionStrings__Redis`                                                     | Use a Redis with persistence (sessions revocation list, idempotency, realtime tickets)                                                                                      |
| `Auth__SigningKeyPem`                                                          | ECDSA P-256 private key (PEM). Required outside Development. Same value on every instance                                                                                   |
| `Auth__Issuer`, `Auth__Audience`                                               | Defaults `https://api.homebell.app`, `homebell-api`                                                                                                                         |
| `Otp__HashKey`                                                                 | Base64, at least 32 random bytes (`openssl rand -base64 32`). Required; the API refuses to start if it is not base64. Never change it: OTP limits and school codes use it   |
| `GuardianSignIn__Method`                                                       | `school_code` (the default): parents sign in with codes from the school. `otp` only once an SMS gateway is set up (`Sms__Provider`). Another value stops the API at startup |
| `GuardianSignIn__LinkBase`                                                     | Link in QR codes and letters (default `https://homebell.app/sign-in#`)                                                                                                      |
| `RateLimits__SignInCodePerIpPer10Minutes`                                      | School-code tries per address (default 300). A large school behind one address may need more on code day                                                                    |
| `Otp__AllowedCountryCodes__0` …                                                | **Must be set**: the default is `+1` only. KSA: `+966`; India: `+91`                                                                                                        |
| `Otp__DailyGlobalBudget`                                                       | SMS circuit breaker for the region (default 10 000 per UTC day)                                                                                                             |
| `Dismissal__DisplayOrigins__0` …                                               | The display app's public origin (CORS)                                                                                                                                      |
| `ForwardedHeaders__KnownProxies__0` / `KnownNetworks__0`                       | The load balancer's address or private subnet. Never `0.0.0.0/0`. Without it every client shares one IP for rate limits (startup warning)                                   |
| `Telemetry__OtlpEndpoint`, `Telemetry__Region`                                 | Optional OpenTelemetry export                                                                                                                                               |
| `Billing__GooglePlay__*`, `Billing__AppStore__*`, `Billing__DisplayPriceMinor` | Store purchases (see `docs/OVERNIGHT-2026-11-29.md`)                                                                                                                        |
| `Notifications__Push__*`                                                       | Push outbox worker and push providers (see [Push](#push) below)                                                                                                             |
| `Smtp__Host`, `Smtp__Port`, `Smtp__From`                                       | Email relay for staff invitations and password resets. Defaults point at local Mailpit                                                                                      |
| `Smtp__EnableSsl`, `Smtp__Username`, `Smtp__Password`                          | STARTTLS (usually port 587) and the relay login. Implicit TLS on port 465 is not supported                                                                                  |
| `Smtp__OtpDelivery`                                                            | **Set to `none`**. The default `smtp` is the development stand-in that emails login codes to Mailpit                                                                        |
| `StaffAuth__SchoolWebBaseUrl`, `StaffAuth__PlatformWebBaseUrl`                 | **Must be set**: public URLs of the school portal and the owner panel, used in invitation and password-reset links. The defaults are `localhost`                            |

**Never run a shared server with `ASPNETCORE_ENVIRONMENT=Development`**: it uses a fixed OTP code, the
store simulator and a local key ring. The image defaults to `Production`.

### SMS

> The team no longer wants STC or Jio; school codes are proposed instead
> ([plan](../architecture/14-school-codes-plan.md), ADR-0021). This section applies only if SMS is used.

`Sms__Provider` picks the region's gateway (an `ISmsGateway` with that name). Empty: OTP sends fail with
`OTP_TEMPORARILY_UNAVAILABLE`. An unknown name stops the API at startup.

| Setting                                           | Notes                                                                                                                                                                                                                         |
| ------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Sms__Provider`                                   | KSA: `stc`, India: `jio` (once those adapters exist)                                                                                                                                                                          |
| `Sms__SenderId`                                   | Registered sender name (KSA) / DLT header (India)                                                                                                                                                                             |
| `Sms__Templates__<purpose>__Text`, `__TemplateId` | `{code}` is the OTP, `{school}` the school name. India needs the exact DLT-approved text and its template ID. Purposes: `default`, `welcome`, `login`, `invitation_redeem`, `device_transfer`, `suspicious_login`, `recovery` |
| `Sms__MaxAttempts`, `Sms__AttemptTimeoutSeconds`  | Defaults 2 and 8. Only timeouts, provider 5xx and throttling are retried                                                                                                                                                      |

A failed send still counts toward the guardian's limit of 3 codes per 15 minutes (the challenge is saved
before the SMS goes out). A retried attempt that had in fact been delivered sends the same code twice:
harmless, but it costs one extra SMS. A failed welcome message can be retried at once (the 24-hour limit
applies only to sent ones).

### Push

Pushes go out from the push outbox (in-app notifications). Each provider is switched on by its own settings:
without them, those pushes are only logged (ids and type, never titles, bodies or tokens). Android and iOS can
go live separately. Credentials go only in the server `.env` and GitHub secrets, never in the repository. A
partial or unreadable provider setting stops the API at startup.

| Setting                                                                 | Notes                                                                                                                                                                                                    |
| ----------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Notifications__Push__WorkerEnabled`                                    | Default `true`. Runs the outbox worker in this process                                                                                                                                                   |
| `Notifications__Push__SweepSeconds`, `__BatchSize`                      | Defaults 3 and 100                                                                                                                                                                                       |
| `Notifications__Push__MaxAgeMinutes`                                    | Default 30. Older notifications are not pushed; also the FCM TTL and the APNs expiration                                                                                                                 |
| `Notifications__Push__Fcm__ServiceAccountJson`                          | Android (`fcm` tokens). The Firebase service account key file: base64 of the whole JSON file (`base64 -w0 key.json`) or the JSON on one line. Needs the Firebase Cloud Messaging API (V1) on the project |
| `Notifications__Push__Fcm__ServiceAccountFile`                          | Or a path to that file (a mounted secret)                                                                                                                                                                |
| `Notifications__Push__Apns__PrivateKey`                                 | iOS (`apns` tokens). The APNs auth key (.p8): base64 of the file (`base64 -w0 AuthKey_XXXX.p8`) or its PEM text with newlines written as `\n`                                                            |
| `Notifications__Push__Apns__PrivateKeyFile`                             | Or a path to the .p8 file                                                                                                                                                                                |
| `Notifications__Push__Apns__KeyId`, `Notifications__Push__Apns__TeamId` | The key's 10-character Key ID and the Apple Team ID. Both required with the key                                                                                                                          |
| `Notifications__Push__Apns__BundleId`                                   | Default `com.neuxplus.homebell.uat` (the apns-topic). Set it for the production app id                                                                                                                   |
| `Notifications__Push__Apns__Production`                                 | Default `true` (api.push.apple.com): EAS internal, TestFlight and store builds. `false` (sandbox) only for development builds                                                                            |

**APNs environment must match the build.** A device token from a development build sent to production (or the
reverse) gets `BadDeviceToken`, and the server then deletes that registration as invalid. The app registers
again at its next sign-in.

Tokens the provider reports as gone (FCM `UNREGISTERED` or a bad token; APNs 410, `BadDeviceToken`,
`DeviceTokenNotForTopic`) are deleted. Other failures (quota, 5xx, a payload error) leave the registration;
that push is not retried (the in-app notification remains). A phone's registration belongs to the account
that registered it last, and it is removed when that phone's session is revoked (logout, device transfer,
admin revoke, account deactivation).

### Not available yet

- **SMS adapters**: the sending pipeline (templates, retries, masked logging) exists, but no STC or Jio
  adapter does. Until one is added, guardians cannot sign in.
- **Push credentials**: the FCM and APNs senders exist but need the Firebase service account and the APNs
  key (see [Push](#push)); until then pushes are only logged.

## Web app configuration

| App          | Runtime environment (server only)                                              |
| ------------ | ------------------------------------------------------------------------------ |
| web-school   | `HB_API_BASE_URL` (internal API URL), `HB_SESSION_SECRET`, `HB_HANDOFF_SECRET` |
| web-platform | same three; `HB_HANDOFF_SECRET` must equal web-school's                        |
| web-display  | none (the browser calls the API directly)                                      |

Secrets: at least 32 random characters each, different per region. The web apps must sit behind a proxy
that sets `X-Forwarded-For`; the BFF passes only the rightmost entry to the API.

## Data that must never be deleted

- `identity.data_protection_key`: the Data Protection key ring. Staff TOTP secrets are encrypted with
  these keys; losing a row locks those staff out of two-step sign-in. Include it in backups. The keys are
  stored unencrypted, so a database dump exposes them together with the secrets they protect; encrypting
  them with a certificate is open work.

## Backups

PostgreSQL point-in-time recovery in the same country, tested restores, and the key table above in every
backup. Redis holds short-lived data only, but it includes the list of revoked sessions: if Redis loses
it, a session revoked in the last 10 minutes keeps working until its access token expires.
