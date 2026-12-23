import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// Under Aspire, AddJavaScriptApp injects the API endpoint via service-discovery env vars.
const apiTarget =
  process.env['services__apiservice__https__0'] ??
  process.env['services__apiservice__http__0'] ??
  'http://localhost:5180'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    host: true,
    port: Number(process.env.PORT) || 5173,
    strictPort: !!process.env.PORT,
    // Lets other devices at home open the app by this computer's name (my-mac.local).
    allowedHosts: ['.local'],
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true, secure: false },
      '/auth': { target: apiTarget, changeOrigin: true, secure: false },
      // xfwd passes on the address the visitor used, so the calendar feed can link back to it.
      '/kitchen': { target: apiTarget, changeOrigin: true, secure: false, xfwd: true },
    },
  },
})
