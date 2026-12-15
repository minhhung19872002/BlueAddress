import React from 'react'
import { maplibregl } from '../../lib/maplibre'
import type { Map as MlMap, StyleSpecification } from 'maplibre-gl'
import type { FeatureCollection, GeoJSON as GeoJsonObject, Geometry } from 'geojson'
import 'maplibre-gl/dist/maplibre-gl.css'
import { App, Segmented, Switch, Tooltip } from 'antd'
import { usePublicConfig } from '../../lib/meta'
import { track } from '../../lib/telemetry'

/** Raster basemap catalogue. Keys are referenced from system settings (StreetBasemap / SatelliteBasemap / FallbackBasemap). */
export const BASEMAPS: Record<string, { name: string; tiles: string[]; attribution: string; maxzoom?: number; labels?: string[] }> = {
  osm: {
    name: 'OpenStreetMap',
    tiles: ['https://tile.openstreetmap.org/{z}/{x}/{y}.png'],
    attribution: '© OpenStreetMap contributors',
    maxzoom: 19,
  },
  // Carto basemaps now require an API key for production use; kept for deployments that configure one.
  carto: {
    name: 'Carto Voyager',
    tiles: ['a', 'b', 'c', 'd'].map((s) => `https://${s}.basemaps.cartocdn.com/rastertiles/voyager_nolabels/{z}/{x}/{y}.png`),
    labels: ['a', 'b', 'c', 'd'].map((s) => `https://${s}.basemaps.cartocdn.com/rastertiles/voyager_only_labels/{z}/{x}/{y}.png`),
    attribution: '© OpenStreetMap contributors © CARTO',
    maxzoom: 20,
  },
  'esri-street': {
    name: 'Esri World Street Map',
    tiles: ['https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}'],
    attribution: '© Esri, HERE, Garmin, OpenStreetMap contributors',
    maxzoom: 17,
  },
  vietmap: {
    name: 'VietMap',
    tiles: ['https://maps.vietmap.vn/api/tm/{z}/{x}/{y}@2x.png?apikey={key}'],
    attribution: '© VietMap',
    maxzoom: 19,
  },
  esri: {
    name: 'Esri World Imagery',
    tiles: ['https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}'],
    labels: ['https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Boundaries_and_Places/MapServer/tile/{z}/{y}/{x}'],
    attribution: 'Ảnh vệ tinh © Esri, Maxar, Earthstar Geographics',
    maxzoom: 19,
  },
}

export const DEFAULT_CENTER: [number, number] = [106.4135, 10.5355]

function styleFor(key: string, poi: boolean, apiKey = ''): StyleSpecification {
  const raw = BASEMAPS[key] ?? BASEMAPS.osm
  const b = { ...raw, tiles: raw.tiles.map((t) => t.replace('{key}', encodeURIComponent(apiKey))) }
  const style: StyleSpecification = {
    version: 8,
    glyphs: 'https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf',
    sources: { base: { type: 'raster', tiles: b.tiles, tileSize: 256, attribution: b.attribution, maxzoom: b.maxzoom ?? 19 } },
    layers: [{ id: 'base', type: 'raster', source: 'base' }],
  }
  if (poi && b.labels) {
    style.sources.labels = { type: 'raster', tiles: b.labels, tileSize: 256, maxzoom: b.maxzoom ?? 19 }
    style.layers.push({ id: 'labels', type: 'raster', source: 'labels' })
  }
  return style
}

export interface BaseMapProps {
  center?: [number, number]
  zoom?: number
  height?: number | string
  /** Called once the style is loaded, and again after each basemap switch (layers must be re-added). */
  onStyleReady?: (map: MlMap) => void
  onMapCreated?: (map: MlMap) => void
  children?: React.ReactNode
  style?: React.CSSProperties
  /** Hide the basemap switcher (small embedded maps). */
  compact?: boolean
}

/**
 * BD-01 base map: street / satellite basemap, POI labels toggle, automatic fallback when > 30 % of tiles fail
 * within 10 s, load-time telemetry (QT-10).
 */
export function BaseMap({ center, zoom = 15, height = 480, onStyleReady, onMapCreated, children, style, compact }: BaseMapProps) {
  const { data: cfg } = usePublicConfig()
  const { message } = App.useApp()
  const ref = React.useRef<HTMLDivElement>(null)
  const mapRef = React.useRef<MlMap | null>(null)
  const [mode, setMode] = React.useState<'street' | 'satellite'>(() => (localStorage.getItem('ba-basemap') as 'street' | 'satellite') || 'street')
  const [poi, setPoi] = React.useState(() => localStorage.getItem('ba-poi') !== '0')
  const [fallback, setFallback] = React.useState(false)
  const fellBack = React.useRef(false)
  const readyCb = React.useRef(onStyleReady)
  readyCb.current = onStyleReady

  const basemapKey = fallback ? cfg?.fallbackBasemap || 'esri-street' : mode === 'satellite' ? cfg?.satelliteBasemap || 'esri' : cfg?.streetBasemap || 'osm'
  const effectivePoi = poi && (cfg?.poiEnabled ?? true)

  // Create once.
  React.useEffect(() => {
    if (!ref.current || mapRef.current) return
    const t0 = performance.now()
    const map = new maplibregl.Map({
      container: ref.current,
      style: styleFor(basemapKey, effectivePoi, cfg?.mapKey),
      center: center ?? DEFAULT_CENTER,
      zoom,
      attributionControl: { compact: true },
      maxZoom: 21,
    })
    map.addControl(new maplibregl.NavigationControl({ visualizePitch: false }), 'top-right')
    map.addControl(new maplibregl.ScaleControl({ unit: 'metric' }), 'bottom-left')
    map.addControl(new maplibregl.FullscreenControl(), 'top-right')
    map.addControl(new maplibregl.GeolocateControl({ positionOptions: { enableHighAccuracy: true }, trackUserLocation: false }), 'top-right')
    mapRef.current = map
    ;(window as unknown as { __baMap?: MlMap }).__baMap = map // exposed for E2E tests
    onMapCreated?.(map)
    map.once('load', () => track('map_load', 'web', Math.round(performance.now() - t0)))
    map.on('style.load', () => readyCb.current?.(map))
    const resize = new ResizeObserver(() => map.resize())
    resize.observe(ref.current)
    return () => {
      resize.disconnect()
      map.remove()
      mapRef.current = null
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Basemap switch: setStyle drops custom layers; style.load re-adds them via onStyleReady.
  const first = React.useRef(true)
  React.useEffect(() => {
    if (first.current) {
      first.current = false
      return
    }
    mapRef.current?.setStyle(styleFor(basemapKey, effectivePoi, cfg?.mapKey))
  }, [basemapKey, effectivePoi])

  // Fallback: > 30 % failed tiles within 10 s of a basemap load.
  React.useEffect(() => {
    const map = mapRef.current
    if (!map || fallback) return
    let ok = 0
    let fail = 0
    const start = Date.now()
    const onData = (e: maplibregl.MapSourceDataEvent) => {
      if (e.sourceId === 'base' && e.tile) ok++
    }
    const onError = (ev: unknown) => {
      const e = ev as { sourceId?: string; error?: Error }
      if (e.sourceId !== 'base' && !String(e.error?.message ?? '').includes('tile')) return
      fail++
      const total = ok + fail
      if (!fellBack.current && Date.now() - start < 10_000 && total >= 6 && fail / total > 0.3) {
        fellBack.current = true
        track('map_fallback', `${basemapKey} → ${cfg?.fallbackBasemap ?? 'esri-street'} (${fail}/${total})`)
        message.warning('Nền bản đồ chính tải lỗi, đã tự chuyển sang nền dự phòng')
        setFallback(true)
      }
    }
    map.on('sourcedata', onData)
    map.on('error', onError)
    return () => {
      map.off('sourcedata', onData)
      map.off('error', onError)
    }
  }, [basemapKey, fallback, cfg?.fallbackBasemap, message])

  return (
    <div style={{ position: 'relative', height, borderRadius: 8, overflow: 'hidden', ...style }}>
      <div ref={ref} style={{ position: 'absolute', inset: 0 }} data-testid="map" />
      {!compact && (
        <div className="ba-map-switch">
          <Segmented
            size="small"
            value={fallback ? 'street' : mode}
            onChange={(v) => {
              setFallback(false)
              fellBack.current = false
              setMode(v as 'street' | 'satellite')
              localStorage.setItem('ba-basemap', String(v))
            }}
            options={[
              { label: 'Bản đồ', value: 'street' },
              { label: 'Vệ tinh', value: 'satellite' },
            ]}
          />
          <Tooltip title="Hiện nhãn, điểm quan tâm (POI)">
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 4, fontSize: 12 }}>
              <Switch
                size="small"
                checked={poi}
                onChange={(v) => {
                  setPoi(v)
                  localStorage.setItem('ba-poi', v ? '1' : '0')
                }}
              />
              Nhãn
            </span>
          </Tooltip>
          {fallback && <span style={{ fontSize: 11, color: '#d46b08' }}>Đang dùng nền dự phòng</span>}
        </div>
      )}
      {children}
    </div>
  )
}

/** Add or replace a GeoJSON source's data, creating it if needed. */
export function setGeoJson(map: MlMap, id: string, data: GeoJsonObject, opts?: { cluster?: boolean }) {
  const src = map.getSource(id) as maplibregl.GeoJSONSource | undefined
  if (src) src.setData(data)
  else map.addSource(id, { type: 'geojson', data, ...(opts?.cluster ? { cluster: true, clusterRadius: 45, clusterMaxZoom: 16 } : {}) })
}

export function fitToGeoJson(map: MlMap, fc: FeatureCollection, padding = 40) {
  const b = new maplibregl.LngLatBounds()
  const add = (c: number[]) => b.extend([c[0], c[1]] as [number, number])
  const walk = (g: Geometry | null) => {
    if (!g) return
    if (g.type === 'Point') add(g.coordinates)
    else if (g.type === 'LineString' || g.type === 'MultiPoint') g.coordinates.forEach(add)
    else if (g.type === 'Polygon' || g.type === 'MultiLineString') g.coordinates.flat().forEach(add)
    else if (g.type === 'MultiPolygon') g.coordinates.flat(2).forEach(add)
    else if (g.type === 'GeometryCollection') g.geometries.forEach(walk)
  }
  fc.features.forEach((f) => walk(f.geometry))
  if (!b.isEmpty()) map.fitBounds(b, { padding, maxZoom: 18, duration: 0 })
}

/** Run fn now if the style is loaded, otherwise as soon as it is (avoids dropping layers added mid-load). */
export function whenStyleReady(map: MlMap, fn: (map: MlMap) => void) {
  if (map.isStyleLoaded()) return fn(map)
  const check = () => {
    if (!map.isStyleLoaded()) return
    map.off('styledata', check)
    map.off('idle', check)
    fn(map)
  }
  map.on('styledata', check)
  map.on('idle', check)
}
