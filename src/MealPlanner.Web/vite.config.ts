import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// Under Aspire, AddJavaScriptApp injects the API endpoint via service-discovery env vars.
const apiTarget =
  process.env['services__apiservice__https__0'] ??
  process.env['services__apiservice__http__0'] ??
  'http://localhost:5180'

export default defineConfig({
  // Vite starts only once for each cache. The tests have their own, so they can run next to a copy that you are using.
  cacheDir: process.env.VITE_CACHE,
  plugins: [react(), tailwindcss()],
  server: {
    host: true,
    port: Number(process.env.PORT) || 5173,
    strictPort: !!process.env.PORT,
    // Lets other devices at home open the app by this computer's name (my-mac.local).
    allowedHosts: ['.local'],
    proxy: {
      // xfwd passes on the address the visitor used, for the links in the calendar feed and in the data of a recipe, and the
      // one they come from, because wrong passwords are counted for each.
      '/api': { target: apiTarget, changeOrigin: true, secure: false, xfwd: true },
      '/auth': { target: apiTarget, changeOrigin: true, secure: false, xfwd: true },
      '/kitchen': { target: apiTarget, changeOrigin: true, secure: false, xfwd: true },
    },
  },
})
