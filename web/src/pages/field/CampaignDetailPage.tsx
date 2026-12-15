// KS-01 phân vùng + gán tuyến, KS-02 giao nhiệm vụ, kế hoạch theo ngày (daily_plans) — dùng chung cho TC-01.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import dayjs from 'dayjs'
import type { FeatureCollection, Polygon } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import {
  App, Button, Card, Col, ColorPicker, DatePicker, Descriptions, Empty, Form, Input, InputNumber, List, Modal, Popconfirm, Row, Select, Space, Spin, Table, Tabs, Tag,
} from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { BarChartOutlined, DeleteOutlined, EditOutlined, PlusOutlined, SaveOutlined, UserAddOutlined } from '@ant-design/icons'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { GeometryEditor } from '../../components/map/GeometryEditor'
import { fmtDateOnly, fmtNum } from '../../lib/format'
import { useHamlets, useStreetsLite } from '../../lib/meta'
import { useAuth } from '../../stores/auth'
import { CampaignForm, toCampaignBody, type CampaignFormValues } from './CampaignsPage'
import { CAMPAIGN_STATUS, TaskProgress, TaskStatusTag, typeLabel, type TaskRow } from './fieldShared'

interface ZoneDto { id: string; name: string; color: string; polygon?: number[][]; streets: { id: string; name: string }[]; tasks: number }
interface PlanDto { id?: string; date: string; userId?: string; hamletId?: string; plannedCount: number }
interface CampaignDto {
  id: string; type: 'Survey' | 'Install'; name: string; startDate: string; endDate: string; status: string; plannedHouseCount: number
  zones: ZoneDto[]; tasks: TaskRow[]; dailyPlans: PlanDto[]
}
interface Assignee { id: string; fullName: string; username: string; unit?: string }

const PALETTE = ['#1677ff', '#52c41a', '#fa8c16', '#eb2f96', '#722ed1', '#13c2c2', '#a0d911', '#f5222d']

export default function CampaignDetailPage() {
  const { id } = useParams()
  const { message } = App.useApp()
  const nav = useNavigate()
  const can = useAuth((s) => s.can)
  const q = useQuery({ queryKey: ['campaign', id], queryFn: async () => (await api.get<CampaignDto>(`/campaigns/${id}`)).data })
  const c = q.data
  const streetsGeo = useQuery({ queryKey: ['streets', 'geojson'], queryFn: async () => (await api.get<FeatureCollection>('/streets/geojson')).data, staleTime: 60_000 })
  const canManage = !!c && can(c.type === 'Survey' ? 'survey.campaign.manage' : 'install.campaign.manage')
  const canAssign = !!c && can(c.type === 'Survey' ? 'survey.task.assign' : 'install.campaign.manage')
  const [editOpen, setEditOpen] = React.useState(false)
  const [form] = Form.useForm<CampaignFormValues>()
  const [zoneEdit, setZoneEdit] = React.useState<Partial<ZoneDto> | null>(null)
  const [taskOpen, setTaskOpen] = React.useState(false)
  const mapRef = React.useRef<MlMap | null>(null)
  const fitted = React.useRef(false)

  const fc = React.useMemo<FeatureCollection | null>(() => {
    if (!c) return null
    const zoneStreet = new Map<string, string>()
    c.zones.forEach((z) => z.streets.forEach((s) => zoneStreet.set(s.id, z.color)))
    return {
      type: 'FeatureCollection',
      features: [
        ...c.zones.filter((z) => z.polygon?.length).map((z) => ({
          type: 'Feature' as const, properties: { kind: 'zone', name: z.name, color: z.color }, geometry: { type: 'Polygon' as const, coordinates: [z.polygon!] },
        })),
        // Label points at the ring's vertex centroid: a symbol layer on a polygon repeats per tile.
        ...c.zones.filter((z) => z.polygon?.length).map((z) => {
          const pts = z.polygon!.slice(0, -1)
          const cx = pts.reduce((a, p) => a + p[0], 0) / pts.length
          const cy = pts.reduce((a, p) => a + p[1], 0) / pts.length
          return { type: 'Feature' as const, properties: { kind: 'zone-label', name: z.name }, geometry: { type: 'Point' as const, coordinates: [cx, cy] } }
        }),
        ...(streetsGeo.data?.features ?? []).filter((f) => zoneStreet.has(String(f.properties?.id))).map((f) => ({
          ...f, properties: { ...f.properties, kind: 'street', color: zoneStreet.get(String(f.properties?.id)) },
        })),
      ],
    }
  }, [c, streetsGeo.data])

  const drawMap = React.useCallback((map: MlMap) => {
    if (!fc) return
    whenStyleReady(map, (m) => {
      setGeoJson(m, 'camp', fc)
      if (!m.getLayer('camp-fill')) {
        m.addLayer({ id: 'camp-fill', type: 'fill', source: 'camp', filter: ['==', ['get', 'kind'], 'zone'], paint: { 'fill-color': ['get', 'color'], 'fill-opacity': 0.12 } })
        m.addLayer({ id: 'camp-line', type: 'line', source: 'camp', filter: ['==', ['get', 'kind'], 'zone'], paint: { 'line-color': ['get', 'color'], 'line-width': 2.5 } })
        m.addLayer({ id: 'camp-street', type: 'line', source: 'camp', filter: ['==', ['get', 'kind'], 'street'], paint: { 'line-color': ['get', 'color'], 'line-width': 5, 'line-opacity': 0.8 } })
        m.addLayer({
          id: 'camp-label', type: 'symbol', source: 'camp', filter: ['==', ['get', 'kind'], 'zone-label'],
          layout: { 'text-field': ['get', 'name'], 'text-size': 13, 'text-font': ['Open Sans Semibold'] }, paint: { 'text-color': '#111', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        })
      }
      if (!fitted.current && fc.features.length) {
        fitted.current = true
        m.resize()
        fitToGeoJson(m, fc, 40)
      }
    })
  }, [fc])
  React.useEffect(() => { if (mapRef.current) drawMap(mapRef.current) }, [drawMap])

  if (q.isLoading || !c) return <Spin style={{ margin: 48 }} />

  const saveCampaign = async () => {
    const v = await form.validateFields()
    try {
      await api.put(`/campaigns/${c.id}`, toCampaignBody(c.type, v))
      message.success('Đã lưu')
      setEditOpen(false)
      q.refetch()
    } catch (e) { message.error(errMsg(e)) }
  }

  const taskCols: ColumnsType<TaskRow> = [
    { title: 'Cán bộ', dataIndex: 'assignee', render: (v, r) => <Link to={`/tasks/${r.id}`}>{v}</Link> },
    { title: 'Phân vùng', dataIndex: 'zone', width: 150 },
    { title: 'Hạn', dataIndex: 'dueDate', width: 110, render: (v?: string) => fmtDateOnly(v) },
    { title: 'Trạng thái', dataIndex: 'status', width: 190, render: (v: string, r) => <TaskStatusTag status={v} overdue={r.overdue} /> },
    { title: 'Tiến độ', key: 'p', width: 200, render: (_, r) => <TaskProgress t={r} /> },
    { title: 'Chờ / làm lại', key: 'x', width: 120, align: 'right', render: (_, r) => `${r.pending} / ${r.resurvey}` },
  ]

  return (
    <>
      <PageHeader
        title={c.name}
        sub={<Space wrap><Tag color="blue">{typeLabel(c.type)}</Tag><Tag color={CAMPAIGN_STATUS[c.status]?.color}>{CAMPAIGN_STATUS[c.status]?.label}</Tag>{fmtDateOnly(c.startDate)} – {fmtDateOnly(c.endDate)}</Space>}
        extra={
          <Space wrap>
            <Button icon={<BarChartOutlined />} onClick={() => nav(`/survey-stats?type=${c.type}&campaignId=${c.id}`)}>Thống kê</Button>
            {canManage && (
              <Button icon={<EditOutlined />} onClick={() => {
                form.setFieldsValue({ name: c.name, range: [dayjs(c.startDate), dayjs(c.endDate)], status: c.status, plannedHouseCount: c.plannedHouseCount })
                setEditOpen(true)
              }}>Sửa</Button>
            )}
            {canManage && (
              <Popconfirm title="Xóa đợt này?" onConfirm={async () => {
                try { await api.delete(`/campaigns/${c.id}`); message.success('Đã xóa'); nav('/campaigns') } catch (e) { message.error(errMsg(e)) }
              }}>
                <Button danger icon={<DeleteOutlined />}>Xóa</Button>
              </Popconfirm>
            )}
          </Space>
        }
      />
      <Row gutter={16}>
        <Col xs={24} xl={14}>
          <Card title="Bản đồ phân vùng" size="small" styles={{ body: { padding: 0 } }}>
            <BaseMap height={480} compact onMapCreated={(m) => { mapRef.current = m }} onStyleReady={drawMap} />
          </Card>
        </Col>
        <Col xs={24} xl={10}>
          <Card
            title={`Phân vùng (${c.zones.length})`} size="small"
            extra={canManage && <Button size="small" type="primary" icon={<PlusOutlined />} onClick={() => setZoneEdit({ name: `Vùng ${c.zones.length + 1}`, color: PALETTE[c.zones.length % PALETTE.length], streets: [] })}>Thêm phân vùng</Button>}
          >
            {c.zones.length === 0 ? <Empty description="Chưa có phân vùng. Vẽ vùng trên bản đồ và gán tuyến." /> : (
              <List
                dataSource={c.zones}
                renderItem={(z) => (
                  <List.Item
                    actions={canManage ? [
                      <Button key="e" size="small" type="link" onClick={() => setZoneEdit(z)}>Sửa</Button>,
                      <Popconfirm key="d" title="Xóa phân vùng?" onConfirm={async () => {
                        try { await api.delete(`/campaigns/${c.id}/zones/${z.id}`); q.refetch() } catch (e) { message.error(errMsg(e)) }
                      }}><Button size="small" type="link" danger>Xóa</Button></Popconfirm>,
                    ] : []}
                  >
                    <List.Item.Meta
                      avatar={<span style={{ display: 'inline-block', width: 14, height: 14, borderRadius: 3, background: z.color, marginTop: 4 }} />}
                      title={`${z.name}${z.polygon?.length ? '' : ' (chưa vẽ vùng)'}`}
                      description={`${z.streets.length} tuyến: ${z.streets.map((s) => s.name).join(', ') || '—'} · ${z.tasks} nhiệm vụ`}
                    />
                  </List.Item>
                )}
              />
            )}
          </Card>
        </Col>
      </Row>
      <Card style={{ marginTop: 16 }}>
        <Tabs
          items={[
            {
              key: 'tasks', label: `Nhiệm vụ (${c.tasks.length})`,
              children: (
                <>
                  {canAssign && <Button type="primary" icon={<UserAddOutlined />} style={{ marginBottom: 12 }} onClick={() => setTaskOpen(true)} disabled={c.status === 'Closed'}>Giao nhiệm vụ</Button>}
                  <Table rowKey="id" size="middle" columns={taskCols} dataSource={c.tasks} pagination={false} />
                </>
              ),
            },
            { key: 'plans', label: 'Kế hoạch theo ngày', children: <DailyPlans c={c} editable={canManage} onSaved={() => q.refetch()} /> },
            {
              key: 'info', label: 'Thông tin',
              children: (
                <Descriptions column={{ xs: 1, md: 2 }} size="small" bordered items={[
                  { label: 'Loại', children: typeLabel(c.type) },
                  { label: 'Số nhà dự kiến', children: fmtNum(c.plannedHouseCount) },
                  { label: 'Tổng chỉ tiêu nhiệm vụ', children: fmtNum(c.tasks.reduce((a, t) => a + t.quotaHouses, 0)) },
                  { label: 'Đã thực hiện', children: fmtNum(c.tasks.reduce((a, t) => a + t.done, 0)) },
                  { label: 'Nghiệm thu đạt', children: fmtNum(c.tasks.reduce((a, t) => a + t.passed, 0)) },
                  { label: 'Cần làm lại', children: fmtNum(c.tasks.reduce((a, t) => a + t.resurvey, 0)) },
                ]} />
              ),
            },
          ]}
        />
      </Card>

      <Modal open={editOpen} title="Sửa đợt" okText="Lưu" onOk={saveCampaign} onCancel={() => setEditOpen(false)} destroyOnHidden>
        <CampaignForm form={form} edit />
      </Modal>
      {zoneEdit && <ZoneModal campaignId={c.id} zone={zoneEdit} context={fc ?? undefined} onClose={(saved) => { setZoneEdit(null); if (saved) { fitted.current = false; q.refetch() } }} />}
      {taskOpen && <TaskModal c={c} onClose={(saved) => { setTaskOpen(false); if (saved) q.refetch() }} />}
    </>
  )
}

function ZoneModal({ campaignId, zone, context, onClose }: { campaignId: string; zone: Partial<ZoneDto>; context?: FeatureCollection; onClose: (saved: boolean) => void }) {
  const { message } = App.useApp()
  const streets = useStreetsLite()
  const [name, setName] = React.useState(zone.name ?? '')
  const [color, setColor] = React.useState(zone.color ?? PALETTE[0])
  const [poly, setPoly] = React.useState<Polygon | null>(zone.polygon?.length ? { type: 'Polygon', coordinates: [zone.polygon] } : null)
  const [streetIds, setStreetIds] = React.useState<string[]>(zone.streets?.map((s) => s.id) ?? [])
  const [busy, setBusy] = React.useState(false)

  const suggest = async () => {
    if (!poly) return message.warning('Vẽ vùng trên bản đồ trước')
    try {
      const r = (await api.post<{ id: string; name: string }[]>('/campaigns/streets-in-polygon', poly.coordinates[0])).data
      setStreetIds(Array.from(new Set([...streetIds, ...r.map((s) => s.id)])))
      message.success(`Đã thêm ${r.length} tuyến cắt qua vùng`)
    } catch (e) { message.error(errMsg(e)) }
  }
  const save = async () => {
    if (!name.trim()) return message.warning('Nhập tên phân vùng')
    if (!poly && streetIds.length === 0) return message.warning('Vẽ vùng hoặc chọn ít nhất một tuyến')
    setBusy(true)
    try {
      const body = { name, color, polygon: poly?.coordinates[0] ?? null, streetIds }
      if (zone.id) await api.put(`/campaigns/${campaignId}/zones/${zone.id}`, body)
      else await api.post(`/campaigns/${campaignId}/zones`, body)
      onClose(true)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }
  return (
    <Modal open width={980} title={zone.id ? 'Sửa phân vùng' : 'Thêm phân vùng'} okText="Lưu phân vùng" confirmLoading={busy} onOk={save} onCancel={() => onClose(false)} destroyOnHidden>
      <Space wrap style={{ marginBottom: 8 }}>
        <Input value={name} onChange={(e) => setName(e.target.value)} placeholder="Tên phân vùng" style={{ width: 260 }} />
        <ColorPicker value={color} onChange={(v) => setColor(v.toHexString())} presets={[{ label: 'Màu', colors: PALETTE }]} />
      </Space>
      <GeometryEditor kind="polygon" value={poly} onChange={(g) => setPoly(g as Polygon | null)} context={context} height={420} />
      <Space.Compact style={{ width: '100%', marginTop: 8 }}>
        <Select
          mode="multiple" allowClear showSearch optionFilterProp="label" placeholder="Gán tuyến vào phân vùng" style={{ width: '100%' }}
          value={streetIds} onChange={setStreetIds} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
        />
        <Button onClick={suggest}>Lấy tuyến trong vùng</Button>
      </Space.Compact>
    </Modal>
  )
}

function TaskModal({ c, onClose }: { c: CampaignDto; onClose: (saved: boolean) => void }) {
  const { message } = App.useApp()
  const [form] = Form.useForm()
  const [busy, setBusy] = React.useState(false)
  const people = useQuery({ queryKey: ['assignees', c.type], queryFn: async () => (await api.get<Assignee[]>('/campaigns/assignees', { params: { type: c.type } })).data })
  const save = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = (await api.post<{ id: string; houses: number }>('/tasks', { ...v, campaignId: c.id, dueDate: v.dueDate?.format('YYYY-MM-DD'), quotaHouses: v.quotaHouses ?? 0 })).data
      message.success(c.type === 'Install' ? `Đã giao nhiệm vụ: ${r.houses} biển cần gắn trong phân vùng` : 'Đã giao nhiệm vụ, cán bộ nhận thông báo trên ứng dụng')
      onClose(true)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }
  return (
    <Modal open title="Giao nhiệm vụ" okText="Giao" confirmLoading={busy} onOk={save} onCancel={() => onClose(false)} destroyOnHidden>
      <Form form={form} layout="vertical" initialValues={{ dueDate: dayjs(c.endDate) }}>
        <Form.Item name="zoneId" label="Phân vùng" rules={c.type === 'Install' ? [{ required: true, message: 'Chọn phân vùng' }] : []}>
          <Select allowClear options={c.zones.map((z) => ({ value: z.id, label: `${z.name} (${z.streets.length} tuyến)` }))} />
        </Form.Item>
        <Form.Item name="assigneeUserId" label="Cán bộ thực hiện" rules={[{ required: true, message: 'Chọn cán bộ' }]}>
          <Select showSearch optionFilterProp="label" loading={people.isLoading}
            options={(people.data ?? []).map((u) => ({ value: u.id, label: `${u.fullName} (${u.username}${u.unit ? ', ' + u.unit : ''})` }))} />
        </Form.Item>
        <Space>
          <Form.Item name="quotaHouses" label="Chỉ tiêu số nhà" extra={c.type === 'Install' ? 'Để 0: lấy theo số biển cần gắn' : undefined}>
            <InputNumber min={0} style={{ width: 160 }} />
          </Form.Item>
          <Form.Item name="dueDate" label="Hạn xử lý"><DatePicker format="DD/MM/YYYY" /></Form.Item>
        </Space>
        <Form.Item name="notes" label="Ghi chú"><Input.TextArea rows={3} /></Form.Item>
      </Form>
    </Modal>
  )
}

/** daily_plans: kế hoạch số nhà theo ngày (tùy chọn theo cán bộ / ấp) để so sánh kế hoạch – thực hiện (KS-05). */
function DailyPlans({ c, editable, onSaved }: { c: CampaignDto; editable: boolean; onSaved: () => void }) {
  const { message } = App.useApp()
  const hamlets = useHamlets()
  const people = useQuery({ queryKey: ['assignees', c.type], queryFn: async () => (await api.get<Assignee[]>('/campaigns/assignees', { params: { type: c.type } })).data, enabled: editable })
  const [rows, setRows] = React.useState<(PlanDto & { key: number })[]>(() => c.dailyPlans.map((p, i) => ({ ...p, key: i })))
  const [busy, setBusy] = React.useState(false)
  const set = (key: number, patch: Partial<PlanDto>) => setRows(rows.map((r) => (r.key === key ? { ...r, ...patch } : r)))
  const fill = () => {
    // One row per working day of the campaign, splitting the planned total evenly.
    const days: string[] = []
    for (let d = dayjs(c.startDate); !d.isAfter(dayjs(c.endDate)); d = d.add(1, 'day')) if (d.day() !== 0) days.push(d.format('YYYY-MM-DD'))
    const per = days.length ? Math.ceil((c.plannedHouseCount || c.tasks.reduce((a, t) => a + t.quotaHouses, 0)) / days.length) : 0
    setRows(days.map((d, i) => ({ key: i, date: d, plannedCount: per })))
  }
  const save = async () => {
    setBusy(true)
    try {
      await api.put(`/campaigns/${c.id}/daily-plans`, rows.map(({ key: _k, id: _i, ...r }) => r))
      message.success('Đã lưu kế hoạch')
      onSaved()
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }
  return (
    <>
      {editable && (
        <Space style={{ marginBottom: 12 }} wrap>
          <Button icon={<PlusOutlined />} onClick={() => setRows([...rows, { key: Date.now(), date: dayjs().format('YYYY-MM-DD'), plannedCount: 10 }])}>Thêm dòng</Button>
          <Button onClick={fill}>Chia đều theo ngày làm việc</Button>
          <Button type="primary" icon={<SaveOutlined />} loading={busy} onClick={save}>Lưu kế hoạch</Button>
          <span>Tổng: <b>{fmtNum(rows.reduce((a, r) => a + (r.plannedCount || 0), 0))}</b> nhà</span>
        </Space>
      )}
      <Table
        rowKey="key" size="small" dataSource={rows} pagination={{ pageSize: 15 }}
        columns={[
          { title: 'Ngày', dataIndex: 'date', width: 170, render: (v: string, r) => editable ? <DatePicker value={dayjs(v)} format="DD/MM/YYYY" allowClear={false} onChange={(d) => set(r.key, { date: d.format('YYYY-MM-DD') })} /> : fmtDateOnly(v) },
          { title: 'Khu phố (tùy chọn)', dataIndex: 'hamletId', render: (v: string | undefined, r) => editable
            ? <Select allowClear style={{ width: 200 }} value={v} onChange={(x) => set(r.key, { hamletId: x })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
            : hamlets.find((h) => h.id === v)?.name },
          { title: 'Cán bộ (tùy chọn)', dataIndex: 'userId', render: (v: string | undefined, r) => editable
            ? <Select allowClear style={{ width: 220 }} value={v} onChange={(x) => set(r.key, { userId: x })} options={(people.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />
            : v },
          { title: 'Số nhà kế hoạch', dataIndex: 'plannedCount', width: 160, render: (v: number, r) => editable ? <InputNumber min={0} value={v} onChange={(x) => set(r.key, { plannedCount: x ?? 0 })} /> : fmtNum(v) },
          ...(editable ? [{ key: 'del', width: 60, render: (_: unknown, r: PlanDto & { key: number }) => <Button type="text" danger icon={<DeleteOutlined />} onClick={() => setRows(rows.filter((x) => x.key !== r.key))} /> }] : []),
        ]}
      />
    </>
  )
}
