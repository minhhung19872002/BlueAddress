import React from 'react'
import * as maplibregl from 'maplibre-gl'
import 'maplibre-gl/dist/maplibre-gl.css'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url'

maplibregl.setWorkerUrl(workerUrl)

// Esri street tiles work on networks where tile.openstreetmap.org is blocked (same fallback as the admin web).
const TILES: Record<string, { tiles: string[]; attribution: string; maxzoom: number }> = {
  osm: { tiles: ['https://tile.openstreetmap.org/{z}/{x}/{y}.png'], attribution: '© OpenStreetMap', maxzoom: 19 },
  'esri-street': { tiles: ['https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}'], attribution: 'Esri, HERE, Garmin, © OpenStreetMap', maxzoom: 17 },
}

export interface MapPoint { lng: number; lat: number; label?: string; onClick?: () => void }

export function MapView({ points, height = 320, zoom = 17, basemap = 'esri-street' }: { points: MapPoint[]; height?: number | string; zoom?: number; basemap?: string }) {
  const el = React.useRef<HTMLDivElement>(null)
  const map = React.useRef<maplibregl.Map | null>(null)
  const markers = React.useRef<maplibregl.Marker[]>([])
  React.useEffect(() => {
    if (!el.current) return
    const b = TILES[basemap] ?? TILES['esri-street']
    map.current = new maplibregl.Map({
      container: el.current,
      style: { version: 8, sources: { base: { type: 'raster', tiles: b.tiles, tileSize: 256, attribution: b.attribution, maxzoom: b.maxzoom } }, layers: [{ id: 'base', type: 'raster', source: 'base' }] },
      center: points[0] ? [points[0].lng, points[0].lat] : [106.4139, 10.5359],
      zoom,
      attributionControl: { compact: true },
    })
    map.current.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    map.current.addControl(new maplibregl.GeolocateControl({ positionOptions: { enableHighAccuracy: true } }), 'top-right')
    return () => map.current?.remove()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [basemap])
  React.useEffect(() => {
    const m = map.current
    if (!m) return
    markers.current.forEach((x) => x.remove())
    markers.current = points.map((p) => {
      const mk = new maplibregl.Marker({ color: '#c62828' }).setLngLat([p.lng, p.lat])
      if (p.label) mk.setPopup(new maplibregl.Popup({ offset: 24 }).setText(p.label))
      if (p.onClick) mk.getElement().addEventListener('click', p.onClick)
      return mk.addTo(m)
    })
    if (points.length === 1) m.jumpTo({ center: [points[0].lng, points[0].lat], zoom })
    else if (points.length > 1) {
      const bounds = new maplibregl.LngLatBounds()
      points.forEach((p) => bounds.extend([p.lng, p.lat]))
      m.fitBounds(bounds, { padding: 50, maxZoom: 18, duration: 0 })
    }
  }, [points, zoom])
  return <div ref={el} style={{ height, width: '100%', borderRadius: 12, overflow: 'hidden' }} />
}
