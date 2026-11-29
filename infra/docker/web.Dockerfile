# HomeBell web app image (web-school, web-platform or web-display). Build context: repository root.
#   docker build -f infra/docker/web.Dockerfile --build-arg APP=web-school -t homebell-web-school .
# NEXT_PUBLIC_* values are compiled into the browser bundle, so they are build arguments and each region
# gets its own image. Server-only values (HB_API_BASE_URL, HB_SESSION_SECRET, HB_HANDOFF_SECRET) are
# environment variables at run time and are never baked in.

ARG NODE_VERSION=22

FROM node:${NODE_VERSION}-alpine AS build
ARG APP
RUN test -n "$APP" && corepack enable
WORKDIR /repo
COPY . .
RUN pnpm install --frozen-lockfile --filter "@homebell/${APP}..."
ARG NEXT_PUBLIC_HB_API_MODE=real
ARG NEXT_PUBLIC_HB_API_BASE_URL=
ARG NEXT_PUBLIC_SCHOOL_APP_URL=
ARG NEXT_PUBLIC_DISPLAY_APP_URL=
ENV NEXT_TELEMETRY_DISABLED=1 \
    NEXT_PUBLIC_HB_API_MODE=${NEXT_PUBLIC_HB_API_MODE} \
    NEXT_PUBLIC_HB_API_BASE_URL=${NEXT_PUBLIC_HB_API_BASE_URL} \
    NEXT_PUBLIC_SCHOOL_APP_URL=${NEXT_PUBLIC_SCHOOL_APP_URL} \
    NEXT_PUBLIC_DISPLAY_APP_URL=${NEXT_PUBLIC_DISPLAY_APP_URL}
RUN pnpm --filter "@homebell/${APP}" build

FROM node:${NODE_VERSION}-alpine AS run
ARG APP
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    PORT=3000 \
    HOSTNAME=0.0.0.0
WORKDIR /app
COPY --from=build --chown=node:node /repo/apps/${APP}/.next/standalone ./
COPY --from=build --chown=node:node /repo/apps/${APP}/.next/static ./apps/${APP}/.next/static
WORKDIR /app/apps/${APP}
USER node
EXPOSE 3000
CMD ["node", "server.js"]
