import { expect, test } from '@playwright/test'
import { api, createHouse, testStreet } from '../lib/api'
import { button, login, pick, toast } from '../lib/ui'

// §15-14 Gợi ý số nhà tự động: thêm nhà xen giữa hai nhà đã có số → đề xuất số phụ đúng quy tắc → cán bộ xác nhận → lưu lịch sử.
test('14 Gợi ý số phụ cho nhà xây xen', async ({ page, context }) => {
  const a = await api('diachinh')
  const st = await testStreet(a)
  // Hai nhà liền kề cùng phía lẻ (bên trái theo hướng tuyến): 1 và 3 — không còn số chính giữa
  await createHouse(a, st, { number: '1', t: 0.1 })
  await createHouse(a, st, { number: '3', t: 0.2 })
  const p = st.at(0.15)
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ longitude: p.lng, latitude: p.lat, accuracy: 3 })

  await login(page, 'diachinh', '/houses/new')
  await page.getByRole('button', { name: 'Lấy GPS' }).click()
  await pick(page, 'Tuyến đường / hẻm', st.name)
  await pick(page, 'Khu phố', st.hamletName)
  await page.getByRole('button', { name: 'Gợi ý số' }).click()
  const alert = page.locator('.ant-alert').filter({ hasText: 'Đề xuất số' })
  await expect(alert).toBeVisible()
  const suggested = (await alert.locator('b').first().innerText()).trim()
  expect(suggested).toMatch(/^1[A-Z]$|^1\/\d+$|^1-\d+$/) // số phụ của nhà số 1 (TT 08/2024, cấu hình QT-08)
  await alert.getByRole('button', { name: 'Dùng số này' }).click()
  await expect(page.getByLabel('Số nhà hiện tại')).toHaveValue(suggested)
  await page.getByLabel('Chủ hộ').fill('Hộ xây xen')
  await button(page, 'Lưu').click()
  await toast(page, /Đã lập hồ sơ/)

  await expect(page.getByText(new RegExp(`${suggested.replace('/', '\\/')} ${st.name}`)).first()).toBeVisible()
  await page.getByRole('tab', { name: 'Lịch sử' }).click()
  await expect(page.getByText(new RegExp(`\\b${suggested.replace('/', '\\/')}\\b`)).first()).toBeVisible()
  const id = page.url().split('/').pop()!
  const hist = await a.get(`/houses/${id}/history`)
  expect(JSON.stringify(hist)).toContain(suggested)
})
