import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Col, Drawer, Form, Input, InputNumber, Popconfirm, Row, Select, Space, Tag, Tree, Typography, Upload } from 'antd'
import { EditOutlined, PlusOutlined, UploadOutlined } from '@ant-design/icons'
import type { FeatureCollection, MultiPolygon, Polygon } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { GeometryEditor } from '../../components/map/GeometryEditor'
import { useEnums } from '../../lib/meta'
import { fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'

interface Unit {
  id: string
  code: string
  name: string
  level: string
  parentId?: string
  sortOrder: number
  population?: number
  householdCount?: number
  hasBoundary: boolean
}

/** DM-01 Đơn vị hành chính: cây Tỉnh → Xã/Phường → Khu phố, ranh giới trên bản đồ. */
export default function AdminUnitsPage() {
  const qc = useQueryClient()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const { label } = useEnums()
  const units = useQuery({ queryKey: ['admin-units'], queryFn: async () => (await api.get<Unit[]>('/admin-units')).data })
  const bounds = useQuery({ queryKey: ['admin-units', 'boundaries'], queryFn: async () => (await api.get<FeatureCollection>('/admin-units/boundaries')).data })
  const [selected, setSelected] = React.useState<string>()
  const [editing, setEditing] = React.useState<Unit | 'new' | null>(null)
  const mapRef = React.useRef<MlMap | null>(null)
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-units'] })

  const list = units.data ?? []
  interface TreeNode {
    key: string
    title: React.ReactNode
    children: TreeNode[]
  }
  const toTree = (parent?: string): TreeNode[] =>
    list
      .filter((u) => (u.parentId ?? undefined) === parent)
      .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
      .map((u) => ({
        key: u.id,
        title: (
          <span>
            {u.name} <Tag style={{ fontSize: 11 }}>{label('AdminLevel', u.level)}</Tag>
            {!u.hasBoundary && u.level !== 'Province' && <Tag color="orange">Chưa có ranh giới</Tag>}
          </span>
        ),
        children: toTree(u.id),
      }))
  const roots = list.filter((u) => !u.parentId || !list.some((p) => p.id === u.parentId))
  const tree = roots.flatMap((r) => toTree(r.parentId))

  const onStyleReady = (map: MlMap) => {
    mapRef.current = map
    if (!bounds.data) return
    setGeoJson(map, 'bounds', bounds.data)
    if (!map.getLayer('bounds-fill'))
      map.addLayer({ id: 'bounds-fill', type: 'fill', source: 'bounds', paint: { 'fill-color': ['case', ['==', ['get', 'id'], selected ?? ''], '#722ed1', '#9254de'], 'fill-opacity': ['case', ['==', ['get', 'id'], selected ?? ''], 0.35, 0.08] } })
    if (!map.getLayer('bounds-line')) map.addLayer({ id: 'bounds-line', type: 'line', source: 'bounds', paint: { 'line-color': '#722ed1', 'line-width': 1.5 } })
    if (!map.getLayer('bounds-label'))
      map.addLayer({ id: 'bounds-label', type: 'symbol', source: 'bounds', layout: { 'text-field': ['get', 'name'], 'text-size': 13, 'text-font': ['Open Sans Semibold'] }, paint: { 'text-color': '#531dab', 'text-halo-color': '#fff', 'text-halo-width': 2 } })
  }

  React.useEffect(() => {
    const map = mapRef.current
    if (map && bounds.data) {
      whenStyleReady(map, onStyleReady)
      if (!selected) fitToGeoJson(map, bounds.data)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bounds.data])

  React.useEffect(() => {
    const map = mapRef.current
    if (!map?.getLayer('bounds-fill')) return
    map.setPaintProperty('bounds-fill', 'fill-color', ['case', ['==', ['get', 'id'], selected ?? ''], '#722ed1', '#9254de'])
    map.setPaintProperty('bounds-fill', 'fill-opacity', ['case', ['==', ['get', 'id'], selected ?? ''], 0.35, 0.08])
    const f = bounds.data?.features.find((x) => x.properties?.id === selected)
    if (f) fitToGeoJson(map, { type: 'FeatureCollection', features: [f] }, 80)
  }, [selected, bounds.data])

  const sel = list.find((u) => u.id === selected)

  return (
    <div>
      <PageHeader
        title="Đơn vị hành chính"
        sub="Cây đơn vị và ranh giới khu phố (DM-01)"
        extra={
          can('catalog.adminunits.manage') && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>
              Thêm đơn vị
            </Button>
          )
        }
      />
      <Row gutter={12}>
        <Col xs={24} md={8}>
          <Card size="small" loading={units.isLoading}>
            {tree.length > 0 && <Tree treeData={tree} defaultExpandAll selectedKeys={selected ? [selected] : []} onSelect={(k) => setSelected(k[0] as string)} />}
            {sel && (
              <Card size="small" style={{ marginTop: 12 }} title={sel.name}>
                <div>Mã: {sel.code}</div>
                <div>Dân số: {fmtNum(sel.population)}</div>
                <div>Số hộ: {fmtNum(sel.householdCount)}</div>
                {can('catalog.adminunits.manage') && (
                  <Space style={{ marginTop: 8 }}>
                    <Button size="small" icon={<EditOutlined />} onClick={() => setEditing(sel)}>
                      Sửa, vẽ ranh giới
                    </Button>
                    <Popconfirm
                      title="Xóa đơn vị?"
                      okText="Xóa"
                      cancelText="Hủy"
                      okButtonProps={{ danger: true }}
                      onConfirm={async () => {
                        try {
                          await api.delete(`/admin-units/${sel.id}`)
                          setSelected(undefined)
                          refresh()
                        } catch (e) {
                          message.error(errMsg(e))
                        }
                      }}
                    >
                      <Button size="small" danger>
                        Xóa
                      </Button>
                    </Popconfirm>
                  </Space>
                )}
              </Card>
            )}
          </Card>
        </Col>
        <Col xs={24} md={16}>
          <BaseMap height="calc(100vh - 200px)" style={{ minHeight: 400 }} onStyleReady={onStyleReady} />
        </Col>
      </Row>
      {editing && <UnitDrawer unit={editing === 'new' ? null : editing} units={list} onClose={() => setEditing(null)} onSaved={refresh} />}
    </div>
  )
}

function UnitDrawer({ unit, units, onClose, onSaved }: { unit: Unit | null; units: Unit[]; onClose: () => void; onSaved: () => void }) {
  const [form] = Form.useForm()
  const { message } = App.useApp()
  const { options } = useEnums()
  const [boundary, setBoundary] = React.useState<Polygon | MultiPolygon | null>(null)
  const [changed, setChanged] = React.useState(false)
  const bounds = useQuery({ queryKey: ['admin-units', 'boundaries'], queryFn: async () => (await api.get<FeatureCollection>('/admin-units/boundaries')).data })
  const existing = unit ? (bounds.data?.features.find((f) => f.properties?.id === unit.id)?.geometry as MultiPolygon | undefined) : undefined
  const initial: Polygon | null = existing ? { type: 'Polygon', coordinates: existing.coordinates[0] } : null

  const save = async () => {
    const v = await form.validateFields()
    try {
      let id = unit?.id
      if (unit) await api.put(`/admin-units/${unit.id}`, v)
      else id = (await api.post('/admin-units', v)).data.id
      if (changed && boundary && id) await api.put(`/admin-units/${id}/boundary`, boundary)
      message.success('Đã lưu')
      onSaved()
      onClose()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <Drawer
      open
      width={Math.min(980, window.innerWidth)}
      title={unit ? `Sửa ${unit.name}` : 'Thêm đơn vị hành chính'}
      onClose={onClose}
      extra={
        <Button type="primary" onClick={save}>
          Lưu
        </Button>
      }
    >
      <Form form={form} layout="vertical" initialValues={unit ?? { level: 'Hamlet', sortOrder: 0 }}>
        <Row gutter={12}>
          <Col xs={12} md={6}>
            <Form.Item name="code" label="Mã" rules={[{ required: true }]}>
              <Input />
            </Form.Item>
          </Col>
          <Col xs={12} md={10}>
            <Form.Item name="name" label="Tên" rules={[{ required: true }]}>
              <Input />
            </Form.Item>
          </Col>
          <Col xs={12} md={8}>
            <Form.Item name="level" label="Cấp">
              <Select options={options('AdminLevel')} />
            </Form.Item>
          </Col>
          <Col xs={12} md={8}>
            <Form.Item name="parentId" label="Đơn vị cấp trên">
              <Select allowClear options={units.filter((u) => u.id !== unit?.id && u.level !== 'Hamlet').map((u) => ({ value: u.id, label: u.name }))} />
            </Form.Item>
          </Col>
          <Col xs={8} md={5}>
            <Form.Item name="population" label="Dân số">
              <InputNumber min={0} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col xs={8} md={5}>
            <Form.Item name="householdCount" label="Số hộ">
              <InputNumber min={0} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col xs={8} md={6}>
            <Form.Item name="sortOrder" label="Thứ tự">
              <InputNumber style={{ width: '100%' }} />
            </Form.Item>
          </Col>
        </Row>
      </Form>
      <Space style={{ marginBottom: 8 }}>
        <Typography.Text strong>Ranh giới</Typography.Text>
        <Upload
          accept=".geojson,.json"
          showUploadList={false}
          beforeUpload={async (f) => {
            try {
              const j = JSON.parse(await f.text())
              const g = j.type === 'FeatureCollection' ? j.features[0]?.geometry : j.type === 'Feature' ? j.geometry : j
              if (!g || (g.type !== 'Polygon' && g.type !== 'MultiPolygon')) throw new Error('Tệp phải chứa Polygon/MultiPolygon')
              setBoundary(g)
              setChanged(true)
              message.success('Đã đọc ranh giới từ tệp — bấm Lưu để cập nhật')
            } catch (e) {
              message.error('Không đọc được GeoJSON: ' + (e as Error).message)
            }
            return false
          }}
        >
          <Button size="small" icon={<UploadOutlined />}>
            Nhập từ tệp GeoJSON
          </Button>
        </Upload>
      </Space>
      {(!unit || bounds.data) && (
        <GeometryEditor
          kind="polygon"
          value={initial}
          onChange={(g) => {
            setBoundary(g as Polygon | null)
            setChanged(true)
          }}
          height={380}
        />
      )}
    </Drawer>
  )
}
