/**
 * Where the API lives, resolved once at module load. Everything that talks to the backend
 * reads this rather than hardcoding an origin, so the built assets are not tied to one
 * environment.
 *
 * The chain, highest precedence first:
 *
 *  1. `window.__APP_CONFIG__.apiBaseUrl` — written by `/config.js`, which the container's
 *     entrypoint generates from the `API_BASE_URL` environment variable at start. This is what
 *     makes one image deployable to every environment: no rebuild, just a different env var.
 *  2. `import.meta.env.VITE_API_BASE_URL` — a build-time override, for the occasional case
 *     where baking the value in really is what someone wants.
 *  3. The dev-server default below, so `npm run dev` against `dotnet run` needs no setup.
 *
 * An empty string is a meaningful value, not a missing one: it means same-origin, which is
 * exactly what the container serves (nginx reverse-proxies `/api/` to the API). So each step
 * tests for "is a string" rather than for truthiness — `?? ` or `||` here would silently skip
 * past a deliberate `''` and fall through to localhost in production.
 */

// The port the API actually binds under `dotnet run`, per
// backend/WarehouseControl.Api/Properties/launchSettings.json.
const DEV_API_BASE_URL = 'http://localhost:5035'

function resolveApiBaseUrl() {
  const runtime = globalThis.window?.__APP_CONFIG__?.apiBaseUrl
  if (typeof runtime === 'string') {
    return runtime
  }

  const buildTime = import.meta.env?.VITE_API_BASE_URL
  if (typeof buildTime === 'string') {
    return buildTime
  }

  return DEV_API_BASE_URL
}

export const API_BASE_URL = resolveApiBaseUrl()
