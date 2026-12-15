import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

const api = process.env.VITE_API_PROXY ?? 'http://localhost:5080'

// Public lookup portal (CK-01), served under /tra-cuu/ (setting PortalUrl). No admin code is bundled here.
export default defineConfig({
  base: '/tra-cuu/',
  plugins: [react()],
  server: {
    port: 8480,
    proxy: { '/api': { target: api, changeOrigin: true } },
  },
  build: { chunkSizeWarningLimit: 3000 },
  test: { environment: 'jsdom', globals: true },
})
