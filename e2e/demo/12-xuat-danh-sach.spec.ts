import { expect, test } from '@playwright/test'
import { readFile } from 'node:fs/promises'
import { api, createHouse, testStreet } from '../lib/api'
import { login, pick } from '../lib/ui'

// §15-12 Xuất danh sách (HS-09, BD): Excel theo địa bàn/trạng thái; lớp bản đồ GeoJSON — không chứa PII.
test('12 Xuất Excel theo địa bàn/trạng thái và GeoJSON', async ({ page }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  await createHouse(a, st, { number: '51', t: 0.3 })
  await createHouse(a, st, { number: '53', t: 0.4 })

  await login(page, 'diachinh', '/houses')
  await pick(page, 'Khu phố', st.hamletName)
  await pick(page, 'Tuyến đường', st.name)
  await pick(page, 'Trạng thái số', 'Đã có số')
  await expect(page.locator('.ant-table-tbody tr.ant-table-row')).toHaveCount(2)

  const exportMenu = async (item: string) => {
    await page.getByRole('button', { name: /Xuất dữ liệu/ }).hover()
    const dl = page.waitForEvent('download')
    await page.getByRole('menuitem', { name: item }).click()
    return dl
  }
  const xlsx = await exportMenu('Xuất Excel (theo bộ lọc, cột đang chọn)')
  expect(xlsx.suggestedFilename()).toMatch(/\.xlsx$/)
  const xb = await readFile((await xlsx.path())!)
  expect(xb.subarray(0, 2).toString()).toBe('PK') // OOXML zip

  const gj = await exportMenu('Xuất GeoJSON lớp nhà (theo bộ lọc)')
  const fc = JSON.parse(await readFile((await gj.path())!, 'utf8'))
  expect(fc.type).toBe('FeatureCollection')
  expect(fc.features).toHaveLength(2)
  expect(fc.features[0].geometry.type).toBe('Point')
  const text = JSON.stringify(fc)
  expect(text).not.toMatch(/ownerIdNumber|ownerPhone|cccd/i)
})
