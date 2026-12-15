import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet } from '../lib/api'
import { login, reviewUi, toast } from '../lib/ui'

// §15-4 Chuyển hồ sơ sang kiểm tra (HS-07): đúng vai trò, trạng thái, người tiếp nhận nhận được thông báo (TB-01).
test('04 Chuyển hồ sơ sang kiểm tra', async ({ page }) => {
  const ks = await api('khaosat01')
  const kt = await api('kiemtra')
  const st = await testStreet(await api('diachinh'))
  const h = await createHouse(ks, st, { number: '7', t: 0.2 })
  const before = new Date(Date.now() - 2000).toISOString()

  await login(page, 'khaosat01', `/houses/${h.id}`)
  await reviewUi(page, 'Chuyển kiểm tra')
  await toast(page, 'Chuyển kiểm tra: 1 hồ sơ')
  await expect(page.getByText('Chờ kiểm tra').first()).toBeVisible()

  // Cán bộ khảo sát không có quyền kiểm tra / phê duyệt
  await page.getByRole('button', { name: /Duyệt hồ sơ/ }).hover().catch(() => undefined)
  await expect(page.getByRole('menuitem', { name: 'Kiểm tra đạt' })).toHaveCount(0)

  // Người tiếp nhận (kiểm tra) nhận thông báo có liên kết tới hồ sơ
  await expect.poll(async () => JSON.stringify((await kt.get('/notifications', { since: before, pageSize: 50 })).items)).toContain(h.id)
  await login(page, 'kiemtra', `/houses/${h.id}`)
  await page.getByRole('button', { name: /Duyệt hồ sơ/ }).hover()
  await expect(page.getByRole('menuitem', { name: 'Kiểm tra đạt' })).toBeVisible()
})
