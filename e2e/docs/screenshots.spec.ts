import { expect, test, type Page } from '@playwright/test'
import { mkdir } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { api, createHouse, review, testStreet } from '../lib/api'
import { login } from '../lib/ui'

/**
 * Ảnh chụp màn hình cho docs/HDSD_*.md (SPEC §19): `npx playwright test --project=docs`.
 * PORTAL_URL: cổng tra cứu (dev :8480/tra-cuu/, docker cùng origin /tra-cuu/); FIELD_URL: app hiện trường bản web.
 */
const OUT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../docs/images/hdsd')
const PORTAL = process.env.PORTAL_URL ?? 'http://localhost:8480/tra-cuu/'
const FIELD = process.env.FIELD_URL ?? ''

test.describe.configure({ mode: 'serial' })
test.beforeAll(async () => mkdir(OUT, { recursive: true }))

async function shot(page: Page, name: string, opts: { full?: boolean } = {}) {
  await page.waitForLoadState('networkidle', { timeout: 5000 }).catch(() => undefined)
  await page.waitForTimeout(800) // charts / map tiles settle
  await page.screenshot({ path: path.join(OUT, `${name}.png`), fullPage: opts.full ?? false })
}
async function open(page: Page, url: string, ready: string | RegExp) {
  await page.goto(url)
  await expect(page.getByText(ready).first()).toBeVisible()
}

test('Quản trị hệ thống', async ({ page }) => {
  await login(page, 'admin')
  await open(page, '/admin/users', 'Người dùng')
  await shot(page, 'qt-nguoi-dung')
  await open(page, '/admin/roles', 'Vai trò')
  await shot(page, 'qt-vai-tro')
  await open(page, '/admin/settings', 'Cấu hình')
  await shot(page, 'qt-cau-hinh')
  await open(page, '/admin/audit', 'Nhật ký')
  await shot(page, 'qt-nhat-ky')
  await open(page, '/admin/monitor', 'Giám sát')
  await shot(page, 'qt-giam-sat')
  await open(page, '/admin/backups', 'Sao lưu')
  await shot(page, 'qt-sao-luu')
  await open(page, '/admin/api-clients', 'API tích hợp LGSP')
  await shot(page, 'qt-api-tich-hop')
})

test('Cán bộ địa chính', async ({ page }) => {
  await login(page, 'diachinh')
  await open(page, '/houses', 'Hồ sơ số nhà')
  await shot(page, 'dc-danh-sach')
  await open(page, '/houses/new', 'Lập hồ sơ số nhà')
  await shot(page, 'dc-lap-ho-so')
  const a = await api('diachinh')
  const st = await testStreet(a, 'Đường Hướng Dẫn')
  const h = await createHouse(a, st, { number: '18', ownerName: 'Nguyễn Văn Hướng', oldAddress: 'Tổ 3, ấp Bình Cư' })
  await open(page, `/houses/${h.id}`, h.houseCode)
  await shot(page, 'dc-chi-tiet')
  await page.goto(`/map?focus=${h.id}`)
  await expect(page.locator('.maplibregl-popup')).toBeVisible()
  await shot(page, 'dc-ban-do')
  await open(page, '/warnings', 'Cảnh báo')
  await shot(page, 'dc-canh-bao')
  await open(page, '/plans', 'Phương án')
  await shot(page, 'dc-phuong-an')
  await open(page, '/plates', 'Biển số')
  await shot(page, 'dc-bien-so')
  await open(page, '/import', 'Nhập dữ liệu')
  await shot(page, 'dc-nhap-du-lieu')
  await open(page, '/dossiers', 'Hồ sơ hành chính')
  await shot(page, 'dc-ho-so-hanh-chinh')
  await open(page, '/street-reconcile', 'Đối soát')
  await shot(page, 'dc-doi-soat-ten-duong')
})

test('Cán bộ kiểm tra, lãnh đạo', async ({ page }) => {
  const ks = await api('khaosat01')
  const st = await testStreet(await api('diachinh'), 'Đường Hướng Dẫn')
  const h = await createHouse(ks, st, { number: '20', ownerName: 'Trần Thị Duyệt' })
  await review(ks, h.id, 'Submit')
  await login(page, 'kiemtra', `/houses/${h.id}`)
  await page.getByRole('button', { name: /Duyệt hồ sơ/ }).hover()
  await expect(page.getByRole('menuitem', { name: 'Kiểm tra đạt' })).toBeVisible()
  await shot(page, 'kt-duyet-ho-so')
  await open(page, '/houses?kpi=waitCheck', 'Hồ sơ số nhà')
  await shot(page, 'kt-cho-kiem-tra')
  await login(page, 'lanhdao')
  await expect(page.getByText('Tiến độ theo khu phố (%)')).toBeVisible()
  await shot(page, 'ld-bang-dieu-khien')
  await open(page, '/reports', 'Báo cáo')
  await shot(page, 'ld-bao-cao')
  await page.emulateMedia({ colorScheme: 'dark' })
  await page.getByRole('switch', { name: 'Chế độ tối' }).click()
  await page.goto('/')
  await expect(page.getByText('Tiến độ theo khu phố (%)')).toBeVisible()
  await shot(page, 'ld-che-do-toi')
  await page.getByRole('switch', { name: 'Chế độ tối' }).click()
})

test('Thi công gắn biển (web)', async ({ page }) => {
  await login(page, 'thicong01', '/plates')
  await expect(page.getByText('Biển số').first()).toBeVisible()
  await shot(page, 'tc-bien-so')
})

test('Cổng tra cứu công khai', async ({ page }) => {
  await page.goto(PORTAL)
  await expect(page.locator('body')).toContainText(/Tra cứu/)
  await shot(page, 'ck-trang-chu')
  const input = page.getByPlaceholder('Ví dụ: 15 Hùng Vương, 27A Nguyễn Trãi')
  await input.fill('15 Hùng Vương')
  await input.press('Enter')
  await page.waitForTimeout(1500)
  await shot(page, 'ck-ket-qua')
  // Trang nhà mở từ QR trên biển số
  const a = await api('diachinh')
  const list = await a.get('/houses', { q: '15 Hùng Vương', pageSize: 1 })
  const house = await a.get(`/houses/${list.items[0].id}`)
  if (house.qrToken) {
    await page.goto(PORTAL + 'q/' + house.qrToken)
    await page.waitForTimeout(2500)
    await shot(page, 'ck-trang-nha')
  }
  await page.goto(PORTAL + 'gui-phan-anh')
  await page.waitForTimeout(1500)
  await shot(page, 'ck-phan-anh')
  await page.goto(PORTAL + 'tra-cuu-ket-qua')
  await page.waitForTimeout(800)
  await shot(page, 'ck-tra-cuu-ket-qua')
})

test('App hiện trường (bản web, khung điện thoại)', async ({ browser }) => {
  const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true, locale: 'vi-VN' })
  test.skip(!FIELD, 'Đặt FIELD_URL (app hiện trường bản web có API) để chụp ảnh app')
  const page = await ctx.newPage()
  const r = await page.goto(FIELD).catch(() => null)
  test.skip(!r || !r.ok(), `App hiện trường không chạy ở ${FIELD}`)
  // Flutter renders on canvas: wait for the engine, then enable the semantics tree to reach fields and buttons.
  await page.locator('flutter-view, flt-glass-pane').first().waitFor({ timeout: 60_000 })
  await page.waitForTimeout(5000)
  await page.locator('flt-semantics-placeholder').click({ force: true, timeout: 3000 }).catch(() => undefined)
  await page.waitForTimeout(1000)
  await shot(page, 'app-dang-nhap')
  const fields = page.locator('input')
  if ((await fields.count()) >= 2) {
    await fields.nth(0).fill('khaosat01')
    await fields.nth(1).fill('BlueAddress@2026')
    await page.getByRole('button', { name: /Đăng nhập/ }).click()
    await page.waitForTimeout(6000)
    await shot(page, 'app-tong-quan')
    for (const [tab, name] of [['Bản đồ', 'app-ban-do'], ['Tra cứu', 'app-tra-cuu'], ['Tài khoản', 'app-tai-khoan']] as const) {
      const t = page.getByRole('tab', { name: tab }).or(page.getByRole('button', { name: tab })).first()
      if (await t.count()) {
        await t.click()
        await page.waitForTimeout(3000)
        await shot(page, name)
      }
    }
  }
  await ctx.close()
})
