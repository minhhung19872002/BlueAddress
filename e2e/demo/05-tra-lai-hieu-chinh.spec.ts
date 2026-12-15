import { expect, test } from '@playwright/test'
import { api, createHouse, review, testStreet } from '../lib/api'
import { login, reviewUi, toast } from '../lib/ui'

// §15-5 Trả lại hồ sơ sai để hiệu chỉnh (HS-07): có lý do, thông báo, lịch sử xử lý.
test('05 Trả lại hồ sơ sai để hiệu chỉnh', async ({ page }) => {
  const ks = await api('khaosat01')
  const st = await testStreet(await api('diachinh'))
  const h = await createHouse(ks, st, { number: '9', t: 0.25 })
  await review(ks, h.id, 'Submit')
  const before = new Date(Date.now() - 2000).toISOString()
  const reason = 'Ảnh mặt tiền bị mờ, chụp lại giúp'

  await login(page, 'kiemtra', `/houses/${h.id}`)
  await reviewUi(page, 'Trả lại để hiệu chỉnh', reason)
  await toast(page, /Trả lại để hiệu chỉnh: 1 hồ sơ/)

  // Lịch sử xử lý có hành động + lý do + người thực hiện
  await page.getByRole('tab', { name: 'Lịch sử' }).click()
  await page.getByRole('tab', { name: /^Duyệt/ }).click()
  await expect(page.getByText(`Lý do: ${reason}`)).toBeVisible()
  await expect(page.getByText(/Trả lại để hiệu chỉnh.*Lê Văn Kiểm/)).toBeVisible()

  // Người lập hồ sơ nhận thông báo kèm lý do
  await expect.poll(async () => JSON.stringify((await ks.get('/notifications', { since: before, pageSize: 50 })).items)).toContain(reason)
})
