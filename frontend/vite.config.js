import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // Pinned for convenience, so the origin stays predictable and matches the backend's
    // default CORS allow-list. No longer a hard requirement: the allow-list is configuration
    // now (Cors__AllowedOrigins__0), so a different port only needs the backend told about it.
    port: 5173,
    strictPort: true,
  },
})
