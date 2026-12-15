import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet } from '../lib/api'
import { button, login, toast } from '../lib/ui'

// §15-2 Cập nhật địa chỉ cũ và mới: lưu đồng thời cả hai, hiện lịch sử thay đổi. (HS-03, HS-06)
test('02 Cập nhật địa chỉ cũ và mới', async ({ page }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  const h = await createHouse(a, st, { number: '10', t: 0.3, oldAddress: 'Số 45 ấp Nhơn Hòa' })

  await login(page, 'diachinh', `/houses/${h.id}/edit`)
  await expect(page.getByLabel('Số nhà hiện tại')).toHaveValue('10')
  await page.getByLabel('Số nhà hiện tại').fill('12')
  await page.getByLabel('Địa chỉ cũ').fill('Số 45 ấp Nhơn Hòa, xã Nhơn Thạnh Trung')
  await button(page, 'Lưu').click()
  await toast(page, 'Đã cập nhật hồ sơ')

  // Cả địa chỉ cũ và địa chỉ mới (tự sinh từ số + tuyến + khu phố) cùng hiển thị
  await expect(page.getByText('Số 45 ấp Nhơn Hòa, xã Nhơn Thạnh Trung')).toBeVisible()
  await expect(page.getByText(new RegExp(`12 ${st.name}`)).first()).toBeVisible()

  // Lịch sử: số 10 → 12 và thay đổi trường địa chỉ cũ
  await page.getByRole('tab', { name: 'Lịch sử' }).click()
  await expect(page.getByText(/10 → /)).toBeVisible()
  await page.getByRole('tab', { name: /Thay đổi trường/ }).click()
  await expect(page.getByRole('cell', { name: 'Số 45 ấp Nhơn Hòa', exact: true })).toBeVisible()
})
