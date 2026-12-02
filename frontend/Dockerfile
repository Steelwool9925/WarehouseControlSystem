# syntax=docker/dockerfile:1.7
#
# Build context is this directory:
#
#   docker build -t warehouse-control-web frontend/
#
# Bases are pinned by digest for the same reason as the API image: a tag moves, so a tag-pinned
# build is not the build that was scanned. Dependabot raises the digest when upstream publishes.

# ---------------------------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------------------------
FROM node:24-alpine@sha256:da569d43a16b0fb87cfd57abdbf55e8bf7175a19683ebca4328bbddb68061a4c AS build

WORKDIR /src

# Manifests first, so `npm ci` is re-run only when dependencies change rather than on every
# source edit.
COPY package.json package-lock.json ./

# `ci` rather than `install`: it installs exactly the lockfile and fails if the lockfile and
# package.json disagree, so a build cannot quietly resolve a different dependency tree than
# the one that was committed and tested.
RUN --mount=type=cache,target=/root/.npm,sharing=locked \
    npm ci

COPY . .

RUN npm run build

# ---------------------------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------------------------
# nginx-unprivileged rather than nginx: it runs as UID 101 and listens on 8080 out of the box,
# so there is no root master process and no privileged port. The stock nginx image starts as
# root to bind port 80 and only then drops privileges for its workers.
FROM nginxinc/nginx-unprivileged:1.31-alpine@sha256:b5047b9b76845eac124358373c6852377c52e4b05834a47647e955dd91cb8f1e AS runtime

LABEL org.opencontainers.image.title="warehouse-control-web" \
      org.opencontainers.image.description="Warehouse control room UI" \
      org.opencontainers.image.source="https://github.com/Steelwool9925/WarehouseControlSystem" \
      org.opencontainers.image.licenses="MIT"

# Where /api/ is proxied. Overridden per environment; the default matches the service name the
# Compose stack and the Helm chart both use.
ENV API_UPSTREAM=http://api:8080

# Empty means same-origin, which is what this container serves. See docker-entrypoint.sh.
ENV API_BASE_URL=""

USER root

# The base image's digest is pinned above and Alpine hasn't re-published that tag since, but
# Alpine's package repo for the same release branch keeps shipping security patches on its own
# schedule. Upgrading here picks those up at build time without waiting on a new base image.
RUN apk --no-cache upgrade

COPY nginx.conf /etc/nginx/templates/default.conf.template
COPY docker-entrypoint.sh /docker-entrypoint.d/40-runtime-config.sh

COPY --from=build /src/dist /usr/share/nginx/html

# The entrypoint rewrites config.js as UID 101, so the document root has to belong to that
# user. Everything else stays read-only to the server process.
RUN chmod +x /docker-entrypoint.d/40-runtime-config.sh \
    && chown -R 101:101 /usr/share/nginx/html

USER 101

EXPOSE 8080

# Alpine's wget is already in this image, so unlike the API there is nothing to add. The route
# is nginx's own, not a proxied one — see nginx.conf.
HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=3 \
    CMD wget --quiet --spider --tries=1 http://127.0.0.1:8080/healthz || exit 1
