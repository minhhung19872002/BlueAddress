import { expect, type Page } from '@playwright/test'
import { PASSWORD, type User } from './api'

/** QT-01 đăng nhập qua giao diện (refresh token HttpOnly cookie — mỗi test đăng nhập riêng). */
export async function login(page: Page, user: User, to = '/') {
  await page.goto('/login')
  await page.getByLabel('Tên đăng nhập').fill(user)
  await page.getByLabel('Mật khẩu').fill(PASSWORD)
  await page.getByRole('button', { name: 'Đăng nhập' }).click()
  await expect(page).not.toHaveURL(/\/login/)
  if (to !== '/') await page.goto(to)
}

/** Picks an option in an AntD Select identified by its form label (Form.Item) or its placeholder. */
export async function pick(page: Page, field: string, option: string) {
  await page.locator(`.ant-form-item label[title="${field}"], .ant-select-selection-placeholder:text-is("${field}")`).first().waitFor()
  const byLabel = page.locator(`.ant-form-item:has(label[title="${field}"]) .ant-select`)
  let sel = byLabel.first()
  if ((await byLabel.count()) === 0) {
    // Placeholder disappears once a value is chosen → pin the select by its index among all selects.
    const all = page.locator('.ant-select')
    const idx = await all.evaluateAll((els, f) => els.findIndex((e) => e.querySelector('.ant-select-selection-placeholder')?.textContent?.trim() === f), field)
    if (idx < 0) throw new Error(`Không tìm thấy ô chọn "${field}"`)
    sel = all.nth(idx)
  }
  await sel.scrollIntoViewIfNeeded()
  const current = sel.locator('.ant-select-selection-item')
  if ((await current.count()) > 0 && (await current.getAttribute('title')) === option) return
  await sel.locator('.ant-select-selector').click()
  const input = sel.locator('input')
  if ((await input.getAttribute('readonly')) === null) await input.fill(option.slice(0, 40))
  await page.locator('.ant-select-dropdown:not(.ant-select-dropdown-hidden) .ant-select-item-option').filter({ hasText: option }).first().click()
  await expect(sel.locator('.ant-select-selection-item')).toHaveText(option)
}

/** Primary/secondary buttons with an icon expose "icon-name Label" — match on the label only. */
export const button = (page: Page, label: string) => page.getByRole('button', { name: new RegExp(`^(\\S+ )?${label}$`) })

/** AntD message toast. */
export const toast = (page: Page, text: string | RegExp) => expect(page.locator('.ant-message').getByText(text)).toBeVisible()

/** Opens the review dropdown on the house detail page and runs an action (confirm / reason modal). */
export async function reviewUi(page: Page, action: string, reason?: string) {
  await page.getByRole('button', { name: /Duyệt hồ sơ/ }).hover()
  await page.getByRole('menuitem', { name: action }).click()
  const dlg = page.locator('.ant-modal-confirm')
  if (reason) await dlg.getByRole('textbox').fill(reason)
  await dlg.getByRole('button', { name: reason ? 'Xác nhận' : action }).click()
}
