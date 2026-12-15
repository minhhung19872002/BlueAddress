import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet } from '../lib/api'
import { button, login, pick, toast } from '../lib/ui'

// §15-9 Phát hiện trùng số (§9 quy tắc): nhập 2 nhà trùng số cùng tuyến → cảnh báo ngay khi nhập và trong danh sách cảnh báo.
test('09 Phát hiện trùng số', async ({ page, context }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  const first = await createHouse(a, st, { number: '25', t: 0.5 })
  const p = st.at(0.62)
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ longitude: p.lng, latitude: p.lat, accuracy: 5 })

  await login(page, 'diachinh', '/houses/new')
  await page.getByRole('button', { name: 'Lấy GPS' }).click()
  await pick(page, 'Tuyến đường / hẻm', st.name)
  await pick(page, 'Khu phố', st.hamletName)
  await page.getByLabel('Số nhà hiện tại').fill('25')
  // Cảnh báo tức thời + nút mở hồ sơ trùng
  await expect(page.locator('.ant-alert').filter({ hasText: /trùng/i }).first()).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem hồ sơ trùng' })).toBeVisible()
  await page.getByLabel('Chủ hộ').fill('Hộ trùng số')
  await button(page, 'Lưu').click()
  await toast(page, 'Đã lưu, hồ sơ được gắn cờ cảnh báo trùng số')
  const secondId = page.url().split('/').pop()!

  // Rà soát quy tắc (job 01:00 / "Kiểm tra ngay") → hồ sơ mới có cảnh báo trùng, trỏ về hồ sơ đã có
  await a.post('/warnings/run')
  const second = await a.get(`/houses/${secondId}`)
  await page.goto('/warnings')
  const search = page.getByPlaceholder('Mã hồ sơ, số nhà…')
  await search.fill(second.houseCode)
  await search.press('Enter')
  await expect(page.locator('.ant-table-tbody')).toContainText(`Số 25 ${st.name} trùng`)
  const w = await a.get('/warnings', { q: second.houseCode, type: 'Duplicate' })
  expect(w.items).toHaveLength(1)
  expect(w.items[0].relatedHouseId).toBe(first.id)
})
