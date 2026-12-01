#!/bin/sh
#
# Writes the application's runtime configuration from the environment, so one built image runs
# in every environment. Without this, the API origin would be baked in at `vite build` time and
# each environment would need its own image — which means the artifact that was tested is not
# the artifact that ships.
#
# Installed as /docker-entrypoint.d/40-runtime-config.sh. The nginx base image's entrypoint
# runs every executable script in that directory before starting nginx, and it already handles
# envsubst templating (20-...) and signal forwarding. Replacing that entrypoint to exec nginx
# here would mean reimplementing both, so this hooks into it instead.
#
# 40 puts this after template rendering (20) and before nginx starts.

set -eu

CONFIG_PATH="${RUNTIME_CONFIG_PATH:-/usr/share/nginx/html/config.js}"

# Empty is the correct default, and a deliberate value rather than a missing one: it means
# same-origin, which is what this container serves — nginx reverse-proxies /api/ to the API, so
# the browser never needs an absolute origin. Setting API_BASE_URL is only for the case where
# the API is somewhere else entirely.
API_BASE_URL="${API_BASE_URL-}"

# The value is interpolated into a JavaScript string literal, so anything that could close that
# literal has to be neutralised. A URL should never contain these, but "should never" is not a
# guarantee when the value arrives from a deployment manifest someone else edits.
escaped_api_base_url=$(
    printf '%s' "${API_BASE_URL}" \
        | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' \
        | tr -d '\n\r'
)

cat > "${CONFIG_PATH}" <<EOF
// Generated at container start. Edits here are overwritten on the next restart; change the
// API_BASE_URL environment variable instead.
window.__APP_CONFIG__ = {
  apiBaseUrl: "${escaped_api_base_url}",
};
EOF

# Logged so that "the frontend is talking to the wrong backend" is one `docker logs` away
# rather than a browser-devtools investigation.
if [ -z "${escaped_api_base_url}" ]; then
    echo "runtime-config: apiBaseUrl is empty (same-origin; /api/ is proxied to ${API_UPSTREAM:-the configured upstream})"
else
    echo "runtime-config: apiBaseUrl=${escaped_api_base_url}"
fi
