import { expect, test } from '@playwright/test'
import { api, createHouse, photoPng, testStreet } from '../lib/api'
import { login, toast } from '../lib/ui'

// §15-10 Cập nhật tình trạng biển (BS-01..04, TC-02): xác nhận biển số nhà đã lắp, có ảnh hiện trường.
test('10 Cập nhật tình trạng biển đã lắp', async ({ page, context }) => {
  const dc = await api('diachinh')
  const st = await testStreet(dc)
  const h = await createHouse(dc, st, { number: '31', t: 0.8 })
  const plate = await dc.post('/plates', { houseId: h.id, issueType: 'New' })
  const p = st.at(0.8)
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ longitude: p.lng, latitude: p.lat, accuracy: 5 })

  await login(page, 'thicong01', '/plates')
  const search = page.getByPlaceholder('Số biển, mã hồ sơ, số nhà')
  await search.fill(h.houseCode)
  await search.press('Enter')
  const row = page.locator('.ant-table-tbody tr.ant-table-row').filter({ hasText: h.houseCode })
  await expect(row).toContainText('Đã cấp')
  await row.getByRole('button', { name: 'Xác nhận gắn' }).click()
  const dlg = page.getByRole('dialog')
  await dlg.locator('input[type=file]').setInputFiles({ name: 'bien.png', mimeType: 'image/png', buffer: photoPng() })
  await dlg.getByRole('button', { name: 'Lưu' }).click()
  await toast(page, 'Đã xác nhận gắn biển')
  await expect(row).toContainText('Đã gắn')

  const d = await dc.get(`/plates/${plate.id}`)
  expect(d.plate.status).toBe('Installed')
  expect(d.photos.length).toBe(1)
  expect((await dc.get(`/houses/${h.id}`)).plateStatus).toBe('Installed')
})
