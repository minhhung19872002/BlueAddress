import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet, uid } from '../lib/api'
import { login, pick } from '../lib/ui'

// §15-7 Tra cứu đa điều kiện (HS-01): theo số nhà, người đại diện, khu phố, tuyến đường.
test('07 Tra cứu đa điều kiện', async ({ page }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  const rep = `Đại Diện Tra Cứu ${uid()}`
  const h = await createHouse(a, st, { number: '27', t: 0.7, representativeName: rep })
  await createHouse(a, st, { number: '29', t: 0.75 })

  await login(page, 'diachinh', '/houses')
  const search = page.getByPlaceholder('Mã, số nhà + tên đường, chủ hộ, CCCD, SĐT, địa chỉ')
  const rows = page.locator('.ant-table-tbody tr.ant-table-row')

  // Người đại diện
  await search.fill(rep)
  await search.press('Enter')
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText(h.houseCode)

  // Số nhà + tên đường
  await search.fill(`27 ${st.name}`)
  await search.press('Enter')
  await expect(rows.first()).toContainText(h.houseCode)

  // Khu phố + tuyến đường (bỏ từ khóa) → đúng 2 hồ sơ của tuyến thử nghiệm
  await search.fill('')
  await search.press('Enter')
  await pick(page, 'Khu phố', st.hamletName)
  await pick(page, 'Tuyến đường', st.name)
  await expect(rows).toHaveCount(2)
  await expect(page.locator('.ant-table-tbody')).toContainText(h.houseCode)
  expect(page.url()).toContain('streetId=')
})
