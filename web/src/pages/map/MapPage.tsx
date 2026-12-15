import React from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { App, Button, Card, Checkbox, Input, Select, Space, Typography } from 'antd'
import { PlusOutlined, ReloadOutlined } from '@ant-design/icons'
import * as maplibregl from 'maplibre-gl'
import type { Map as MlMap, GeoJSONSource, MapLayerMouseEvent } from 'maplibre-gl'
import type { FeatureCollection, Point } from 'geojson'
import { api, clean, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { useEnums, useHamlets, useStatuses, useStreetsLite } from '../../lib/meta'
import { fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'

const FILTERS = ['q', 'hamletId', 'streetId', 'numberStatus', 'reviewStage', 'plateStatus', 'kpi', 'ids'] as const

function esc(s: unknown) {
  return String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!)
}

/** BD-01 Bản đồ nền, BD-02 lớp tuyến, BD-03 lớp nhà theo trạng thái, BD-04 lọc trên bản đồ. */
export default function MapPage() {
  const [sp, setSp] = useSearchParams()
  const nav = useNavigate()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const { options } = useEnums()
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const statuses = useStatuses()
  const mapRef = React.useRef<MlMap | null>(null)
  const dataRef = React.useRef<{ houses?: FeatureCollection; streets?: FeatureCollection; bounds?: FeatureCollection }>({})
  const [layers, setLayers] = React.useState({ houses: true, streets: true, bounds: true, numbers: true })
  const [count, setCount] = React.useState<number>()
  const [loading, setLoading] = React.useState(false)
  const fitted = React.useRef(false)

  const filters = Object.fromEntries(FILTERS.map((k) => [k, sp.get(k) ?? undefined])) as Record<(typeof FILTERS)[number], string | undefined>
  const set = (patch: Record<string, string | undefined>) => {
    const n = new URLSearchParams(sp)
    Object.entries(patch).forEach(([k, v]) => (v ? n.set(k, v) : n.delete(k)))
    setSp(n, { replace: true })
  }

  const addLayers = React.useCallback((map: MlMap) => {
    const d = dataRef.current
    const below = () => (map.getLayer('houses-cluster') ? 'houses-cluster' : undefined)
    if (d.bounds) {
      setGeoJson(map, 'bounds', d.bounds)
      if (!map.getLayer('bounds-line'))
        map.addLayer({ id: 'bounds-line', type: 'line', source: 'bounds', paint: { 'line-color': '#722ed1', 'line-width': 1.5, 'line-dasharray': [3, 2] } }, below())
      if (!map.getLayer('bounds-label'))
        map.addLayer({
          id: 'bounds-label',
          type: 'symbol',
          source: 'bounds',
          layout: { 'text-field': ['get', 'name'], 'text-size': 13, 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#722ed1', 'text-halo-color': '#fff', 'text-halo-width': 2, 'text-opacity': 0.8 },
        }, below())
    }
    if (d.streets) {
      setGeoJson(map, 'streets', d.streets)
      if (!map.getLayer('streets-line'))
        map.addLayer({
          id: 'streets-line',
          type: 'line',
          source: 'streets',
          paint: { 'line-color': ['match', ['get', 'type'], 'Hem', '#13a8a8', '#0b5cab'], 'line-width': ['interpolate', ['linear'], ['zoom'], 13, 1.5, 18, ['match', ['get', 'type'], 'Hem', 4, 8]], 'line-opacity': 0.65 },
        }, below())
      if (!map.getLayer('streets-arrow'))
        map.addLayer({
          id: 'streets-arrow',
          type: 'symbol',
          source: 'streets',
          minzoom: 16,
          layout: { 'symbol-placement': 'line', 'symbol-spacing': 120, 'text-field': '›', 'text-size': 22, 'text-keep-upright': false, 'text-font': ['Open Sans Bold'] },
          paint: { 'text-color': '#0b3d91', 'text-halo-color': '#fff', 'text-halo-width': 1 },
        }, below())
      if (!map.getLayer('streets-label'))
        map.addLayer({
          id: 'streets-label',
          type: 'symbol',
          source: 'streets',
          layout: { 'symbol-placement': 'line', 'text-field': ['get', 'name'], 'text-size': 12, 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#0b3d91', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        }, below())
    }
    if (d.houses) {
      setGeoJson(map, 'houses', d.houses, { cluster: true })
      if (!map.getLayer('houses-cluster'))
        map.addLayer({
          id: 'houses-cluster',
          type: 'circle',
          source: 'houses',
          filter: ['has', 'point_count'],
          paint: {
            'circle-color': ['step', ['get', 'point_count'], '#69b1ff', 50, '#1677ff', 200, '#0b3d91'],
            'circle-radius': ['step', ['get', 'point_count'], 14, 50, 18, 200, 24],
            'circle-stroke-width': 2,
            'circle-stroke-color': '#fff',
          },
        })
      if (!map.getLayer('houses-cluster-count'))
        map.addLayer({
          id: 'houses-cluster-count',
          type: 'symbol',
          source: 'houses',
          filter: ['has', 'point_count'],
          layout: { 'text-field': ['get', 'point_count_abbreviated'], 'text-size': 12, 'text-font': ['Open Sans Bold'] },
          paint: { 'text-color': '#fff' },
        })
      if (!map.getLayer('houses-point'))
        map.addLayer({
          id: 'houses-point',
          type: 'circle',
          source: 'houses',
          filter: ['!', ['has', 'point_count']],
          paint: {
            'circle-color': ['get', 'c'],
            'circle-radius': ['interpolate', ['linear'], ['zoom'], 14, 4, 19, 9],
            'circle-stroke-width': ['case', ['get', 'w'], 3, ['get', 'rs'], 3, 1.5],
            'circle-stroke-color': ['case', ['get', 'w'], '#f5222d', ['get', 'rs'], '#c41d7f', '#ffffff'],
          },
        })
      if (!map.getLayer('houses-number'))
        map.addLayer({
          id: 'houses-number',
          type: 'symbol',
          source: 'houses',
          minzoom: 17.5,
          filter: ['!', ['has', 'point_count']],
          layout: { 'text-field': ['coalesce', ['get', 'n'], '?'], 'text-size': 11, 'text-offset': [0, 1.2], 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#222', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        })
    }
    applyVisibility(map)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const layersRef = React.useRef(layers)
  layersRef.current = layers
  const applyVisibility = (map: MlMap) => {
    const l = layersRef.current
    const vis = (on: boolean) => (on ? 'visible' : 'none')
    const setVis = (id: string, on: boolean) => map.getLayer(id) && map.setLayoutProperty(id, 'visibility', vis(on))
    ;['houses-cluster', 'houses-cluster-count', 'houses-point'].forEach((id) => setVis(id, l.houses))
    setVis('houses-number', l.houses && l.numbers)
    ;['streets-line', 'streets-arrow', 'streets-label'].forEach((id) => setVis(id, l.streets))
    ;['bounds-line', 'bounds-label'].forEach((id) => setVis(id, l.bounds))
  }
  React.useEffect(() => {
    if (mapRef.current) applyVisibility(mapRef.current)
  }, [layers])

  // Static layers once.
  React.useEffect(() => {
    Promise.all([api.get('/streets/geojson'), api.get('/admin-units/boundaries')])
      .then(([s, b]) => {
        dataRef.current.streets = s.data
        dataRef.current.bounds = b.data
        if (mapRef.current) whenStyleReady(mapRef.current, addLayers)
      })
      .catch((e) => message.error(errMsg(e)))
  }, [addLayers, message])

  // Houses by filter.
  const params = clean({ ...filters, ids: undefined })
  const ids = filters.ids
  const key = JSON.stringify(params) + (ids ?? '')
  React.useEffect(() => {
    setLoading(true)
    const p: Record<string, unknown> = { ...params }
    const qs = new URLSearchParams(p as Record<string, string>)
    if (ids) ids.split(',').forEach((i) => qs.append('ids', i))
    api
      .get<FeatureCollection>('/houses/map?' + qs.toString())
      .then((r) => {
        dataRef.current.houses = r.data
        setCount(r.data.features.length)
        const map = mapRef.current
        if (map) whenStyleReady(map, addLayers)
        const focus = sp.get('focus')
        if (map && focus) {
          const f = r.data.features.find((x) => x.properties?.id === focus)
          if (f) map.jumpTo({ center: (f.geometry as Point).coordinates as [number, number], zoom: 19 })
        } else if (map && r.data.features.length && (!fitted.current || ids || filters.streetId || filters.hamletId)) {
          fitToGeoJson(map, r.data, 60)
          fitted.current = true
        }
      })
      .catch((e) => message.error(errMsg(e)))
      .finally(() => setLoading(false))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  const onMapCreated = (map: MlMap) => {
    mapRef.current = map
    map.on('click', 'houses-cluster', async (e: MapLayerMouseEvent) => {
      const f = e.features?.[0]
      if (!f) return
      const src = map.getSource('houses') as GeoJSONSource
      const zoom = await src.getClusterExpansionZoom(f.properties.cluster_id)
      map.easeTo({ center: (f.geometry as Point).coordinates as [number, number], zoom })
    })
    map.on('click', 'houses-point', (e: MapLayerMouseEvent) => {
      const f = e.features?.[0]
      if (!f) return
      const p = f.properties as Record<string, unknown>
      new maplibregl.Popup({ maxWidth: '300px' })
        .setLngLat((f.geometry as Point).coordinates as [number, number])
        .setHTML(
          `<div style="font-size:13px"><b style="font-size:15px">${p.n ? 'Số ' + esc(p.n) : 'Chưa có số'}</b> — ${esc(p.s)}<br/>${esc(p.o)}<br/><span style="opacity:.7">${esc(p.code)}</span>${
            p.w ? '<br/><span style="color:#f5222d">⚠ Cảnh báo quy tắc</span>' : ''
          }${p.rs ? '<br/><span style="color:#c41d7f">Cần khảo sát lại</span>' : ''}<br/><a href="/houses/${esc(p.id)}" data-nav="1">Mở hồ sơ →</a></div>`,
        )
        .addTo(map)
    })
    map.on('click', 'streets-line', (e: MapLayerMouseEvent) => {
      if (map.queryRenderedFeatures(e.point, { layers: ['houses-point', 'houses-cluster'] }).length) return
      const p = e.features?.[0]?.properties as Record<string, unknown> | undefined
      if (!p) return
      new maplibregl.Popup()
        .setLngLat(e.lngLat)
        .setHTML(`<div style="font-size:13px"><b>${esc(p.name)}</b><br/>Dài ${fmtNum(Number(p.lengthM))} m · số lẻ bên ${p.oddSide === 'Left' ? 'trái' : 'phải'}<br/><a href="/houses?streetId=${esc(p.id)}" data-nav="1">Danh sách nhà trên tuyến →</a></div>`)
        .addTo(map)
    })
    ;['houses-point', 'houses-cluster', 'streets-line'].forEach((l) => {
      map.on('mouseenter', l, () => (map.getCanvas().style.cursor = 'pointer'))
      map.on('mouseleave', l, () => (map.getCanvas().style.cursor = ''))
    })
    // Right click → "Lập hồ sơ tại đây".
    map.on('contextmenu', (e) => {
      if (!can('house.create')) return
      const el = document.createElement('div')
      el.innerHTML = `<a href="#" style="font-size:13px">+ Lập hồ sơ nhà tại vị trí này</a>`
      el.querySelector('a')!.addEventListener('click', (ev) => {
        ev.preventDefault()
        nav(`/houses/new?lng=${e.lngLat.lng}&lat=${e.lngLat.lat}`)
      })
      new maplibregl.Popup().setLngLat(e.lngLat).setDOMContent(el).addTo(map)
    })
    // SPA navigation for popup links.
    map.getContainer().addEventListener('click', (ev) => {
      const a = (ev.target as HTMLElement).closest('a[data-nav]') as HTMLAnchorElement | null
      if (a) {
        ev.preventDefault()
        nav(a.getAttribute('href')!)
      }
    })
  }

  const legend = (statuses.data ?? []).filter((s) => s.group === 'HouseNumber')

  return (
    <div>
      <PageHeader
        title="Bản đồ số"
        sub={count !== undefined ? `${fmtNum(count)} điểm nhà theo bộ lọc · chuột phải để lập hồ sơ tại vị trí` : undefined}
        extra={
          <>
            {can('house.create') && (
              <Button icon={<PlusOutlined />} onClick={() => nav('/houses/new')}>
                Lập hồ sơ
              </Button>
            )}
            <Button onClick={() => nav('/houses?' + new URLSearchParams(clean(filters) as Record<string, string>).toString())}>Xem danh sách theo bộ lọc</Button>
          </>
        }
      />
      <Card size="small" style={{ marginBottom: 8 }}>
        <Space wrap>
          <Input.Search allowClear placeholder="Tìm số nhà + tên đường, chủ hộ, mã" style={{ width: 280 }} defaultValue={filters.q} onSearch={(v) => set({ q: v || undefined })} />
          <Select allowClear placeholder="Khu phố" style={{ width: 130 }} value={filters.hamletId} onChange={(v) => set({ hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          <Select
            allowClear
            showSearch
            optionFilterProp="label"
            placeholder="Tuyến"
            style={{ width: 200 }}
            value={filters.streetId}
            onChange={(v) => set({ streetId: v })}
            options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
          />
          <Select allowClear placeholder="Trạng thái số" style={{ width: 150 }} value={filters.numberStatus} onChange={(v) => set({ numberStatus: v })} options={options('NumberStatus')} />
          <Select allowClear placeholder="Giai đoạn duyệt" style={{ width: 140 }} value={filters.reviewStage} onChange={(v) => set({ reviewStage: v })} options={options('ReviewStage')} />
          <Select
            allowClear
            placeholder="Chỉ hiện"
            style={{ width: 170 }}
            value={filters.kpi}
            onChange={(v) => set({ kpi: v })}
            options={[
              { value: 'warning', label: 'Có cảnh báo quy tắc' },
              { value: 'resurvey', label: 'Cần khảo sát lại' },
              { value: 'noPlate', label: 'Chưa gắn biển' },
              { value: 'waitCheck', label: 'Chờ kiểm tra' },
            ]}
          />
          {filters.ids && <Button onClick={() => set({ ids: undefined })}>Bỏ lọc nhà đã chọn</Button>}
          <Button icon={<ReloadOutlined />} loading={loading} onClick={() => setSp(new URLSearchParams(sp), { replace: true })} />
          <Typography.Text type="secondary">Lớp:</Typography.Text>
          <Checkbox checked={layers.houses} onChange={(e) => setLayers({ ...layers, houses: e.target.checked })}>
            Nhà
          </Checkbox>
          <Checkbox checked={layers.numbers} onChange={(e) => setLayers({ ...layers, numbers: e.target.checked })}>
            Số nhà
          </Checkbox>
          <Checkbox checked={layers.streets} onChange={(e) => setLayers({ ...layers, streets: e.target.checked })}>
            Tuyến
          </Checkbox>
          <Checkbox checked={layers.bounds} onChange={(e) => setLayers({ ...layers, bounds: e.target.checked })}>
            Ranh giới
          </Checkbox>
        </Space>
      </Card>
      <BaseMap height="calc(100vh - 250px)" style={{ minHeight: 420 }} onMapCreated={onMapCreated} onStyleReady={addLayers}>
        <div className="ba-map-legend">
          {legend.map((s) => (
            <div key={s.id}>
              <span className="dot" style={{ background: s.colorHex }} />
              {s.name}
            </div>
          ))}
          <div>
            <span className="dot" style={{ background: '#fff', border: '3px solid #f5222d' }} />
            Cảnh báo quy tắc
          </div>
          <div>
            <span className="dot" style={{ background: '#fff', border: '3px solid #c41d7f' }} />
            Cần khảo sát lại
          </div>
        </div>
      </BaseMap>
    </div>
  )
}
