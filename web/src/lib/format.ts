import dayjs from 'dayjs'
import utc from 'dayjs/plugin/utc'
import tz from 'dayjs/plugin/timezone'
import 'dayjs/locale/vi'

dayjs.extend(utc)
dayjs.extend(tz)
dayjs.locale('vi')

const VN = 'Asia/Ho_Chi_Minh'

/** dd/MM/yyyy in Vietnam time (SPEC §3.1, §3.10). */
export const fmtDate = (v?: string | null) => (v ? dayjs.utc(v).tz(VN).format('DD/MM/YYYY') : '')
export const fmtDateTime = (v?: string | null) => (v ? dayjs.utc(v).tz(VN).format('DD/MM/YYYY HH:mm') : '')
export const fmtDateOnly = (v?: string | null) => (v ? dayjs(v).format('DD/MM/YYYY') : '')
/** 1.234,5 */
export const fmtNum = (v?: number | null, digits = 0) =>
  v === undefined || v === null ? '' : v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
export const fmtPct = (v?: number | null) => (v === undefined || v === null ? '' : `${fmtNum(v * 100, 1)}%`)
export const fmtM = (v?: number | null) => (v === undefined || v === null ? '' : `${fmtNum(v, 0)} m`)

export function unaccent(s: string) {
  return s.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D')
}
