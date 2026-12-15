import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Select, Tag } from 'antd'
import { api } from '../../api/client'

export const STEP_FLOW = ['Receive', 'Assign', 'Appraise', 'Survey', 'ApproveNumber', 'IssuePlate', 'Return'] as const

export const DUE_COLORS: Record<string, { color: string; label: string }> = {
  overdue: { color: 'red', label: 'Trễ hạn' },
  soon: { color: 'orange', label: 'Sắp đến hạn' },
  ok: { color: 'green', label: 'Trong hạn' },
  late: { color: 'volcano', label: 'Hoàn thành trễ' },
}

export const STATUS_COLORS: Record<string, string> = { Processing: 'processing', Completed: 'success', Rejected: 'error' }

export function DueTag({ state }: { state?: string }) {
  const d = state ? DUE_COLORS[state] : undefined
  return d ? <Tag color={d.color}>{d.label}</Tag> : null
}

export interface Handler { id: string; fullName: string; username: string }

export function useHandlers(perm: string, enabled = true) {
  return useQuery({
    queryKey: ['dossier-handlers', perm],
    queryFn: async () => (await api.get<Handler[]>('/dossiers/handlers', { params: { perm } })).data,
    enabled,
    staleTime: 60_000,
  })
}

interface HouseHit { id: string; houseCode: string; currentNumber?: string; newAddress?: string; street?: string; ownerName?: string }

/** HC-03: chọn hồ sơ số nhà có sẵn (tìm theo số + tên đường, mã hồ sơ, chủ hộ). */
export function HousePicker({ value, onChange, style }: { value?: string; onChange?: (v?: string) => void; style?: React.CSSProperties }) {
  const [q, setQ] = React.useState('')
  const res = useQuery({
    queryKey: ['house-picker', q],
    queryFn: async () => (await api.get<{ items: HouseHit[] }>('/houses', { params: { q, pageSize: 20 } })).data.items,
    enabled: q.trim().length >= 2,
  })
  return (
    <Select
      showSearch allowClear filterOption={false} value={value} onChange={onChange} onSearch={setQ} style={style}
      placeholder="Gõ số nhà + tên đường, mã hồ sơ hoặc chủ hộ" loading={res.isFetching}
      notFoundContent={q.trim().length < 2 ? 'Nhập ít nhất 2 ký tự' : 'Không tìm thấy'}
      options={(res.data ?? []).map((h) => ({ value: h.id, label: `${h.houseCode} · ${h.newAddress ?? `${h.currentNumber ?? 'Chưa có số'} ${h.street ?? ''}`}${h.ownerName ? ` · ${h.ownerName}` : ''}` }))}
    />
  )
}
