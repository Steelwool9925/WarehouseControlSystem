// Runtime configuration, read by src/config.js before the app's first API call.
//
// This copy is the development default: Vite serves public/ at the web root, so `npm run dev`
// picks it up, and `vite build` copies it into dist/ unprocessed. In a container the entrypoint
// overwrites this exact file from the API_BASE_URL environment variable, which is how one
// image serves every environment without a rebuild.
//
// An empty string means same-origin — what the container uses, since nginx reverse-proxies
// /api/ to the API on the same host and port.
window.__APP_CONFIG__ = {
  apiBaseUrl: 'http://localhost:5035',
}
