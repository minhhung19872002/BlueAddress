import type { Feature, Polygon } from 'geojson'

/** Geodesic-ish circle (equirectangular approximation, accurate to < 0.5% at city scale) for the BD-03 radius ring. */
export function circle(lng: number, lat: number, radiusM: number, steps = 72): Feature<Polygon> {
  const dLat = radiusM / 111_320
  const dLng = radiusM / (111_320 * Math.cos((lat * Math.PI) / 180))
  const ring: [number, number][] = []
  for (let i = 0; i <= steps; i++) {
    const a = (i / steps) * 2 * Math.PI
    ring.push([lng + dLng * Math.cos(a), lat + dLat * Math.sin(a)])
  }
  return { type: 'Feature', properties: {}, geometry: { type: 'Polygon', coordinates: [ring] } }
}

export function fmtDistance(m: number) {
  return m >= 1000 ? `${(m / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} km` : `${Math.round(m).toLocaleString('vi-VN')} m`
}

export function fmtDuration(s: number) {
  const min = Math.max(1, Math.round(s / 60))
  return min >= 60 ? `${Math.floor(min / 60)} giờ ${min % 60} phút` : `${min} phút`
}

/** Natural sort key for house numbers ("12A" after "12", before "13"). */
export function numberKey(n?: string | null) {
  const m = /^(\d+)(.*)$/.exec(n ?? '')
  return m ? [Number(m[1]), m[2]] as const : [Number.MAX_SAFE_INTEGER, n ?? ''] as const
}
