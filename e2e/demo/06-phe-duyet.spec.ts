import { expect, test } from '@playwright/test'
import { api, createHouse, review, testStreet } from '../lib/api'
import { login, reviewUi, toast } from '../lib/ui'

// §15-6 Phê duyệt (HS-07, QT-05): chỉ người có thẩm quyền mới duyệt được — user khảo sát không thấy nút, gọi API nhận 403.
test('06 Phê duyệt chỉ dành cho người có thẩm quyền', async ({ page }) => {
  const ks = await api('khaosat01')
  const st = await testStreet(await api('diachinh'))
  const h = await createHouse(ks, st, { number: '11', t: 0.35 })
  await review(ks, h.id, 'Submit')
  await review(await api('kiemtra'), h.id, 'Check')

  // Khảo sát: không có mục Phê duyệt, API trả 403
  await login(page, 'khaosat01', `/houses/${h.id}`)
  await expect(page.getByText('Đã kiểm tra').first()).toBeVisible()
  const btn = page.getByRole('button', { name: /Duyệt hồ sơ/ })
  if (await btn.count()) await btn.hover()
  await expect(page.getByRole('menuitem', { name: 'Phê duyệt' })).toHaveCount(0)
  const denied = await ks.raw('POST', '/houses/review', { data: { ids: [h.id], action: 'Approve' } })
  expect(denied.status()).toBe(403)

  // Lãnh đạo: phê duyệt được
  await login(page, 'lanhdao', `/houses/${h.id}`)
  await reviewUi(page, 'Phê duyệt')
  await toast(page, 'Phê duyệt: 1 hồ sơ')
  await expect(page.getByText('Đã duyệt').first()).toBeVisible()
})
