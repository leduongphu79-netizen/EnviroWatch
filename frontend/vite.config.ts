import vue from '@vitejs/plugin-vue';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [vue()],
  // Chi doc .env trong frontend/. KHONG tro ve goc repo: .env o do chua bi mat cua backend.
  envDir: '.',
  server: {
    port: 5173,
    // Gateway chi cho dung mot origin (http://localhost:5173); tu nhay sang 5174 se thanh loi CORS kho hieu.
    strictPort: true,
  },
  build: {
    // CSP img-src khong co data:.
    assetsInlineLimit: 0,
    sourcemap: false,
  },
  test: {
    environment: 'node',
    include: ['tests/**/*.test.ts'],
  },
});
