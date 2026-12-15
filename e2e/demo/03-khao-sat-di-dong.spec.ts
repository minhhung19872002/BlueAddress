import { expect, test } from '@playwright/test'
import { api, createHouse, photoPng, testStreet, uid } from '../lib/api'
import { login } from '../lib/ui'

// §15-3 Khảo sát bằng thiết bị di động (DD-03..06): ghi thông tin, ảnh, tọa độ; mất mạng giữa chừng → hàng đợi gửi lại
// với cùng Idempotency-Key khi có mạng (không tạo trùng) → web thấy ngay trên bản đồ.
// Thao tác tay trên điện thoại: docs/KICH_BAN_TRINH_DIEN.md (bật chế độ máy bay giữa chừng).
test('03 Khảo sát di động: đồng bộ sau khi mất mạng, thấy ngay trên web', async ({ page }) => {
  const ks = await api('khaosat01')
  const st = await testStreet(await api('diachinh'))
  const key = crypto.randomUUID()
  const owner = `Hộ khảo sát ${uid()}`

  // Lần gửi 1: máy chủ đã ghi nhưng điện thoại mất mạng trước khi nhận phản hồi; lần 2 (đồng bộ lại) cùng khóa.
  const first = await createHouse(ks, st, { ownerName: owner, t: 0.6, idempotencyKey: key })
  const replay = await createHouse(ks, st, { ownerName: owner, t: 0.6, idempotencyKey: key })
  expect(replay.id).toBe(first.id)
  const list = await ks.get('/houses', { q: owner })
  expect(list.total).toBe(1)

  // Ảnh chụp ngoại tuyến được đẩy sau (multipart, cùng hàng đợi)
  const up = await ks.raw('POST', `/houses/${first.id}/photos`, {
    multipart: { file: { name: 'khao-sat.png', mimeType: 'image/png', buffer: photoPng() }, photoType: 'Facade' },
    headers: { 'Idempotency-Key': crypto.randomUUID() },
  })
  expect(up.ok(), await up.text()).toBeTruthy()

  // Web: cán bộ địa chính mở bản đồ → điểm nhà mới có trong lớp nhà và popup hiện đúng hồ sơ
  await login(page, 'diachinh')
  const mapData = page.waitForResponse((r) => r.url().includes('/api/v1/houses/map') && r.ok())
  await page.goto(`/map?focus=${first.id}`)
  const fc = await (await mapData).json()
  expect(JSON.stringify(fc)).toContain(first.id)
  await expect(page.locator('.maplibregl-popup')).toContainText(first.houseCode)
})
