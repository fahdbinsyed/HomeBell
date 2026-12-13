# Staging for UAT

One staging copy of HomeBell per country, used for user acceptance testing (UAT) with **test data**. It
runs on a single Linux server with Docker, from `infra/staging/`. Production is described in
[deployment.md](deployment.md); its settings table applies here too.

## What runs

| Service        | Image                            | Notes                                                  |
| -------------- | -------------------------------- | ------------------------------------------------------ |
| `postgres`     | `postgres:17-alpine`             | Data in the `pg-data` volume                           |
| `redis`        | `redis:7-alpine`                 | Append-only file in `redis-data`                       |
| `migrate`      | `homebell-api`                   | Runs `--migrate` on every start, then exits            |
| `api`          | `homebell-api`                   | Also runs the background jobs (timeouts, expiry, push) |
| `web-school`   | `homebell-web-school-<target>`   | School portal                                          |
| `web-platform` | `homebell-web-platform-<target>` | Owner panel                                            |
| `web-display`  | `homebell-web-display-<target>`  | TV display                                             |
| `caddy`        | `caddy:2-alpine`                 | HTTPS for the five host names (Let's Encrypt)          |

`<target>` is `ksa-staging` or `india-staging`. Run **one** copy of each service: the background jobs and
the sign-in rate limits are per process.

## One-time setup

### 1. Server

- A Linux server **in the pilot's country** (Saudi data stays in KSA, Indian data in India), 2 vCPU and
  4 GB RAM is enough for UAT, with Docker Engine and the Compose plugin.
- Firewall: open 80 and 443 to everyone and 22 to the deploy runner only. Do not expose 5432 or 6379.
- A deploy user in the `docker` group, with the public half of a new SSH key in `~/.ssh/authorized_keys`.
- If the GHCR packages are private: `docker login ghcr.io` once, as the deploy user, with a token that
  has only `read:packages`.

### 2. DNS

Five names pointing at the server, for example `api.staging.<domain>`, `school.staging.<domain>`,
`admin.staging.<domain>`, `display.staging.<domain>` and `links.staging.<domain>`. The last one
(`HB_LINK_HOST`) carries the sign-in and invitation links that open the UAT app ([uat-app.md](uat-app.md)). Caddy gets the certificates itself once the
names resolve and port 80 is reachable.

### 3. Settings on the server

```sh
mkdir -p ~/homebell-staging && cd ~/homebell-staging
# copy infra/staging/.env.example here as .env, then fill in every value
chmod 600 .env
```

Every secret is new for this environment (commands are in `.env.example`). Keep a copy in the team's
password manager: losing `HB_OTP_HASH_KEY` invalidates every printed school code, and losing
`HB_AUTH_SIGNING_KEY_PEM` signs everyone out.

Email goes through **Resend** (SMTP relay). In Resend, add and verify the sending domain (it shows the DNS
records to add), then create an API key with sending access only. In `.env`:

| Name               | Value                                          |
| ------------------ | ---------------------------------------------- |
| `HB_SMTP_HOST`     | `smtp.resend.com`                              |
| `HB_SMTP_PORT`     | `587`                                          |
| `HB_SMTP_STARTTLS` | `true`                                         |
| `HB_SMTP_USERNAME` | `resend`                                       |
| `HB_SMTP_PASSWORD` | the Resend API key (secret)                    |
| `HB_SMTP_FROM`     | `HomeBell Staging <no-reply@staging.<domain>>` |

`HB_LANGUAGES_ALLOW_DRAFTS`: `false` shows English only. Set `true` only if the UAT should cover the
unreviewed Arabic and Tamil drafts, and tell the testers they are drafts.

### 4. GitHub

Create the Environment (`ksa-staging` or `india-staging`) under Settings → Environments:

| Kind     | Name                          | Value                                                                          |
| -------- | ----------------------------- | ------------------------------------------------------------------------------ |
| Variable | `NEXT_PUBLIC_HB_API_BASE_URL` | `https://` + `HB_API_HOST`                                                     |
| Variable | `NEXT_PUBLIC_SCHOOL_APP_URL`  | `https://` + `HB_SCHOOL_HOST`                                                  |
| Variable | `NEXT_PUBLIC_DISPLAY_APP_URL` | `https://` + `HB_DISPLAY_HOST`                                                 |
| Secret   | `STAGING_SSH_HOST`            | Server address                                                                 |
| Secret   | `STAGING_SSH_USER`            | Deploy user                                                                    |
| Secret   | `STAGING_SSH_KEY`             | Private half of the deploy key                                                 |
| Secret   | `STAGING_SSH_KNOWN_HOSTS`     | Output of `ssh-keyscan <server>`, checked against the server's own fingerprint |

## Deploy

Actions → **Deploy staging** → Run workflow, pick the branch and the target. It builds the four images as
`sha-<commit>`, copies `compose.yml` and `Caddyfile` to the server, sets `HB_VERSION` in `.env`, then
runs `docker compose pull` and `up -d`. Migrations run first; if they fail, the API does not start and the
job fails.

GitHub shows a hand-run workflow only once its file is on the default branch, so **Deploy staging**
appears after this workflow reaches `main` (merge the sign-in codes PR, then the staging PR). Deploy
from `main` after that. An older branch without `--invite-owner` and the first-password fix cannot set
up a new staging copy.

## First start: the platform owner

A new database has no users. Invite the first owner once:

```sh
cd ~/homebell-staging
docker compose run --rm api --invite-owner owner@example.com "Owner Name"
```

The invitation email links to the owner panel. Set a password, sign in, set up the authenticator app,
then create the UAT school and invite its staff from there. The command refuses (exit 1) once any super
admin exists, so it cannot add accounts later.

## Checks

- `curl -fsS https://<HB_API_HOST>/health/ready` returns 200.
- The three web names load in a browser with a valid certificate.
- `docker compose logs -f api` shows `HomeBell API starting (Staging)` and no errors.
- A staff invitation email arrives (check spam the first time and the relay's sending domain records).

## Backups

Staging holds test data only, but a nightly dump avoids rebuilding the UAT school after a mistake:

```sh
# once: mkdir -p ~/backups, then crontab -e (deploy user)
30 1 * * * cd ~/homebell-staging && docker compose exec -T postgres pg_dump -U homebell_owner -Fc homebell > ~/backups/homebell-$(date +\%a).dump
```

Seven files rotate by weekday. Restore: `docker compose exec -T postgres pg_restore -U homebell_owner -d homebell --clean < file`.

## Day to day

| Task                 | Command (in `~/homebell-staging`)                                                           |
| -------------------- | ------------------------------------------------------------------------------------------- |
| Status               | `docker compose ps`                                                                         |
| Logs                 | `docker compose logs -f --tail=200 api`                                                     |
| Roll back            | Set `HB_VERSION` to the previous `sha-…` in `.env`, then `docker compose up -d`             |
| Restart one service  | `docker compose restart web-school`                                                         |
| Wipe and start again | `docker compose down -v` (deletes all staging data), then deploy and invite the owner again |

Migrations are not rolled back; keep them additive (see deployment.md).

## Not covered here

The UAT app builds, the link files and the push keys (Firebase and APNs) are in [uat-app.md](uat-app.md).
Store purchases are not covered; schools can grant guardian seats for UAT.
