import { expect, test } from '@playwright/test'
import { api, createHouse, review, testStreet } from '../lib/api'
import { login } from '../lib/ui'

// §15-11 Báo cáo tiến độ (BC-01): dashboard theo khu phố cập nhật ngay sau khi phê duyệt.
test('11 Dashboard theo khu phố cập nhật ngay sau phê duyệt', async ({ page }) => {
  const dc = await api('diachinh')
  const st = await testStreet(dc)
  const h = await createHouse(dc, st, { number: '41', t: 0.9 })
  await review(dc, h.id, 'Submit')
  await review(await api('kiemtra'), h.id, 'Check')

  const approvedOf = (d: any) => d.hamlets.find((x: any) => x.id === st.hamletId)?.approved as number

  await login(page, 'lanhdao')
  const first = page.waitForResponse((r) => r.url().includes('/api/v1/reports/dashboard') && r.ok())
  await page.goto('/')
  const before = approvedOf(await (await first).json())
  await expect(page.getByText('Tiến độ theo khu phố (%)')).toBeVisible()

  await review(await api('lanhdao'), h.id, 'Approve')

  const again = page.waitForResponse((r) => r.url().includes('/api/v1/reports/dashboard') && r.ok())
  await page.reload()
  const after = approvedOf(await (await again).json())
  expect(after).toBe(before + 1)
  await expect(page.getByText('Phê duyệt', { exact: true }).first()).toBeVisible() // chuỗi "Phê duyệt" trong biểu đồ tiến độ
})
