// Bản đồ chuyên đề (tiêu chí 16): tô ranh giới khu phố theo % đã khảo sát / đánh số / gắn biển.
import type { FeatureCollection } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { setGeoJson } from './BaseMap'

export interface HamletStat {
  id?: string; name: string; houses: number; households: number; surveyed: number; numbered: number; plateTarget: number; plateInstalled: number
  surveyedPct: number; numberedPct: number; platedPct: number; approved?: number; approvedPct?: number
}
export type ChoroMetric = 'numberedPct' | 'surveyedPct' | 'platedPct' | 'approvedPct'
export const METRIC_LABEL: Record<ChoroMetric, string> = { numberedPct: '% đã đánh số', surveyedPct: '% đã khảo sát', platedPct: '% đã gắn biển', approvedPct: '% đã phê duyệt' }

/** Sequential steps (light → dark blue); each step = 20 percentage points. */
export const STEPS: { min: number; color: string; label: string }[] = [
  { min: 0, color: '#e6f4ff', label: '0–20%' },
  { min: 20, color: '#bae0ff', label: '20–40%' },
  { min: 40, color: '#69b1ff', label: '40–60%' },
  { min: 60, color: '#1677ff', label: '60–80%' },
  { min: 80, color: '#003eb3', label: '80–100%' },
]
export const stepColor = (pct: number) => [...STEPS].reverse().find((s) => pct >= s.min)!.color

/** Merge stats into boundary features and draw fill + outline + label layers (id prefix `choro`). */
export function drawChoropleth(map: MlMap, bounds: FeatureCollection, stats: HamletStat[], metric: ChoroMetric, before?: string) {
  const byId = new Map(stats.filter((s) => s.id).map((s) => [s.id!, s]))
  const fc: FeatureCollection = {
    type: 'FeatureCollection',
    features: bounds.features.map((f) => {
      const s = byId.get(String(f.properties?.id))
      const pct = (s ? s[metric] : 0) ?? 0
      return { ...f, properties: { ...f.properties, pct, color: stepColor(pct), label: `${f.properties?.name}\n${pct.toLocaleString('vi-VN')}%` } }
    }),
  }
  setGeoJson(map, 'choro', fc)
  if (!map.getLayer('choro-fill')) {
    map.addLayer({ id: 'choro-fill', type: 'fill', source: 'choro', paint: { 'fill-color': ['get', 'color'], 'fill-opacity': 0.72 } }, before)
    map.addLayer({ id: 'choro-line', type: 'line', source: 'choro', paint: { 'line-color': '#ffffff', 'line-width': 1.5 } }, before)
    map.addLayer({
      id: 'choro-label', type: 'symbol', source: 'choro',
      layout: { 'text-field': ['get', 'label'], 'text-size': 12, 'text-font': ['Open Sans Semibold'] },
      paint: { 'text-color': '#1f1f1f', 'text-halo-color': '#ffffff', 'text-halo-width': 1.6 },
    }, before)
  }
}

export function setChoroplethVisible(map: MlMap, on: boolean) {
  ;['choro-fill', 'choro-line', 'choro-label'].forEach((id) => map.getLayer(id) && map.setLayoutProperty(id, 'visibility', on ? 'visible' : 'none'))
}

export function ChoroLegend({ metric }: { metric: ChoroMetric }) {
  return (
    <div className="ba-map-legend">
      <div style={{ fontWeight: 600, marginBottom: 2 }}>{METRIC_LABEL[metric]}</div>
      {STEPS.map((s) => (
        <div key={s.min}>
          <span className="dot" style={{ background: s.color, borderRadius: 2 }} />
          {s.label}
        </div>
      ))}
    </div>
  )
}
