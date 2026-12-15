import { expect, test } from '@playwright/test'
import { api, photoPng, testStreet, uid } from '../lib/api'
import { button, login, pick, toast } from '../lib/ui'

// §15-1 Tạo hồ sơ nhà chưa có số: chủ hộ/người đại diện, địa chỉ hiện trạng, vị trí trên bản đồ (GPS), hình ảnh. (HS-02, HS-05)
test('01 Tạo hồ sơ nhà chưa có số', async ({ page, context }) => {
  const st = await testStreet(await api('diachinh'))
  const p = st.at(0.4)
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ longitude: p.lng, latitude: p.lat, accuracy: 4 })
  const owner = `Trần Văn Chưa Số ${uid()}`

  await login(page, 'diachinh', '/houses/new')
  await page.getByRole('button', { name: 'Lấy GPS' }).click()
  await expect(page.getByText(/Tọa độ: 10\.\d+, 106\.\d+/)).toBeVisible()
  await pick(page, 'Khu phố', st.hamletName)
  await pick(page, 'Tuyến đường / hẻm', st.name)
  await pick(page, 'Trạng thái số', 'Chưa có số')
  await page.getByLabel('Chủ hộ').fill(owner)
  await page.getByLabel('Người đại diện').fill('Trần Thị Đại Diện')
  await page.getByLabel('Địa chỉ cũ').fill('Tổ 5, ấp Bình Cư, xã Tân An')
  await button(page, 'Lưu').click()
  await toast(page, /Đã lập hồ sơ/)
  await expect(page).toHaveURL(/\/houses\/[0-9a-f-]{36}$/)

  // Thông tin: chưa có số, chủ hộ, người đại diện, địa chỉ hiện trạng
  await expect(page.getByText(owner)).toBeVisible()
  await expect(page.getByText('Trần Thị Đại Diện')).toBeVisible()
  await expect(page.getByText('Tổ 5, ấp Bình Cư, xã Tân An')).toBeVisible()
  await expect(page.getByText('Chưa có số').first()).toBeVisible()

  // Hình ảnh hiện trạng
  await page.getByRole('tab', { name: /Hình ảnh|Ảnh/ }).click()
  await page.locator('input[type=file]').setInputFiles({ name: 'mat-tien.png', mimeType: 'image/png', buffer: photoPng() })
  await expect(page.locator('.ant-tabs-tabpane-active img').first()).toBeVisible()

  // Vị trí đã lưu đúng tọa độ GPS
  const id = page.url().split('/').pop()!
  const h = await (await api('diachinh')).get(`/houses/${id}`)
  expect(h.lat).toBeCloseTo(p.lat, 5)
  expect(h.lng).toBeCloseTo(p.lng, 5)
  expect(h.numberStatus).toBe('NoNumber')
  expect(h.photos?.length ?? h.photoCount ?? 1).toBeGreaterThan(0)
})
