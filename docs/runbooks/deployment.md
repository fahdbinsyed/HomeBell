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

| Setting                                                                        | Notes                                                                                                                                                    |
| ------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ConnectionStrings__Database`                                                  | Application role (no ownership, no BYPASSRLS). Needs Username and Password                                                                               |
| `ConnectionStrings__DatabaseOwner`                                             | Owner role. Only the `--migrate` run needs it; leave it out of the long-running API                                                                      |
| `ConnectionStrings__Redis`                                                     | Use a Redis with persistence (sessions revocation list, idempotency, realtime tickets)                                                                   |
| `Auth__SigningKeyPem`                                                          | ECDSA P-256 private key (PEM). Required outside Development. Same value on every instance                                                                |
| `Auth__Issuer`, `Auth__Audience`                                               | Defaults `https://api.homebell.app`, `homebell-api`                                                                                                      |
| `Otp__HashKey`                                                                 | Base64, at least 32 random bytes (`openssl rand -base64 32`). Required; the API refuses to start if it is not base64. Never change it: OTP limits use it |
| `Otp__AllowedCountryCodes__0` …                                                | **Must be set**: the default is `+1` only. KSA: `+966`; India: `+91`                                                                                     |
| `Otp__DailyGlobalBudget`                                                       | SMS circuit breaker for the region (default 10 000 per UTC day)                                                                                          |
| `Dismissal__DisplayOrigins__0` …                                               | The display app's public origin (CORS)                                                                                                                   |
| `ForwardedHeaders__KnownProxies__0` / `KnownNetworks__0`                       | The load balancer's address or private subnet. Never `0.0.0.0/0`. Without it every client shares one IP for rate limits (startup warning)                |
| `Telemetry__OtlpEndpoint`, `Telemetry__Region`                                 | Optional OpenTelemetry export                                                                                                                            |
| `Billing__GooglePlay__*`, `Billing__AppStore__*`, `Billing__DisplayPriceMinor` | Store purchases (see `docs/OVERNIGHT-2026-11-29.md`)                                                                                                     |
| `Notifications__Push__*`                                                       | Push outbox worker                                                                                                                                       |

**Never run a shared server with `ASPNETCORE_ENVIRONMENT=Development`**: it uses a fixed OTP code, the
store simulator and a local key ring. The image defaults to `Production`.

### Not available yet

- **SMS delivery**: no STC or Jio sender exists. Until one does, OTP sends return
  `OTP_TEMPORARILY_UNAVAILABLE` and guardians cannot sign in.
- **Push**: only the logging sender exists (FCM needs the Firebase service account).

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
