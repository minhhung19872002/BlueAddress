import React from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { App, Button, Card, Checkbox, Dropdown, Empty, Input, List, Radio, Segmented, Select, Space, Spin, Switch, Tabs, Tag, Tooltip, Typography } from 'antd'
import {
  AimOutlined, CloseOutlined, DownloadOutlined, EnvironmentOutlined, MenuFoldOutlined, MenuUnfoldOutlined, NodeIndexOutlined, PlusOutlined, RadarChartOutlined, ReloadOutlined,
} from '@ant-design/icons'
import * as maplibregl from 'maplibre-gl'
import type { Map as MlMap, GeoJSONSource, MapLayerMouseEvent } from 'maplibre-gl'
import type { Feature, FeatureCollection, Point } from 'geojson'
import { api, clean, download, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { ChoroLegend, drawChoropleth, METRIC_LABEL, setChoroplethVisible, type ChoroMetric, type HamletStat } from '../../components/map/choropleth'
import { useEnums, useHamlets, usePublicConfig, useStatuses, useStreetsLite } from '../../lib/meta'
import { fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { circle, fmtDistance, fmtDuration, numberKey } from './mapTools'

const FILTERS = ['q', 'hamletId', 'streetId', 'numberStatus', 'reviewStage', 'plateStatus', 'kpi', 'ids'] as const

function esc(s: unknown) {
  return String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!)
}

interface HouseProps { id: string; n?: string; code: string; s?: string; o?: string; c: string; w?: boolean; rs?: boolean }
interface Nearby { id: string; houseCode: string; currentNumber?: string; newAddress?: string; street?: string; ownerName?: string; color?: string; lng: number; lat: number; distanceM: number }
interface Route { distanceM: number; durationS: number; coordinates: number[][]; steps: { instruction: string; distanceM: number; location: number[] }[]; provider: string; googleMapsUrl: string }
type Pick = 'none' | 'nearby' | 'routeFrom'
type Target = { lng: number; lat: number; label: string }

const EMPTY: FeatureCollection = { type: 'FeatureCollection', features: [] }

/**
 * BD-01 nền + dự phòng, BD-02 lớp nhà theo trạng thái (gom cụm), BD-03 tra cứu lân cận 500 m, BD-04 danh sách đồng bộ với vùng nhìn,
 * BD-05 phân vùng đợt, tìm kiếm + chỉ đường OSRM (tiêu chí 17), bản đồ chuyên đề (tiêu chí 16), xuất GeoJSON / KML (tình huống 12).
 */
export default function MapPage() {
  const [sp, setSp] = useSearchParams()
  const nav = useNavigate()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const { options } = useEnums()
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const statuses = useStatuses()
  const cfg = usePublicConfig()
  const mapRef = React.useRef<MlMap | null>(null)
  const dataRef = React.useRef<{ houses?: FeatureCollection; streets?: FeatureCollection; bounds?: FeatureCollection; zones?: FeatureCollection; choro?: HamletStat[] }>({})
  const [layers, setLayers] = React.useState({ houses: true, streets: true, bounds: true, numbers: true, zones: false, choro: false })
  const [metric, setMetric] = React.useState<ChoroMetric>('numberedPct')
  const [count, setCount] = React.useState<number>()
  const [loading, setLoading] = React.useState(false)
  const fitted = React.useRef(false)

  // Side panel (BD-04 list, BD-03 nearby, directions)
  const [panel, setPanel] = React.useState(true)
  const [tab, setTab] = React.useState<'list' | 'nearby' | 'route'>('list')
  const [onlyInView, setOnlyInView] = React.useState(true)
  const [visible, setVisible] = React.useState<HouseProps[]>([])
  const [pick, setPickState] = React.useState<Pick>('none')
  const pickRef = React.useRef<Pick>('none')
  const housePopupRef = React.useRef<((p: Record<string, unknown>, lng: number, lat: number) => void) | null>(null)
  const focusShown = React.useRef(false)
  const pendingFocus = React.useRef<{ p: Record<string, unknown>; lng: number; lat: number } | null>(null)
  const setPick = (p: Pick) => { pickRef.current = p; setPickState(p); if (mapRef.current) mapRef.current.getCanvas().style.cursor = p === 'none' ? '' : 'crosshair' }
  const [near, setNear] = React.useState<{ lng: number; lat: number; radius: number; items?: Nearby[]; loading?: boolean } | null>(null)
  const [radius, setRadius] = React.useState(500)
  const [target, setTarget] = React.useState<Target | null>(null)
  const [fromMode, setFromMode] = React.useState<'office' | 'me' | 'map'>('office')
  const [fromPoint, setFromPoint] = React.useState<[number, number] | null>(null)
  const [profile, setProfile] = React.useState<'driving' | 'foot'>('driving')
  const [route, setRoute] = React.useState<Route | null>(null)
  const [routing, setRouting] = React.useState(false)

  const filters = Object.fromEntries(FILTERS.map((k) => [k, sp.get(k) ?? undefined])) as Record<(typeof FILTERS)[number], string | undefined>
  const set = (patch: Record<string, string | undefined>) => {
    const n = new URLSearchParams(sp)
    Object.entries(patch).forEach(([k, v]) => (v ? n.set(k, v) : n.delete(k)))
    setSp(n, { replace: true })
  }

  const layersRef = React.useRef(layers)
  layersRef.current = layers
  const metricRef = React.useRef(metric)
  metricRef.current = metric

  const applyVisibility = (map: MlMap) => {
    const l = layersRef.current
    const vis = (on: boolean) => (on ? 'visible' : 'none')
    const setVis = (id: string, on: boolean) => map.getLayer(id) && map.setLayoutProperty(id, 'visibility', vis(on))
    ;['houses-cluster', 'houses-cluster-count', 'houses-point'].forEach((id) => setVis(id, l.houses))
    setVis('houses-number', l.houses && l.numbers)
    ;['streets-line', 'streets-arrow', 'streets-label'].forEach((id) => setVis(id, l.streets))
    ;['bounds-line', 'bounds-label'].forEach((id) => setVis(id, l.bounds && !l.choro))
    ;['zones-fill', 'zones-line', 'zones-street', 'zones-label'].forEach((id) => setVis(id, l.zones))
    setChoroplethVisible(map, l.choro)
  }

  const addLayers = React.useCallback((map: MlMap) => {
    const d = dataRef.current
    const below = () => (map.getLayer('houses-cluster') ? 'houses-cluster' : undefined)
    if (d.bounds && d.choro && layersRef.current.choro) drawChoropleth(map, d.bounds, d.choro, metricRef.current, map.getLayer('streets-line') ? 'streets-line' : below())
    if (d.bounds) {
      setGeoJson(map, 'bounds', d.bounds)
      if (!map.getLayer('bounds-line'))
        map.addLayer({ id: 'bounds-line', type: 'line', source: 'bounds', paint: { 'line-color': '#722ed1', 'line-width': 1.5, 'line-dasharray': [3, 2] } }, below())
      if (!map.getLayer('bounds-label'))
        map.addLayer({
          id: 'bounds-label', type: 'symbol', source: 'bounds',
          layout: { 'text-field': ['get', 'name'], 'text-size': 13, 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#722ed1', 'text-halo-color': '#fff', 'text-halo-width': 2, 'text-opacity': 0.8 },
        }, below())
    }
    if (d.zones) {
      setGeoJson(map, 'zones', d.zones)
      if (!map.getLayer('zones-fill')) {
        map.addLayer({ id: 'zones-fill', type: 'fill', source: 'zones', filter: ['==', ['get', 'kind'], 'zone'], paint: { 'fill-color': ['get', 'color'], 'fill-opacity': 0.12 } }, below())
        map.addLayer({ id: 'zones-line', type: 'line', source: 'zones', filter: ['==', ['get', 'kind'], 'zone'], paint: { 'line-color': ['get', 'color'], 'line-width': 2.5 } }, below())
        map.addLayer({ id: 'zones-street', type: 'line', source: 'zones', filter: ['==', ['get', 'kind'], 'street'], paint: { 'line-color': ['get', 'color'], 'line-width': 6, 'line-opacity': 0.7 } }, below())
      }
    }
    if (d.streets) {
      setGeoJson(map, 'streets', d.streets)
      if (!map.getLayer('streets-line'))
        map.addLayer({
          id: 'streets-line', type: 'line', source: 'streets',
          paint: { 'line-color': ['match', ['get', 'type'], 'Hem', '#13a8a8', '#0b5cab'], 'line-width': ['interpolate', ['linear'], ['zoom'], 13, 1.5, 18, ['match', ['get', 'type'], 'Hem', 4, 8]], 'line-opacity': 0.65 },
        }, below())
      if (!map.getLayer('streets-arrow'))
        map.addLayer({
          id: 'streets-arrow', type: 'symbol', source: 'streets', minzoom: 16,
          layout: { 'symbol-placement': 'line', 'symbol-spacing': 120, 'text-field': '›', 'text-size': 22, 'text-keep-upright': false, 'text-font': ['Open Sans Bold'] },
          paint: { 'text-color': '#0b3d91', 'text-halo-color': '#fff', 'text-halo-width': 1 },
        }, below())
      if (!map.getLayer('streets-label'))
        map.addLayer({
          id: 'streets-label', type: 'symbol', source: 'streets',
          layout: { 'symbol-placement': 'line', 'text-field': ['get', 'name'], 'text-size': 12, 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#0b3d91', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        }, below())
    }
    if (d.zones && !map.getLayer('zones-label'))
      map.addLayer({
        id: 'zones-label', type: 'symbol', source: 'zones', filter: ['==', ['get', 'kind'], 'zone'],
        layout: { 'text-field': ['concat', ['get', 'name'], '\n', ['get', 'assignees'], ' · ', ['to-string', ['get', 'progress']], '%'], 'text-size': 12, 'text-font': ['Open Sans Semibold'] },
        paint: { 'text-color': '#111', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
      })
    // Route + nearby overlays (below the houses so points stay clickable).
    for (const id of ['route', 'nearby']) if (!map.getSource(id)) setGeoJson(map, id, EMPTY)
    if (!map.getLayer('route-casing')) {
      map.addLayer({ id: 'nearby-fill', type: 'fill', source: 'nearby', filter: ['==', ['geometry-type'], 'Polygon'], paint: { 'fill-color': '#fa8c16', 'fill-opacity': 0.08 } }, below())
      map.addLayer({ id: 'nearby-line', type: 'line', source: 'nearby', filter: ['==', ['geometry-type'], 'Polygon'], paint: { 'line-color': '#fa8c16', 'line-width': 2, 'line-dasharray': [2, 2] } }, below())
      map.addLayer({ id: 'route-casing', type: 'line', source: 'route', filter: ['==', ['geometry-type'], 'LineString'], layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': '#ffffff', 'line-width': 9 } }, below())
      map.addLayer({ id: 'route-line', type: 'line', source: 'route', filter: ['==', ['geometry-type'], 'LineString'], layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': '#1677ff', 'line-width': 5 } }, below())
      map.addLayer({
        id: 'route-ends', type: 'circle', source: 'route', filter: ['==', ['geometry-type'], 'Point'],
        paint: { 'circle-radius': 8, 'circle-color': ['match', ['get', 'end'], 'from', '#52c41a', '#f5222d'], 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 },
      })
    }
    if (d.houses) {
      setGeoJson(map, 'houses', d.houses, { cluster: true })
      if (!map.getLayer('houses-cluster'))
        map.addLayer({
          id: 'houses-cluster', type: 'circle', source: 'houses', filter: ['has', 'point_count'],
          paint: {
            'circle-color': ['step', ['get', 'point_count'], '#69b1ff', 50, '#1677ff', 200, '#0b3d91'],
            'circle-radius': ['step', ['get', 'point_count'], 14, 50, 18, 200, 24], 'circle-stroke-width': 2, 'circle-stroke-color': '#fff',
          },
        })
      if (!map.getLayer('houses-cluster-count'))
        map.addLayer({
          id: 'houses-cluster-count', type: 'symbol', source: 'houses', filter: ['has', 'point_count'],
          layout: { 'text-field': ['get', 'point_count_abbreviated'], 'text-size': 12, 'text-font': ['Open Sans Bold'] }, paint: { 'text-color': '#fff' },
        })
      if (!map.getLayer('houses-point'))
        map.addLayer({
          id: 'houses-point', type: 'circle', source: 'houses', filter: ['!', ['has', 'point_count']],
          paint: {
            'circle-color': ['get', 'c'], 'circle-radius': ['interpolate', ['linear'], ['zoom'], 14, 4, 19, 9],
            'circle-stroke-width': ['case', ['get', 'w'], 3, ['get', 'rs'], 3, 1.5],
            'circle-stroke-color': ['case', ['get', 'w'], '#f5222d', ['get', 'rs'], '#c41d7f', '#ffffff'],
          },
        })
      if (!map.getLayer('houses-number'))
        map.addLayer({
          id: 'houses-number', type: 'symbol', source: 'houses', minzoom: 17.5, filter: ['!', ['has', 'point_count']],
          layout: { 'text-field': ['coalesce', ['get', 'n'], '?'], 'text-size': 11, 'text-offset': [0, 1.2], 'text-font': ['Open Sans Semibold'] },
          paint: { 'text-color': '#222', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        })
      if (!map.getSource('sel')) setGeoJson(map, 'sel', EMPTY)
      if (!map.getLayer('sel'))
        map.addLayer({ id: 'sel', type: 'circle', source: 'sel', paint: { 'circle-radius': 14, 'circle-color': 'rgba(0,0,0,0)', 'circle-stroke-color': '#fa541c', 'circle-stroke-width': 3 } })
    }
    applyVisibility(map)
    refreshVisible()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  React.useEffect(() => {
    const m = mapRef.current
    if (!m) return
    if (layers.choro && dataRef.current.bounds && dataRef.current.choro) whenStyleReady(m, addLayers)
    applyVisibility(m)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [layers, metric])

  // Static layers once (streets, hamlet boundaries, campaign zones, choropleth stats).
  React.useEffect(() => {
    Promise.all([api.get('/streets/geojson'), api.get('/admin-units/boundaries'), api.get('/map/zones').catch(() => ({ data: EMPTY })), api.get<HamletStat[]>('/map/choropleth').catch(() => ({ data: [] }))])
      .then(([s, b, z, c]) => {
        Object.assign(dataRef.current, { streets: s.data, bounds: b.data, zones: z.data, choro: c.data })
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
    const qs = new URLSearchParams(params as Record<string, string>)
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
          if (f) {
            const [lng, lat] = (f.geometry as Point).coordinates
            map.jumpTo({ center: [lng, lat], zoom: 19 })
            if (!focusShown.current) {
              focusShown.current = true
              const props = f.properties as Record<string, unknown>
              // Map handlers may not be registered yet (data can arrive first): open when they are.
              if (housePopupRef.current) whenStyleReady(map, () => housePopupRef.current!(props, lng, lat))
              else pendingFocus.current = { p: props, lng, lat }
            }
          }
        } else if (map && r.data.features.length && (!fitted.current || ids || filters.streetId || filters.hamletId)) {
          fitToGeoJson(map, r.data, 60)
          fitted.current = true
        }
        refreshVisible()
      })
      .catch((e) => message.error(errMsg(e)))
      .finally(() => setLoading(false))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  // BD-04: list follows the visible map area.
  const onlyInViewRef = React.useRef(onlyInView)
  onlyInViewRef.current = onlyInView
  const refreshVisible = () => {
    const map = mapRef.current
    const fs = (dataRef.current.houses?.features ?? []) as Feature<Point, HouseProps>[]
    const b = map?.getBounds()
    const inView = onlyInViewRef.current && b ? fs.filter((f) => b.contains(f.geometry.coordinates as [number, number])) : fs
    setVisible(inView.map((f) => ({ ...f.properties })).sort((a, b2) => (a.s ?? '').localeCompare(b2.s ?? '', 'vi') || numberKey(a.n)[0] - numberKey(b2.n)[0] || String(numberKey(a.n)[1]).localeCompare(String(numberKey(b2.n)[1]))))
  }
  React.useEffect(refreshVisible, [onlyInView]) // eslint-disable-line react-hooks/exhaustive-deps

  const select = (id: string, fly = true) => {
    const map = mapRef.current
    const f = dataRef.current.houses?.features.find((x) => x.properties?.id === id)
    if (!map || !f) return
    setGeoJson(map, 'sel', { type: 'FeatureCollection', features: [f] })
    if (fly) map.flyTo({ center: (f.geometry as Point).coordinates as [number, number], zoom: Math.max(map.getZoom(), 18.5) })
  }

  // ---------- BD-03 nearby ----------
  const runNearby = async (lng: number, lat: number, r = radius) => {
    setPanel(true)
    setTab('nearby')
    setNear({ lng, lat, radius: r, loading: true })
    const map = mapRef.current
    if (map) setGeoJson(map, 'nearby', { type: 'FeatureCollection', features: [circle(lng, lat, r)] })
    try {
      const items = (await api.get<Nearby[]>('/map/nearby', { params: { lng, lat, radius: r } })).data
      setNear({ lng, lat, radius: r, items })
      if (map) map.fitBounds([[lng - r / 100_000, lat - r / 110_000], [lng + r / 100_000, lat + r / 110_000]], { padding: 30, duration: 400 })
    } catch (e) {
      message.error(errMsg(e))
      setNear(null)
    }
  }
  const clearNearby = () => {
    setNear(null)
    if (mapRef.current) setGeoJson(mapRef.current, 'nearby', EMPTY)
  }

  // ---------- directions ----------
  const office = cfg.data?.officeLocation
  const runRoute = async (to: Target, mode = fromMode, pt = fromPoint, prof = profile) => {
    let from: [number, number] | null = null
    if (mode === 'office') from = office ?? null
    if (mode === 'map') from = pt
    if (mode === 'me') {
      from = await new Promise<[number, number] | null>((res) =>
        navigator.geolocation ? navigator.geolocation.getCurrentPosition((p) => res([p.coords.longitude, p.coords.latitude]), () => res(null), { timeout: 10000, enableHighAccuracy: true }) : res(null))
      if (!from) { message.warning('Không lấy được vị trí hiện tại, hãy cho phép định vị hoặc chọn điểm khác'); return }
    }
    if (!from) { message.info('Chọn điểm xuất phát trên bản đồ'); setPick('routeFrom'); return }
    setRouting(true)
    try {
      const r = (await api.get<Route>('/map/route', { params: { fromLng: from[0], fromLat: from[1], toLng: to.lng, toLat: to.lat, profile: prof } })).data
      setRoute(r)
      const map = mapRef.current
      if (map) {
        const fc: FeatureCollection = {
          type: 'FeatureCollection',
          features: [
            { type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: r.coordinates } },
            { type: 'Feature', properties: { end: 'from' }, geometry: { type: 'Point', coordinates: from } },
            { type: 'Feature', properties: { end: 'to' }, geometry: { type: 'Point', coordinates: [to.lng, to.lat] } },
          ],
        }
        setGeoJson(map, 'route', fc)
        fitToGeoJson(map, fc, 60)
      }
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setRouting(false)
    }
  }
  const startRoute = (t: Target) => {
    setTarget(t)
    setPanel(true)
    setTab('route')
    runRoute(t)
  }
  const clearRoute = () => {
    setRoute(null)
    setTarget(null)
    if (mapRef.current) setGeoJson(mapRef.current, 'route', EMPTY)
  }

  // Map handlers are registered once → they read live values through refs.
  const handlers = React.useRef({ runNearby, startRoute, setFromPoint, runRoute, target, fromMode, profile, select })
  handlers.current = { runNearby, startRoute, setFromPoint, runRoute, target, fromMode, profile, select }

  const onMapCreated = (map: MlMap) => {
    mapRef.current = map
    map.on('moveend', () => refreshVisible())
    map.on('click', (e) => {
      const p = pickRef.current
      if (p === 'nearby') {
        setPick('none')
        handlers.current.runNearby(e.lngLat.lng, e.lngLat.lat)
      } else if (p === 'routeFrom') {
        setPick('none')
        const pt: [number, number] = [e.lngLat.lng, e.lngLat.lat]
        handlers.current.setFromPoint(pt)
        if (handlers.current.target) handlers.current.runRoute(handlers.current.target, 'map', pt, handlers.current.profile)
      }
    })
    map.on('click', 'houses-cluster', async (e: MapLayerMouseEvent) => {
      if (pickRef.current !== 'none') return
      const f = e.features?.[0]
      if (!f) return
      const zoom = await (map.getSource('houses') as GeoJSONSource).getClusterExpansionZoom(f.properties.cluster_id)
      map.easeTo({ center: (f.geometry as Point).coordinates as [number, number], zoom })
    })
    // House popup: on click, and for /map?focus=<id> (BD-02 "chọn nhà bất kỳ, hiển thị vị trí").
    const showHousePopup = (p: Record<string, unknown>, lng: number, lat: number) => {
      handlers.current.select(String(p.id), false)
      const el = document.createElement('div')
      el.style.fontSize = '13px'
      el.innerHTML = `<b style="font-size:15px">${p.n ? 'Số ' + esc(p.n) : 'Chưa có số'}</b> — ${esc(p.s)}<br/>${esc(p.o)}<br/><span style="opacity:.7">${esc(p.code)}</span>${
        p.w ? '<br/><span style="color:#f5222d">⚠ Cảnh báo quy tắc</span>' : ''}${p.rs ? '<br/><span style="color:#c41d7f">Cần khảo sát lại</span>' : ''}
        <div style="display:flex;gap:10px;margin-top:6px;flex-wrap:wrap"><a href="/houses/${esc(p.id)}" data-nav="1">Xem hồ sơ</a><a href="#" data-act="route">Chỉ đường</a><a href="#" data-act="near">Nhà lân cận</a></div>`
      el.querySelector('[data-act=route]')!.addEventListener('click', (ev) => {
        ev.preventDefault()
        handlers.current.startRoute({ lng, lat, label: `${p.n ? 'Số ' + p.n + ' ' : ''}${p.s ?? ''}`.trim() || String(p.code) })
      })
      el.querySelector('[data-act=near]')!.addEventListener('click', (ev) => {
        ev.preventDefault()
        handlers.current.runNearby(lng, lat)
      })
      new maplibregl.Popup({ maxWidth: '300px' }).setLngLat([lng, lat]).setDOMContent(el).addTo(map)
    }
    housePopupRef.current = showHousePopup
    if (pendingFocus.current) {
      const f = pendingFocus.current
      pendingFocus.current = null
      showHousePopup(f.p, f.lng, f.lat)
    }
    map.on('click', 'houses-point', (e: MapLayerMouseEvent) => {
      if (pickRef.current !== 'none') return
      const f = e.features?.[0]
      if (!f) return
      const [lng, lat] = (f.geometry as Point).coordinates
      showHousePopup(f.properties as Record<string, unknown>, lng, lat)
    })
    map.on('click', 'streets-line', (e: MapLayerMouseEvent) => {
      if (pickRef.current !== 'none') return
      if (map.queryRenderedFeatures(e.point, { layers: ['houses-point', 'houses-cluster'] }).length) return
      const p = e.features?.[0]?.properties as Record<string, unknown> | undefined
      if (!p) return
      new maplibregl.Popup()
        .setLngLat(e.lngLat)
        .setHTML(`<div style="font-size:13px"><b>${esc(p.name)}</b><br/>Dài ${fmtNum(Number(p.lengthM))} m · số lẻ bên ${p.oddSide === 'Left' ? 'trái' : 'phải'}<br/><a href="/houses?streetId=${esc(p.id)}" data-nav="1">Danh sách nhà trên tuyến →</a></div>`)
        .addTo(map)
    })
    map.on('click', 'zones-fill', (e: MapLayerMouseEvent) => {
      if (pickRef.current !== 'none' || map.queryRenderedFeatures(e.point, { layers: ['houses-point', 'houses-cluster', 'streets-line'] }).length) return
      const p = e.features?.[0]?.properties as Record<string, unknown> | undefined
      if (!p) return
      new maplibregl.Popup()
        .setLngLat(e.lngLat)
        .setHTML(`<div style="font-size:13px"><b>${esc(p.name)}</b> · ${esc(p.campaign)}<br/>Cán bộ: ${esc(p.assignees) || '—'}<br/>Tiến độ ${esc(p.done)}/${esc(p.quota)} (${esc(p.progress)}%)<br/><a href="/campaigns/${esc(p.campaignId)}" data-nav="1">Mở đợt →</a></div>`)
        .addTo(map)
    })
    ;['houses-point', 'houses-cluster', 'streets-line'].forEach((l) => {
      map.on('mouseenter', l, () => pickRef.current === 'none' && (map.getCanvas().style.cursor = 'pointer'))
      map.on('mouseleave', l, () => pickRef.current === 'none' && (map.getCanvas().style.cursor = ''))
    })
    map.on('contextmenu', (e) => {
      const el = document.createElement('div')
      el.style.cssText = 'font-size:13px;display:flex;flex-direction:column;gap:4px'
      el.innerHTML = `${can('house.create') ? '<a href="#" data-act="new">+ Lập hồ sơ nhà tại vị trí này</a>' : ''}<a href="#" data-act="near">Nhà trong bán kính ${radius} m</a><a href="#" data-act="route">Chỉ đường đến đây</a>`
      const popup = new maplibregl.Popup().setLngLat(e.lngLat).setDOMContent(el).addTo(map)
      el.querySelector('[data-act=new]')?.addEventListener('click', (ev) => { ev.preventDefault(); nav(`/houses/new?lng=${e.lngLat.lng}&lat=${e.lngLat.lat}`) })
      el.querySelector('[data-act=near]')!.addEventListener('click', (ev) => { ev.preventDefault(); popup.remove(); handlers.current.runNearby(e.lngLat.lng, e.lngLat.lat) })
      el.querySelector('[data-act=route]')!.addEventListener('click', (ev) => { ev.preventDefault(); popup.remove(); handlers.current.startRoute({ lng: e.lngLat.lng, lat: e.lngLat.lat, label: 'Điểm đã chọn' }) })
    })
    map.getContainer().addEventListener('click', (ev) => {
      const a = (ev.target as HTMLElement).closest('a[data-nav]') as HTMLAnchorElement | null
      if (a) {
        ev.preventDefault()
        nav(a.getAttribute('href')!)
      }
    })
  }

  // Search box (tiêu chí 17): suggestions from the loaded layer, pick → fly.
  const [search, setSearch] = React.useState('')
  const suggestions = React.useMemo(() => {
    const s = search.trim().toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd')
    if (s.length < 2) return []
    const norm = (x?: string) => (x ?? '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd')
    return ((dataRef.current.houses?.features ?? []) as Feature<Point, HouseProps>[])
      .filter((f) => norm(`${f.properties.n ?? ''} ${f.properties.s ?? ''} ${f.properties.code} ${f.properties.o ?? ''}`).includes(s))
      .slice(0, 12)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [search, count])

  const legend = (statuses.data ?? []).filter((s) => s.group === 'HouseNumber')
  const zonesCount = (dataRef.current.zones?.features ?? []).filter((f) => f.properties?.kind === 'zone').length
  const exportLayer = (layer: string, format: string) =>
    download('/map/export', { layer, format, ...(layer === 'houses' ? clean(filters) : {}) }, `lop-${layer}.${format === 'kml' ? 'kml' : 'geojson'}`)

  const routeSteps = route?.steps ?? []
  return (
    <div>
      <PageHeader
        title="Bản đồ số"
        sub={count !== undefined ? `${fmtNum(count)} điểm nhà theo bộ lọc · chuột phải để lập hồ sơ, tra cứu lân cận, chỉ đường` : undefined}
        extra={
          <>
            {can('house.create') && <Button icon={<PlusOutlined />} onClick={() => nav('/houses/new')}>Lập hồ sơ</Button>}
            {(can('house.export') || can('report.export')) && (
              <Dropdown menu={{
                items: [
                  { key: 'houses', label: 'Lớp nhà (theo bộ lọc)' }, { key: 'streets', label: 'Lớp tuyến đường' }, { key: 'boundaries', label: 'Lớp ranh giới' }, { key: 'zones', label: 'Phân vùng đợt đang triển khai' },
                ].flatMap((l) => [{ key: `${l.key}:geojson`, label: `${l.label} – GeoJSON` }, { key: `${l.key}:kml`, label: `${l.label} – KML` }]),
                onClick: ({ key: k }) => { const [l, f] = k.split(':'); exportLayer(l, f) },
              }}>
                <Button icon={<DownloadOutlined />}>Xuất dữ liệu bản đồ</Button>
              </Dropdown>
            )}
            <Button onClick={() => nav('/houses?' + new URLSearchParams(clean(filters) as Record<string, string>).toString())}>Xem danh sách theo bộ lọc</Button>
          </>
        }
      />
      <Card size="small" style={{ marginBottom: 8 }}>
        <Space wrap>
          <Select
            showSearch allowClear filterOption={false} style={{ width: 300 }} placeholder="Tìm số nhà + tên đường, chủ hộ, mã hồ sơ" value={null}
            searchValue={search} onSearch={setSearch} notFoundContent={search.length >= 2 ? 'Không tìm thấy trong lớp đang hiển thị' : null}
            options={suggestions.map((f) => ({ value: f.properties.id, label: `${f.properties.n ? 'Số ' + f.properties.n + ' ' : ''}${f.properties.s ?? ''} · ${f.properties.code}` }))}
            onSelect={(v) => { setSearch(''); if (v) select(v) }}
            onInputKeyDown={(e) => { if (e.key === 'Enter' && search && !suggestions.length) set({ q: search }) }}
          />
          <Input.Search allowClear placeholder="Lọc theo từ khóa" style={{ width: 180 }} defaultValue={filters.q} onSearch={(v) => set({ q: v || undefined })} />
          <Select allowClear placeholder="Khu phố" style={{ width: 130 }} value={filters.hamletId} onChange={(v) => set({ hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          <Select allowClear showSearch optionFilterProp="label" placeholder="Tuyến" style={{ width: 200 }} value={filters.streetId} onChange={(v) => set({ streetId: v })}
            options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
          <Select allowClear placeholder="Trạng thái số" style={{ width: 150 }} value={filters.numberStatus} onChange={(v) => set({ numberStatus: v })} options={options('NumberStatus')} />
          <Select allowClear placeholder="Giai đoạn duyệt" style={{ width: 140 }} value={filters.reviewStage} onChange={(v) => set({ reviewStage: v })} options={options('ReviewStage')} />
          <Select allowClear placeholder="Chỉ hiện" style={{ width: 170 }} value={filters.kpi} onChange={(v) => set({ kpi: v })}
            options={[{ value: 'warning', label: 'Có cảnh báo quy tắc' }, { value: 'resurvey', label: 'Cần khảo sát lại' }, { value: 'noPlate', label: 'Chưa gắn biển' }, { value: 'waitCheck', label: 'Chờ kiểm tra' }]} />
          {filters.ids && <Button onClick={() => set({ ids: undefined })}>Bỏ lọc nhà đã chọn</Button>}
          <Button icon={<ReloadOutlined />} loading={loading} onClick={() => setSp(new URLSearchParams(sp), { replace: true })} />
          <Typography.Text type="secondary">Lớp:</Typography.Text>
          <Checkbox checked={layers.houses} onChange={(e) => setLayers({ ...layers, houses: e.target.checked })}>Nhà</Checkbox>
          <Checkbox checked={layers.numbers} onChange={(e) => setLayers({ ...layers, numbers: e.target.checked })}>Số nhà</Checkbox>
          <Checkbox checked={layers.streets} onChange={(e) => setLayers({ ...layers, streets: e.target.checked })}>Tuyến</Checkbox>
          <Checkbox checked={layers.bounds} onChange={(e) => setLayers({ ...layers, bounds: e.target.checked })}>Ranh giới</Checkbox>
          <Tooltip title={zonesCount ? `${zonesCount} phân vùng của các đợt đang triển khai` : 'Chưa có đợt đang triển khai có phân vùng'}>
            <Checkbox checked={layers.zones} onChange={(e) => setLayers({ ...layers, zones: e.target.checked })}>Phân vùng đợt</Checkbox>
          </Tooltip>
          <Checkbox checked={layers.choro} onChange={(e) => setLayers({ ...layers, choro: e.target.checked })}>Chuyên đề</Checkbox>
          {layers.choro && (
            <Select size="small" style={{ width: 150 }} value={metric} onChange={setMetric} options={(Object.keys(METRIC_LABEL) as ChoroMetric[]).map((k) => ({ value: k, label: METRIC_LABEL[k] }))} />
          )}
        </Space>
      </Card>
      <div style={{ display: 'flex', gap: 8 }}>
        <div style={{ flex: 1, minWidth: 0, position: 'relative' }}>
          <BaseMap height="calc(100vh - 250px)" style={{ minHeight: 420 }} onMapCreated={onMapCreated} onStyleReady={addLayers}>
            {layers.choro ? <ChoroLegend metric={metric} /> : (
              <div className="ba-map-legend">
                {legend.map((s) => <div key={s.id}><span className="dot" style={{ background: s.colorHex }} />{s.name}</div>)}
                <div><span className="dot" style={{ background: '#fff', border: '3px solid #f5222d' }} />Cảnh báo quy tắc</div>
                <div><span className="dot" style={{ background: '#fff', border: '3px solid #c41d7f' }} />Cần khảo sát lại</div>
              </div>
            )}
            {pick !== 'none' && (
              <div style={{ position: 'absolute', top: 10, left: '50%', transform: 'translateX(-50%)', zIndex: 3 }}>
                <Tag color="orange" style={{ fontSize: 13, padding: '4px 10px' }} closable onClose={() => setPick('none')}>
                  {pick === 'nearby' ? `Bấm một điểm trên bản đồ để tìm nhà trong bán kính ${radius} m` : 'Bấm trên bản đồ để chọn điểm xuất phát'}
                </Tag>
              </div>
            )}
          </BaseMap>
          <Button size="small" style={{ position: 'absolute', bottom: 34, left: 10, zIndex: 3 }} icon={panel ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />} onClick={() => { setPanel(!panel); setTimeout(() => mapRef.current?.resize(), 50) }}>
            {panel ? 'Ẩn bảng' : 'Hiện bảng'}
          </Button>
        </div>
        {panel && (
          <Card size="small" style={{ width: 360, flex: 'none', height: 'calc(100vh - 250px)', minHeight: 420, overflow: 'hidden' }} styles={{ body: { padding: '0 10px', height: '100%', display: 'flex', flexDirection: 'column' } }}>
            <Tabs
              size="small" activeKey={tab} onChange={(k) => setTab(k as typeof tab)}
              items={[
                { key: 'list', label: `Danh sách (${fmtNum(visible.length)})` },
                { key: 'nearby', label: 'Lân cận', icon: <RadarChartOutlined /> },
                { key: 'route', label: 'Chỉ đường', icon: <NodeIndexOutlined /> },
              ]}
            />
            <div style={{ flex: 1, overflow: 'auto', paddingBottom: 10 }}>
              {tab === 'list' && (
                <>
                  <Space style={{ marginBottom: 6 }}>
                    <Switch size="small" checked={onlyInView} onChange={setOnlyInView} />
                    <span>Chỉ hiển thị trong vùng bản đồ</span>
                  </Space>
                  {visible.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Không có nhà trong vùng này" /> : (
                    <List
                      size="small" dataSource={visible.slice(0, 300)}
                      footer={visible.length > 300 ? <Typography.Text type="secondary">Hiển thị 300/{fmtNum(visible.length)} nhà, phóng to bản đồ để thu hẹp</Typography.Text> : undefined}
                      renderItem={(h) => (
                        <List.Item style={{ cursor: 'pointer', padding: '6px 4px' }} onClick={() => select(h.id)}>
                          <List.Item.Meta
                            avatar={<span className="dot" style={{ display: 'inline-block', width: 10, height: 10, borderRadius: 5, background: h.c, marginTop: 6 }} />}
                            title={<span>{h.n ? `Số ${h.n}` : 'Chưa có số'} <Typography.Text type="secondary" style={{ fontWeight: 400 }}>{h.s}</Typography.Text></span>}
                            description={<span style={{ fontSize: 12 }}>{h.code}{h.o ? ` · ${h.o}` : ''}</span>}
                          />
                        </List.Item>
                      )}
                    />
                  )}
                </>
              )}
              {tab === 'nearby' && (
                <>
                  <Space wrap style={{ marginBottom: 8 }}>
                    <Select size="small" value={radius} style={{ width: 100 }} onChange={(r) => { setRadius(r); if (near) runNearby(near.lng, near.lat, r) }}
                      options={[100, 200, 300, 500, 1000].map((r) => ({ value: r, label: `${r} m` }))} />
                    <Button size="small" type={pick === 'nearby' ? 'primary' : 'default'} icon={<EnvironmentOutlined />} onClick={() => setPick(pick === 'nearby' ? 'none' : 'nearby')}>Chọn điểm</Button>
                    <Button size="small" icon={<AimOutlined />} onClick={() => navigator.geolocation?.getCurrentPosition((p) => runNearby(p.coords.longitude, p.coords.latitude), () => message.warning('Không lấy được vị trí hiện tại'))}>Vị trí của tôi</Button>
                    {near && <Button size="small" icon={<CloseOutlined />} onClick={clearNearby} />}
                  </Space>
                  {!near ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Bấm “Chọn điểm” rồi bấm trên bản đồ, hoặc chọn “Nhà lân cận” trong popup một nhà" /> : near.loading ? <Spin /> : (
                    <List
                      size="small" dataSource={near.items} header={<b>{fmtNum(near.items?.length ?? 0)} nhà trong bán kính {near.radius} m</b>}
                      renderItem={(h) => (
                        <List.Item style={{ cursor: 'pointer', padding: '6px 4px' }} onClick={() => { const m = mapRef.current; if (m) { setGeoJson(m, 'sel', { type: 'FeatureCollection', features: [{ type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: [h.lng, h.lat] } }] }); m.flyTo({ center: [h.lng, h.lat], zoom: 19 }) } }}
                          actions={[<a key="o" onClick={(e) => { e.stopPropagation(); nav(`/houses/${h.id}`) }}>Mở</a>]}>
                          <List.Item.Meta
                            avatar={<Tag color="orange" style={{ width: 62, textAlign: 'center', marginInlineEnd: 0 }}>{fmtDistance(h.distanceM)}</Tag>}
                            title={<span>{h.currentNumber ? `Số ${h.currentNumber}` : 'Chưa có số'} <Typography.Text type="secondary" style={{ fontWeight: 400 }}>{h.street}</Typography.Text></span>}
                            description={<span style={{ fontSize: 12 }}>{h.houseCode}{h.ownerName ? ` · ${h.ownerName}` : ''}</span>}
                          />
                        </List.Item>
                      )}
                    />
                  )}
                </>
              )}
              {tab === 'route' && (
                <>
                  {!target ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chọn “Chỉ đường” trong popup một nhà, hoặc chuột phải trên bản đồ" /> : (
                    <>
                      <div style={{ marginBottom: 8 }}>Đến: <b>{target.label}</b></div>
                      <div style={{ marginBottom: 6 }}>Xuất phát từ:</div>
                      <Radio.Group value={fromMode} style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 8 }}
                        onChange={(e) => { setFromMode(e.target.value); if (e.target.value === 'map') { if (fromPoint) runRoute(target, 'map', fromPoint) ; else setPick('routeFrom') } else runRoute(target, e.target.value) }}>
                        <Radio value="office">{cfg.data?.officeName || 'Trụ sở UBND phường'}</Radio>
                        <Radio value="me">Vị trí hiện tại của tôi</Radio>
                        <Radio value="map">Điểm chọn trên bản đồ {fromMode === 'map' && <a onClick={(e) => { e.preventDefault(); setPick('routeFrom') }}>(chọn lại)</a>}</Radio>
                      </Radio.Group>
                      <Space style={{ marginBottom: 8 }}>
                        <Segmented size="small" value={profile} onChange={(v) => { setProfile(v as typeof profile); runRoute(target, fromMode, fromPoint, v as typeof profile) }}
                          options={[{ value: 'driving', label: 'Xe máy / ô tô' }, { value: 'foot', label: 'Đi bộ' }]} />
                        <Button size="small" icon={<CloseOutlined />} onClick={clearRoute}>Xóa</Button>
                      </Space>
                      {routing ? <Spin /> : route && (
                        <>
                          <Card size="small" style={{ marginBottom: 8 }}>
                            <div style={{ fontSize: 18, fontWeight: 600 }}>{fmtDistance(route.distanceM)} · {fmtDuration(route.durationS)}</div>
                            <Typography.Text type="secondary" style={{ fontSize: 12 }}>Nguồn: {route.provider}</Typography.Text>
                            <div><a href={route.googleMapsUrl} target="_blank" rel="noreferrer">Mở trong Google Maps ↗</a></div>
                          </Card>
                          <List size="small" dataSource={routeSteps}
                            renderItem={(s, i) => (
                              <List.Item style={{ cursor: 'pointer', padding: '6px 4px' }} onClick={() => mapRef.current?.flyTo({ center: s.location as [number, number], zoom: 18 })}>
                                <span><b>{i + 1}.</b> {s.instruction}</span>
                              </List.Item>
                            )} />
                        </>
                      )}
                    </>
                  )}
                </>
              )}
            </div>
          </Card>
        )}
      </div>
    </div>
  )
}
