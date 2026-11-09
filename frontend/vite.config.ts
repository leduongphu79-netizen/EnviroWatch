import vue from '@vitejs/plugin-vue';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [vue()],
  resolve: {
    // Ban ESM that cua Leaflet: UMD mac dinh khong dung duoc named import khi test tren Node.
    alias: [{ find: /^leaflet$/, replacement: 'leaflet/dist/leaflet-src.esm.js' }],
  },
  // Chi doc .env trong frontend/. KHONG tro ve goc repo: .env o do chua bi mat cua backend.
  envDir: '.',
  server: {
    port: 5173,
    // Gateway chi cho dung mot origin (http://localhost:5173); tu nhay sang 5174 se thanh loi CORS kho hieu.
    strictPort: true,
  },
  build: {
    // Khong nhung anh vao bundle: CSP img-src chi mo data: cho Leaflet (frontend-design §6.1).
    assetsInlineLimit: 0,
    sourcemap: false,
  },
  test: {
    environment: 'node',
    include: ['tests/**/*.test.ts'],
  },
});
