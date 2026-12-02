# syntax=docker/dockerfile:1.7
#
# Build context is `backend/`, not this directory, so the solution's other project is visible
# and `.dockerignore` can be written once for the whole backend:
#
#   docker build -f WarehouseControl.Api/Dockerfile -t warehouse-control-api backend/
#
# Bases are pinned by digest rather than by tag. A tag is a moving pointer, so a tag-pinned
# build is not reproducible and a rebuilt image can differ from the one that was scanned.
# Dependabot opens a pull request when a digest moves, which is the part that keeps pinning
# from simply going stale.

# ---------------------------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS build

ARG TARGETARCH
WORKDIR /src

# Project files first, on their own layer. Restore then re-runs only when a dependency actually
# changes, not on every source edit — which is most edits.
COPY WarehouseControl.Api/WarehouseControl.Api.csproj WarehouseControl.Api/

# The package cache is a cache mount, so it survives between builds without ending up in a
# layer. Restoring into an image layer would bake several hundred megabytes of packages into
# the build stage for no benefit.
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore WarehouseControl.Api/WarehouseControl.Api.csproj \
    --arch "${TARGETARCH:-amd64}"

COPY WarehouseControl.Api/ WarehouseControl.Api/

RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet publish WarehouseControl.Api/WarehouseControl.Api.csproj \
    --configuration Release \
    --arch "${TARGETARCH:-amd64}" \
    --no-restore \
    --output /publish

# ---------------------------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------------------------
# Chiselled: no shell, no package manager, no utilities. Roughly a tenth the package count of
# the full runtime image, and nothing for code execution to escalate with. The cost is that
# there is no `curl` for a health check, which is why the application probes itself — see
# Diagnostics/HealthProbeCommand.cs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:9ff147edbb811d8943cef69d05ede5b54f1420e90e3485e2a09150b7ebc0a832 AS runtime

LABEL org.opencontainers.image.title="warehouse-control-api" \
      org.opencontainers.image.description="Warehouse control simulation API" \
      org.opencontainers.image.source="https://github.com/Steelwool9925/WarehouseControlSystem" \
      org.opencontainers.image.licenses="MIT"

WORKDIR /app
COPY --from=build /publish .

# Bound to a wildcard on an unprivileged port. 8080 rather than 80 because binding below 1024
# would need a capability this container does not have and should not be given.
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080

# The base image already defines this user (UID 1654) and selects it. Repeated explicitly so
# that a reader, and a scanner, can see the container is non-root without resolving the base.
USER $APP_UID

# Re-invokes the entrypoint in probe mode. Interval and retries are sized against the
# simulation's one-second tick: a container gets ~30s to start before a failure counts.
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=3 \
    CMD ["/app/WarehouseControl.Api", "--healthcheck"]

ENTRYPOINT ["/app/WarehouseControl.Api"]
