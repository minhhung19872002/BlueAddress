import axios, { AxiosError, type AxiosRequestConfig } from 'axios'
import { useAuth } from '../stores/auth'

/** Shared API client. Access token in memory; refresh token in HttpOnly cookie (QT-01). */
export const api = axios.create({ baseURL: '/api/v1', headers: { 'X-BA-Client': 'web' } })

api.interceptors.request.use((cfg) => {
  const t = useAuth.getState().token
  if (t) cfg.headers.Authorization = `Bearer ${t}`
  return cfg
})

let refreshing: Promise<string | null> | null = null

export async function refreshToken(): Promise<string | null> {
  if (!refreshing) {
    refreshing = axios
      .post('/api/v1/auth/refresh', {}, { headers: { 'X-BA-Client': 'web' }, withCredentials: true })
      .then((r) => {
        useAuth.getState().setToken(r.data.accessToken, r.data.mustChangePassword)
        return r.data.accessToken as string
      })
      .catch(() => {
        useAuth.getState().clear()
        return null
      })
      .finally(() => {
        setTimeout(() => (refreshing = null), 0)
      })
  }
  return refreshing
}

api.interceptors.response.use(
  (r) => r,
  async (err: AxiosError) => {
    const cfg = err.config as AxiosRequestConfig & { _retry?: boolean }
    if (err.response?.status === 401 && cfg && !cfg._retry && !cfg.url?.includes('/auth/')) {
      cfg._retry = true
      const t = await refreshToken()
      if (t) {
        cfg.headers = { ...(cfg.headers ?? {}), Authorization: `Bearer ${t}` }
        return api(cfg)
      }
    }
    return Promise.reject(err)
  },
)

/** Extracts a Vietnamese error message from ProblemDetails. */
export function errMsg(e: unknown): string {
  const ax = e as AxiosError<{ title?: string; detail?: string; errors?: Record<string, string[]> }>
  const d = ax?.response?.data
  if (d?.errors) return Object.values(d.errors).flat().join('; ')
  if (d?.title) return d.title
  if (ax?.response?.status === 403) return 'Bạn không có quyền thực hiện thao tác này'
  if (ax?.response?.status === 429) return 'Thao tác quá nhanh, vui lòng thử lại sau'
  return (e as Error)?.message ?? 'Đã xảy ra lỗi'
}

export function errCode(e: unknown): string | undefined {
  return (e as AxiosError<{ code?: string }>)?.response?.data?.code
}

/** Downloads a file from an API endpoint (keeps auth header). */
export async function download(url: string, params?: Record<string, unknown>, fallbackName = 'tai-ve') {
  const r = await api.get(url, { params, responseType: 'blob' })
  const cd = (r.headers['content-disposition'] as string | undefined) ?? ''
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd)
  const name = m ? decodeURIComponent(m[1] ?? m[2]) : fallbackName
  const a = document.createElement('a')
  a.href = URL.createObjectURL(r.data)
  a.download = name
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 5000)
}

export interface Paged<T> {
  items: T[]
  total: number
  page: number
  pageSize: number
}

/** Removes empty values so they are not sent as query params. */
export function clean<T extends Record<string, unknown>>(o: T): Partial<T> {
  const r: Record<string, unknown> = {}
  Object.entries(o).forEach(([k, v]) => {
    if (v !== undefined && v !== null && v !== '' && !(Array.isArray(v) && v.length === 0)) r[k] = v
  })
  return r as Partial<T>
}

/** POST that returns a file (PDF labels, plate designs…). */
export async function postDownload(url: string, body: unknown, fallbackName = 'tai-ve') {
  const r = await api.post(url, body, { responseType: 'blob' })
  const cd = (r.headers['content-disposition'] as string | undefined) ?? ''
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd)
  const name = m ? decodeURIComponent(m[1] ?? m[2]) : fallbackName
  const a = document.createElement('a')
  a.href = URL.createObjectURL(r.data)
  a.download = name
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 5000)
}
