import { deflateSync } from 'node:zlib'
import { expect, request, type APIRequestContext, type APIResponse } from '@playwright/test'

/** Mật khẩu chung tài khoản demo (docs/TAI_KHOAN_DEMO.md). */
export const PASSWORD = process.env.DEMO_PASSWORD ?? 'BlueAddress@2026'
const baseURL = process.env.BASE_URL ?? 'http://localhost:5173'

export type User = 'admin' | 'lanhdao' | 'diachinh' | 'kiemtra' | 'khaosat01' | 'khaosat02' | 'thicong01' | 'kp1_canbo'

/** Thin REST client for test setup/assertions (same API the web and mobile apps use). */
export class Api {
  constructor(
    private ctx: APIRequestContext,
    readonly user: User,
    private token: string,
  ) {}

  private headers(extra?: Record<string, string>) {
    return { Authorization: `Bearer ${this.token}`, 'X-BA-Client': 'e2e', ...extra }
  }
  raw(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, opts: { data?: unknown; params?: Record<string, string | number>; headers?: Record<string, string>; multipart?: Record<string, string | { name: string; mimeType: string; buffer: Buffer }> } = {}): Promise<APIResponse> {
    return this.ctx.fetch(`/api/v1${path}`, { method, data: opts.data, params: opts.params, multipart: opts.multipart, headers: this.headers(opts.headers) })
  }
  async json<T = any>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, opts: Parameters<Api['raw']>[2] = {}): Promise<T> {
    const r = await this.raw(method, path, opts)
    if (!r.ok()) throw new Error(`${this.user} ${method} ${path} → ${r.status()}: ${await r.text()}`)
    const text = await r.text()
    return (text ? JSON.parse(text) : undefined) as T
  }
  get<T = any>(path: string, params?: Record<string, string | number>) {
    return this.json<T>('GET', path, { params })
  }
  post<T = any>(path: string, data?: unknown, headers?: Record<string, string>) {
    return this.json<T>('POST', path, { data: data ?? {}, headers })
  }
  put<T = any>(path: string, data?: unknown) {
    return this.json<T>('PUT', path, { data })
  }
}

const cache = new Map<User, Api>()

/** Logs in through the API (mobile-style login: tokens in the body), cached per worker. */
export async function api(user: User): Promise<Api> {
  const hit = cache.get(user)
  if (hit) return hit
  const ctx = await request.newContext({ baseURL })
  const r = await ctx.post('/api/v1/auth/login', { data: { username: user, password: PASSWORD, device: 'e2e' }, headers: { 'X-BA-Client': 'mobile' } })
  expect(r.ok(), `login ${user}: ${r.status()} ${await r.text()}`).toBeTruthy()
  const a = new Api(ctx, user, (await r.json()).accessToken)
  cache.set(user, a)
  return a
}

export interface Unit {
  id: string
  code: string
  name: string
  level: string
}

/** Short unique suffix so every run creates fresh, non-colliding data. */
export const uid = () => Date.now().toString(36).slice(-5).toUpperCase() + Math.floor(Math.random() * 36 * 36).toString(36).toUpperCase().padStart(2, '0')

export interface TestStreet {
  id: string
  code: string
  name: string
  hamletId: string
  hamletName: string
  /** Point on the street at fraction t (0..1), offset metres to the north (odd side: oddSide Left, west → east). */
  at(t: number, northM?: number): { lng: number; lat: number }
}

/**
 * Creates a ~400 m west → east test street inside the demo commune (Phường Tân An), placed at a random latitude
 * so runs do not overlap, and resolves the hamlet (khu phố) that contains it.
 */
export async function testStreet(a: Api, label = 'Đường E2E'): Promise<TestStreet> {
  const code = 'E2E' + uid()
  const lat = 10.531 + Math.random() * 0.008
  const lng0 = 106.405 + Math.random() * 0.008
  const lng1 = lng0 + 0.0037
  const s = await a.post('/streets', {
    code,
    name: `${label} ${code}`,
    type: 'Duong',
    oddSide: 'Left',
    numberingMethod: 'Sequential',
    geometry: { type: 'LineString', coordinates: [[lng0, lat], [lng1, lat]] },
  })
  const at = (t: number, northM = 12) => ({ lng: +(lng0 + (lng1 - lng0) * t).toFixed(7), lat: +(lat + northM / 111_320).toFixed(7) })
  const mid = at(0.5)
  const hamlet = await a.get<Unit | null>('/admin-units/locate', { lng: mid.lng, lat: mid.lat })
  const units = await a.get<Unit[]>('/admin-units')
  const h = hamlet?.id ? hamlet : units.find((u) => u.level === 'Hamlet')!
  return { id: s.id, code, name: `${label} ${code}`, hamletId: h.id, hamletName: h.name, at }
}

export interface HouseInput {
  number?: string
  t?: number
  northM?: number
  ownerName?: string
  representativeName?: string
  oldAddress?: string
  numberStatus?: string
  idempotencyKey?: string
}

/** Creates a house on a test street (HS-02) and returns the API response (id, houseCode, warnings…). */
export async function createHouse(a: Api, st: TestStreet, h: HouseInput = {}) {
  const p = st.at(h.t ?? 0.5, h.northM ?? 12)
  return a.post<{ id: string; houseCode: string; warnings?: { code: string }[] }>(
    '/houses',
    {
      hamletId: st.hamletId,
      streetId: st.id,
      currentNumber: h.number,
      numberStatus: h.numberStatus ?? (h.number ? 'HasNumber' : 'NoNumber'),
      ownerName: h.ownerName ?? 'Nguyễn Văn E2E',
      representativeName: h.representativeName,
      oldAddress: h.oldAddress,
      lng: p.lng,
      lat: p.lat,
      locationSource: 'Map',
    },
    h.idempotencyKey ? { 'Idempotency-Key': h.idempotencyKey } : undefined,
  )
}

export const review = (a: Api, id: string, action: string, reason?: string) => a.post('/houses/review', { ids: [id], action, reason })

/** Generates a valid PNG photo (house-front stand-in: sky / wall / door) without image libraries. */
export function photoPng(w = 160, h = 120): Buffer {
  const raw = Buffer.alloc((w * 3 + 1) * h)
  for (let y = 0; y < h; y++) {
    raw[y * (w * 3 + 1)] = 0
    for (let x = 0; x < w; x++) {
      const door = x > w * 0.42 && x < w * 0.58 && y > h * 0.55
      const c = y < h * 0.3 ? [135, 190, 235] : door ? [110, 70, 40] : [230, 215, 170]
      raw.set(c, y * (w * 3 + 1) + 1 + x * 3)
    }
  }
  const crcTable = Array.from({ length: 256 }, (_, n) => {
    let c = n
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
    return c >>> 0
  })
  const crc = (b: Buffer) => {
    let c = 0xffffffff
    for (const x of b) c = crcTable[(c ^ x) & 0xff] ^ (c >>> 8)
    return (c ^ 0xffffffff) >>> 0
  }
  const chunk = (type: string, data: Buffer) => {
    const len = Buffer.alloc(4)
    len.writeUInt32BE(data.length)
    const td = Buffer.concat([Buffer.from(type, 'ascii'), data])
    const c = Buffer.alloc(4)
    c.writeUInt32BE(crc(td))
    return Buffer.concat([len, td, c])
  }
  const ihdr = Buffer.alloc(13)
  ihdr.writeUInt32BE(w, 0)
  ihdr.writeUInt32BE(h, 4)
  ihdr.set([8, 2, 0, 0, 0], 8)
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', ihdr),
    chunk('IDAT', deflateSync(raw)),
    chunk('IEND', Buffer.alloc(0)),
  ])
}
