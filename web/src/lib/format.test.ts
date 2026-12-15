import { describe, expect, it } from 'vitest'
import { fmtDateTime, fmtM, fmtNum, unaccent } from './format'

describe('format (vi-VN)', () => {
  it('formats numbers with Vietnamese separators', () => {
    expect(fmtNum(3979)).toBe('3.979')
    expect(fmtM(1504.6)).toBe('1.505 m')
    expect(fmtNum(null)).toBe('')
  })
  it('shows UTC timestamps in Vietnam time', () => {
    expect(fmtDateTime('2026-12-15T07:00:00Z')).toBe('15/12/2026 14:00')
  })
  it('removes Vietnamese accents for search', () => {
    expect(unaccent('Đường Hùng Vương')).toBe('Duong Hung Vuong')
  })
})
