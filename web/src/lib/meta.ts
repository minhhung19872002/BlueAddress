import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'

export type EnumLabels = Record<string, Record<string, string>>

/** Vietnamese labels for enum values, served by /meta/enums. */
export function useEnums() {
  const q = useQuery({
    queryKey: ['meta', 'enums'],
    queryFn: async () => (await api.get<EnumLabels>('/meta/enums')).data,
    staleTime: Infinity,
  })
  const label = (group: string, v?: string | null) => (v ? q.data?.[group]?.[v] ?? v : '')
  const options = (group: string) => Object.entries(q.data?.[group] ?? {}).map(([value, l]) => ({ value, label: l }))
  return { labels: q.data, label, options }
}

export interface PublicConfig {
  unitName: string
  provinceName: string
  appTitle: string
  logoUrl?: string
  portalUrl: string
  mapKey: string
  streetBasemap: string
  satelliteBasemap: string
  fallbackBasemap: string
  poiEnabled: boolean
  officeLocation: [number, number]
  officeName: string
  gpsAccuracyThresholdM: number
  nearbyRadiusM: number
  requiredPhotoTypes: string[]
  subSuffixStyle: string
  numberLockHours: number
  /** §15 chế độ trình diễn (ASPNETCORE_ENVIRONMENT=Demo). */
  demoMode?: boolean
}

export function usePublicConfig() {
  return useQuery({
    queryKey: ['config', 'public'],
    queryFn: async () => (await api.get<PublicConfig>('/config/public')).data,
    staleTime: 60_000,
  })
}

export interface AdminUnit {
  id: string
  code: string
  name: string
  level: string
  parentId?: string
  sortOrder: number
}

export function useAdminUnits() {
  return useQuery({
    queryKey: ['admin-units'],
    queryFn: async () => (await api.get<AdminUnit[]>('/admin-units')).data,
    staleTime: 60_000,
  })
}

export function useHamlets() {
  const q = useAdminUnits()
  return (q.data ?? []).filter((a) => a.level === 'Hamlet').sort((a, b) => a.sortOrder - b.sortOrder)
}

export interface StreetLite {
  id: string
  code: string
  name: string
  type: string
  parentStreetId?: string
  oddSide?: 'Left' | 'Right'
  aliases?: string[]
}

export function useStreetsLite() {
  return useQuery({
    queryKey: ['streets', 'lite'],
    queryFn: async () => (await api.get<StreetLite[]>('/streets/lite')).data,
    staleTime: 60_000,
  })
}

export interface StatusItem {
  id: string
  code: string
  name: string
  colorHex: string
  group: string
}

export function useStatuses() {
  return useQuery({
    queryKey: ['record-statuses'],
    queryFn: async () => (await api.get<StatusItem[]>('/catalogs/record-statuses')).data,
    staleTime: 60_000,
  })
}

export function useCatalog(kind: 'building-types' | 'usage-statuses') {
  return useQuery({
    queryKey: ['catalog', kind],
    queryFn: async () => (await api.get<{ id: string; code: string; name: string; isActive: boolean }[]>(`/catalogs/${kind}`)).data,
    staleTime: 60_000,
  })
}

/** Status colour by NumberStatus value, consistent across table tags and map markers (DM-05). */
export const NUMBER_STATUS_CODE: Record<string, string> = {
  HasNumber: 'HN_HAS',
  NoNumber: 'HN_NO',
  PlannedNew: 'HN_PLAN_NEW',
  PlannedChange: 'HN_PLAN_CHANGE',
}
