import React from 'react'
import { Button, Space, Tooltip, Typography } from 'antd'
import { DeleteOutlined, EditOutlined, SwapOutlined } from '@ant-design/icons'
import type { Map as MlMap } from 'maplibre-gl'
import type { FeatureCollection, LineString, MultiPolygon, Polygon } from 'geojson'
import { TerraDraw, TerraDrawLineStringMode, TerraDrawPolygonMode, TerraDrawSelectMode, type GeoJSONStoreFeatures } from 'terra-draw'
import { TerraDrawMapLibreGLAdapter } from 'terra-draw-maplibre-gl-adapter'
import { BaseMap, fitToGeoJson, setGeoJson } from './BaseMap'
import { fmtNum } from '../../lib/format'

type Geom = LineString | Polygon | MultiPolygon

export interface GeometryEditorProps {
  kind: 'line' | 'polygon'
  value?: Geom | null
  onChange: (g: Geom | null) => void
  /** Context layer (other streets / boundaries) drawn underneath in grey. */
  context?: FeatureCollection
  height?: number | string
}

/** terra-draw rejects coordinates with more than 9 decimals; server doubles can carry 15+. 7 dp ≈ 1 cm. */
function roundCoords<T>(c: T): T {
  if (Array.isArray(c)) return (typeof c[0] === 'number' ? c.map((v: number) => Math.round(v * 1e7) / 1e7) : c.map(roundCoords)) as T
  return c
}

function lengthM(coords: number[][]) {
  let s = 0
  for (let i = 1; i < coords.length; i++) {
    const [x1, y1] = coords[i - 1]
    const [x2, y2] = coords[i]
    const k = Math.cos((((y1 + y2) / 2) * Math.PI) / 180)
    const dx = (x2 - x1) * 111320 * k
    const dy = (y2 - y1) * 110540
    s += Math.hypot(dx, dy)
  }
  return s
}

/**
 * DM-03 số hóa tuyến: vẽ LineString theo hướng đánh số, sửa đỉnh (kéo / thêm điểm giữa / xóa), đảo chiều,
 * hiển thị điểm đầu – điểm cuối và mũi tên hướng. DM-01: vẽ ranh giới Polygon.
 */
export function GeometryEditor({ kind, value, onChange, context, height = 460 }: GeometryEditorProps) {
  const drawRef = React.useRef<TerraDraw | null>(null)
  const mapRef = React.useRef<MlMap | null>(null)
  const [geom, setGeom] = React.useState<Geom | null>(value ?? null)
  const geomRef = React.useRef(geom)
  geomRef.current = geom
  const [mode, setMode] = React.useState<string>('select')

  const featureId = React.useRef<string | number | null>(null)

  const sync = React.useCallback(
    (g: Geom | null) => {
      setGeom(g)
      onChange(g)
      const map = mapRef.current
      if (!map || !map.getStyle()) return
      const feats: GeoJSON.Feature[] = []
      if (g?.type === 'LineString' && g.coordinates.length >= 2) {
        feats.push({ type: 'Feature', geometry: g, properties: { role: 'line' } })
        feats.push({ type: 'Feature', geometry: { type: 'Point', coordinates: g.coordinates[0] }, properties: { role: 'start', label: 'Điểm đầu' } })
        feats.push({ type: 'Feature', geometry: { type: 'Point', coordinates: g.coordinates[g.coordinates.length - 1] }, properties: { role: 'end', label: 'Điểm cuối' } })
      }
      setGeoJson(map, 'edit-deco', { type: 'FeatureCollection', features: feats })
    },
    [onChange],
  )

  const startDraw = React.useCallback(
    (map: MlMap) => {
      const prev = drawRef.current
      if (prev) {
        try {
          prev.stop()
        } catch {
          /* style replaced */
        }
      }
      const draw = new TerraDraw({
        adapter: new TerraDrawMapLibreGLAdapter({ map }),
        modes: [
          new TerraDrawSelectMode({
            flags: {
              linestring: { feature: { draggable: true, coordinates: { midpoints: true, draggable: true, deletable: true } } },
              polygon: { feature: { draggable: true, coordinates: { midpoints: true, draggable: true, deletable: true } } },
            },
          }),
          new TerraDrawLineStringMode({ styles: { lineStringColor: '#d4380d', lineStringWidth: 4 } }),
          new TerraDrawPolygonMode({ styles: { fillColor: '#722ed1', outlineColor: '#722ed1', fillOpacity: 0.15 } }),
        ],
      })
      draw.start()
      drawRef.current = draw
      const g = geomRef.current
      if (g) {
        const polys = (g.type === 'MultiPolygon' ? g.coordinates.map((c) => ({ type: 'Polygon' as const, coordinates: c })) : [g]).map((pg) => ({ ...pg, coordinates: roundCoords(pg.coordinates) }) as LineString | Polygon)
        const res = draw.addFeatures(polys.slice(0, 1).map((pg) => ({ type: 'Feature', geometry: pg, properties: { mode: pg.type === 'LineString' ? 'linestring' : 'polygon' } }) as GeoJSONStoreFeatures))
        featureId.current = (res[0] as { id?: string | number })?.id ?? null
      }
      draw.setMode('select')
      const read = () => {
        const snap = draw.getSnapshot().filter((f) => f.geometry.type === (kind === 'line' ? 'LineString' : 'Polygon'))
        const f = snap[snap.length - 1]
        if (snap.length > 1) {
          // keep only the latest drawn feature
          draw.removeFeatures(snap.slice(0, -1).map((x) => x.id!))
        }
        featureId.current = f?.id ?? null
        sync(f ? (f.geometry as Geom) : null)
      }
      draw.on('change', (_ids, type) => {
        if (type === 'update' || type === 'delete') read()
      })
      draw.on('finish', () => {
        read()
        draw.setMode('select')
        setMode('select')
      })

      // Decoration layers: start/end labels and direction arrows.
      setGeoJson(map, 'edit-deco', { type: 'FeatureCollection', features: [] })
      if (!map.getLayer('edit-arrows'))
        map.addLayer({
          id: 'edit-arrows',
          type: 'symbol',
          source: 'edit-deco',
          filter: ['==', ['get', 'role'], 'line'],
          layout: { 'symbol-placement': 'line', 'symbol-spacing': 80, 'text-field': '›', 'text-size': 26, 'text-keep-upright': false, 'text-font': ['Open Sans Bold'] },
          paint: { 'text-color': '#d4380d', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        })
      if (!map.getLayer('edit-ends'))
        map.addLayer({
          id: 'edit-ends',
          type: 'circle',
          source: 'edit-deco',
          filter: ['in', ['get', 'role'], ['literal', ['start', 'end']]],
          paint: { 'circle-radius': 7, 'circle-color': ['match', ['get', 'role'], 'start', '#389e0d', '#cf1322'], 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 },
        })
      if (!map.getLayer('edit-ends-label'))
        map.addLayer({
          id: 'edit-ends-label',
          type: 'symbol',
          source: 'edit-deco',
          filter: ['in', ['get', 'role'], ['literal', ['start', 'end']]],
          layout: { 'text-field': ['get', 'label'], 'text-size': 12, 'text-offset': [0, -1.5], 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#222', 'text-halo-color': '#fff', 'text-halo-width': 2 },
        })
      sync(geomRef.current)
    },
    [kind, sync],
  )

  const onStyleReady = (map: MlMap) => {
    mapRef.current = map
    if (context) {
      setGeoJson(map, 'edit-context', context)
      if (!map.getLayer('edit-context-line'))
        map.addLayer({ id: 'edit-context-line', type: 'line', source: 'edit-context', paint: { 'line-color': '#8c8c8c', 'line-width': 2, 'line-opacity': 0.7 } })
    }
    startDraw(map)
    const g = geomRef.current
    if (g) fitToGeoJson(map, { type: 'FeatureCollection', features: [{ type: 'Feature', geometry: g, properties: {} }] }, 60)
  }

  React.useEffect(() => () => drawRef.current?.stop(), [])

  const setDrawMode = (m: string) => {
    const d = drawRef.current
    if (!d) return
    if (m !== 'select' && featureId.current != null) {
      d.removeFeatures([featureId.current])
      featureId.current = null
      sync(null)
    }
    d.setMode(m)
    setMode(m)
  }

  const reverse = () => {
    const g = geomRef.current
    if (g?.type !== 'LineString') return
    const r: LineString = { type: 'LineString', coordinates: roundCoords([...g.coordinates].reverse()) }
    const d = drawRef.current
    if (d && featureId.current != null) {
      d.removeFeatures([featureId.current])
      const res = d.addFeatures([{ type: 'Feature', geometry: r, properties: { mode: 'linestring' } } as GeoJSONStoreFeatures])
      featureId.current = (res[0] as { id?: string | number })?.id ?? null
    }
    sync(r)
  }

  const clear = () => {
    const d = drawRef.current
    if (d && featureId.current != null) d.removeFeatures([featureId.current])
    featureId.current = null
    sync(null)
  }

  const info =
    geom?.type === 'LineString'
      ? `${geom.coordinates.length} đỉnh · dài ${fmtNum(lengthM(geom.coordinates))} m`
      : geom
        ? 'Đã có vùng ranh giới'
        : kind === 'line'
          ? 'Chưa có hình học — bấm "Vẽ tuyến" rồi click lần lượt từ điểm đầu đến điểm cuối, click đúp để kết thúc'
          : 'Chưa có ranh giới — bấm "Vẽ ranh giới", click các đỉnh, click vào đỉnh đầu để khép vùng'

  return (
    <div>
      <Space wrap style={{ marginBottom: 8 }}>
        <Button type={mode === (kind === 'line' ? 'linestring' : 'polygon') ? 'primary' : 'default'} icon={<EditOutlined />} onClick={() => setDrawMode(kind === 'line' ? 'linestring' : 'polygon')}>
          {kind === 'line' ? 'Vẽ tuyến (theo hướng đánh số)' : 'Vẽ ranh giới'}
        </Button>
        <Tooltip title="Kéo đỉnh để di chuyển, kéo điểm giữa để thêm đỉnh, chuột phải vào đỉnh để xóa">
          <Button type={mode === 'select' ? 'primary' : 'default'} ghost={mode === 'select'} onClick={() => setDrawMode('select')}>
            Sửa đỉnh
          </Button>
        </Tooltip>
        {kind === 'line' && (
          <Button icon={<SwapOutlined />} disabled={geom?.type !== 'LineString'} onClick={reverse}>
            Đảo chiều
          </Button>
        )}
        <Button icon={<DeleteOutlined />} danger disabled={!geom} onClick={clear}>
          Xóa hình
        </Button>
        <Typography.Text type="secondary">{info}</Typography.Text>
      </Space>
      <BaseMap height={height} onStyleReady={onStyleReady} />
    </div>
  )
}
