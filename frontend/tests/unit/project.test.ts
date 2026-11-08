import { describe, expect, it } from 'vitest';
import pkg from '../../package.json';
import viteConfig from '../../vite.config.ts?raw';

// Danh sach da duyet (frontend-design §2.2, Q2). Them package phai qua duyet, khong chi sua test nay.
const runtime = { leaflet: '1.9.4', uplot: '1.6.32', vue: '3.5.44', 'vue-router': '4.6.4' };
const dev = {
  '@playwright/test': '1.64.1',
  '@types/leaflet': '1.9.22',
  '@vitejs/plugin-vue': '6.0.10',
  '@vue/test-utils': '2.5.1',
  jsdom: '30.1.3',
  typescript: '6.0.3',
  vite: '8.3.5',
  vitest: '5.0.5',
  'vue-tsc': '3.3.13',
};

describe('project guard', () => {
  it('declares exactly the approved runtime packages at exact versions', () => {
    expect(pkg.dependencies).toEqual(runtime);
  });

  it('declares exactly the approved dev packages at exact versions', () => {
    expect(pkg.devDependencies).toEqual(dev);
  });

  it('reads env files only from frontend/, never the repo root that holds backend secrets', () => {
    expect(viteConfig).toMatch(/envDir:\s*'\.'/);
    expect(viteConfig).not.toMatch(/envDir:\s*'\.\./);
  });

  it('keeps the dev server on the one port the Gateway CORS allows', () => {
    expect(viteConfig).toMatch(/port:\s*5173/);
    expect(viteConfig).toMatch(/strictPort:\s*true/);
  });
});
