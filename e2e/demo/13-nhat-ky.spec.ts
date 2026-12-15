import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet, uid } from '../lib/api'
import { login } from '../lib/ui'

// §15-13 Kiểm tra nhật ký (QT-07): xác định người, thời điểm, nội dung thao tác.
test('13 Nhật ký: người, thời điểm, nội dung', async ({ page }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  const h = await createHouse(a, st, { number: '61', t: 0.5 })
  await a.put(`/houses/${h.id}`, { ownerName: `Chủ hộ đổi tên ${uid()}` })

  await login(page, 'admin', '/admin/audit')
  const search = page.getByPlaceholder('Từ khóa / mã đối tượng')
  await search.fill(h.id)
  await search.press('Enter')
  const rows = page.locator('.ant-table-tbody tr.ant-table-row')
  await expect(rows.first()).toContainText('diachinh')
  await expect(page.locator('.ant-table-tbody')).toContainText(/Thêm|Tạo/)
  await expect(page.locator('.ant-table-tbody')).toContainText(/Sửa|Cập nhật/)
  // Thời điểm theo giờ Việt Nam dd/MM/yyyy HH:mm
  await expect(rows.first()).toContainText(/\d{2}\/\d{2}\/\d{4} \d{2}:\d{2}/)

  // Nội dung: giá trị cũ → mới của trường đã sửa
  const logs = await (await api('admin')).get('/audit-logs', { q: h.id, pageSize: 20 })
  const upd = logs.items.find((x: any) => x.action === 'Update')
  expect(JSON.stringify(upd)).toContain('OwnerName')
})
