import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet } from '../lib/api'
import { login } from '../lib/ui'

// §15-8 Bản đồ và chỉ đường (BD-01..04, /map/route OSRM): chọn nhà, hiển thị vị trí, chỉ đường đến nhà.
test('08 Bản đồ và chỉ đường', async ({ page }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  const h = await createHouse(a, st, { number: '15', t: 0.5 })

  await login(page, 'diachinh')
  await page.goto(`/map?focus=${h.id}`)
  const popup = page.locator('.maplibregl-popup')
  await expect(popup).toContainText(h.houseCode)
  const route = page.waitForResponse((r) => r.url().includes('/api/v1/map/route'))
  await popup.getByText('Chỉ đường', { exact: true }).click()
  const r = await route
  expect(r.ok(), await r.text()).toBeTruthy()
  const body = await r.json()
  expect(body.distanceM ?? body.distance).toBeGreaterThan(0)
  // Bảng chỉ đường: quãng đường + thời gian
  await expect(page.getByText(/\d+([.,]\d+)?\s?(m|km)\s·/).first()).toBeVisible()
})
