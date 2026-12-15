import { defineConfig, devices } from '@playwright/test'

/**
 * SPEC §15 — 14 kịch bản trình diễn (e2e/demo) + ảnh chụp cho tài liệu HDSD (e2e/docs).
 * BASE_URL: web quản trị (dev: http://localhost:5173 có proxy /api; docker: http://localhost:8080 qua nginx).
 * Mỗi test tự tạo dữ liệu riêng (tuyến thử nghiệm + hồ sơ) trên nền dữ liệu seed, nên chạy độc lập và lặp lại được.
 */
const baseURL = process.env.BASE_URL ?? 'http://localhost:5173'

export default defineConfig({
  testDir: '.',
  timeout: 90_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1, // login rate limit (QT-01) and shared demo data: run serially
  retries: process.env.CI ? 1 : 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL,
    locale: 'vi-VN',
    timezoneId: 'Asia/Ho_Chi_Minh',
    viewport: { width: 1440, height: 900 },
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    // Local runs can reuse the installed Chrome (PW_CHANNEL=chrome) instead of downloading Chromium.
    ...(process.env.PW_CHANNEL ? { channel: process.env.PW_CHANNEL } : {}),
  },
  projects: [
    { name: 'demo', testMatch: /demo\/.*\.spec\.ts/, use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
    { name: 'docs', testMatch: /docs\/.*\.spec\.ts/, use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
  ],
})
