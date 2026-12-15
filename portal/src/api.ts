import axios from 'axios'

export const api = axios.create({ baseURL: '/api/v1', headers: { 'X-BA-Client': 'portal' }, timeout: 20000 })

export function errMsg(e: unknown): string {
  const r = (e as { response?: { status?: number; data?: { detail?: string; title?: string } } }).response
  if (r?.status === 429) return 'Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút'
  if (r?.status === 404) return r.data?.detail ?? r.data?.title ?? 'Không tìm thấy'
  return r?.data?.detail ?? r?.data?.title ?? 'Không kết nối được máy chủ, vui lòng thử lại'
}

/** CK-01 public DTO: only address fields, never personal data. */
export interface PublicHouse { token: string; number?: string; street?: string; hamlet?: string; commune: string; province: string; address: string; lng?: number; lat?: number }

export interface PublicConfig { unitName: string; provinceName: string; appTitle: string; logoUrl?: string; officeLocation: [number, number]; officeName: string; streetBasemap: string; fallbackBasemap: string; mapKey: string }

export function directionsUrl(lat: number, lng: number) {
  return `https://www.google.com/maps/dir/?api=1&destination=${lat},${lng}`
}
