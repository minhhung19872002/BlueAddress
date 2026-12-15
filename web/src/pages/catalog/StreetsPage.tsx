import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { App, Button, Card, Col, Drawer, Form, Input, InputNumber, Popconfirm, Progress, Row, Select, Space, Table, Tag, Tooltip } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { DownloadOutlined, EditOutlined, NodeIndexOutlined, PlusOutlined, SwapOutlined } from '@ant-design/icons'
import type { FeatureCollection, LineString } from 'geojson'
import { api, clean, download, errMsg, type Paged } from '../../api/client'
import { PageHeader, useColumnPicker } from '../../components/common'
import { GeometryEditor } from '../../components/map/GeometryEditor'
import { useEnums, useHamlets, useStreetsLite } from '../../lib/meta'
import { fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'

interface StreetRow {
  id: string
  code: string
  name: string
  type: string
  parentStreetId?: string
  parentStreet?: string
  startPointName?: string
  endPointName?: string
  lengthM?: number
  oddSide: string
  numberingMethod: string
  widthM?: number
  aliases: string[]
  status: string
  hasGeometry: boolean
  hamletIds: string[]
  houseCount: number
  numberedCount: number
  plateInstalledCount: number
}

/** DM-02 Danh mục đường, phố, hẻm; DM-03 số hóa tuyến. */
export default function StreetsPage() {
  const qc = useQueryClient()
  const nav = useNavigate()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const { options, label } = useEnums()
  const hamlets = useHamlets()
  const lite = useStreetsLite()
  const [q, setQ] = React.useState('')
  const [type, setType] = React.useState<string>()
  const [hamletId, setHamletId] = React.useState<string>()
  const [page, setPage] = React.useState({ page: 1, pageSize: 20 })
  const [editing, setEditing] = React.useState<string | 'new' | null>(null)
  const [geoEdit, setGeoEdit] = React.useState<string | null>(null)

  const params = clean({ q, type, hamletId, ...page })
  const list = useQuery({ queryKey: ['streets', 'list', params], queryFn: async () => (await api.get<Paged<StreetRow>>('/streets', { params })).data, placeholderData: (p) => p })
  const refresh = () => qc.invalidateQueries({ queryKey: ['streets'] })

  const reverse = async (id: string) => {
    try {
      const r = await api.post(`/streets/${id}/reverse`)
      message.success(`Đã đảo chiều tuyến, tính lại vị trí ${r.data.housesRecomputed} nhà`)
      refresh()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const columns: ColumnsType<StreetRow> = [
    { key: 'code', title: 'Mã', dataIndex: 'code', width: 80 },
    { key: 'name', title: 'Tên tuyến', dataIndex: 'name', render: (v, r) => (<><b>{v}</b>{r.aliases?.length > 0 && <div style={{ fontSize: 12, opacity: 0.65 }}>Tên khác: {r.aliases.join('; ')}</div>}</>) },
    { key: 'type', title: 'Loại', width: 80, render: (_, r) => label('StreetType', r.type) },
    { key: 'parent', title: 'Tuyến cha', dataIndex: 'parentStreet', width: 150 },
    { key: 'ends', title: 'Điểm đầu → điểm cuối', width: 240, render: (_, r) => `${r.startPointName ?? '?'} → ${r.endPointName ?? '?'}` },
    { key: 'length', title: 'Chiều dài', dataIndex: 'lengthM', width: 100, align: 'right', render: (v) => (v ? `${fmtNum(v)} m` : <Tag color="orange">Chưa số hóa</Tag>) },
    { key: 'odd', title: 'Số lẻ', width: 80, render: (_, r) => (r.oddSide === 'Left' ? 'Bên trái' : 'Bên phải') },
    { key: 'houses', title: 'Nhà', dataIndex: 'houseCount', width: 70, align: 'right', render: (v, r) => <a onClick={() => nav(`/houses?streetId=${r.id}`)}>{fmtNum(v)}</a> },
    {
      key: 'progress',
      title: 'Đã đánh số / gắn biển',
      width: 170,
      render: (_, r) =>
        r.houseCount ? (
          <Tooltip title={`${r.numberedCount} có số, ${r.plateInstalledCount} đã gắn biển`}>
            <Progress size="small" percent={Math.round((r.numberedCount / r.houseCount) * 100)} success={{ percent: Math.round((r.plateInstalledCount / r.houseCount) * 100) }} />
          </Tooltip>
        ) : null,
    },
    {
      key: 'actions',
      title: '',
      width: 150,
      fixed: 'right',
      render: (_, r) => (
        <Space size={4}>
          {can('catalog.streets.manage') && <Button size="small" icon={<EditOutlined />} onClick={() => setEditing(r.id)} />}
          {can('catalog.streets.edit_geometry') && (
            <Tooltip title="Số hóa / sửa hình học">
              <Button size="small" icon={<NodeIndexOutlined />} onClick={() => setGeoEdit(r.id)} />
            </Tooltip>
          )}
          {can('catalog.streets.edit_geometry') && r.hasGeometry && (
            <Popconfirm title="Đảo chiều tuyến (đổi hướng đánh số)? Vị trí và bên đường của các nhà sẽ được tính lại." onConfirm={() => reverse(r.id)} okText="Đảo chiều" cancelText="Hủy">
              <Tooltip title="Đảo chiều">
                <Button size="small" icon={<SwapOutlined />} />
              </Tooltip>
            </Popconfirm>
          )}
          {can('catalog.streets.manage') && (
            <Popconfirm
              title="Xóa tuyến này?"
              onConfirm={async () => {
                try {
                  await api.delete(`/streets/${r.id}`)
                  refresh()
                } catch (e) {
                  message.error(errMsg(e))
                }
              }}
              okText="Xóa"
              cancelText="Hủy"
              okButtonProps={{ danger: true }}
            >
              <Button size="small" danger>
                Xóa
              </Button>
            </Popconfirm>
          )}
        </Space>
      ),
    },
  ]
  const { visible, picker } = useColumnPicker('streets', columns)

  return (
    <div>
      <PageHeader
        title="Đường, phố, hẻm"
        sub="Danh mục tuyến và số hóa hình học (DM-02, DM-03)"
        extra={
          <>
            {can('catalog.streets.manage') && (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>
                Thêm tuyến
              </Button>
            )}
            <Button icon={<DownloadOutlined />} onClick={() => download('/streets/export', clean({ q, type, hamletId }), 'tuyen-duong.xlsx')}>
              Xuất Excel
            </Button>
          </>
        }
      />
      <Card size="small" style={{ marginBottom: 8 }}>
        <Space wrap>
          <Input.Search allowClear placeholder="Tên, mã, tên khác" style={{ width: 260 }} onSearch={(v) => { setQ(v); setPage((p) => ({ ...p, page: 1 })) }} />
          <Select allowClear placeholder="Loại" style={{ width: 120 }} value={type} onChange={setType} options={options('StreetType')} />
          <Select allowClear placeholder="Khu phố" style={{ width: 140 }} value={hamletId} onChange={setHamletId} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          {picker}
        </Space>
      </Card>
      <Table<StreetRow>
        rowKey="id"
        size="small"
        loading={list.isFetching}
        dataSource={list.data?.items}
        columns={visible}
        scroll={{ x: 1200 }}
        pagination={{ current: page.page, pageSize: page.pageSize, total: list.data?.total, showSizeChanger: true, onChange: (p, s) => setPage({ page: p, pageSize: s }), showTotal: (t) => `${t} tuyến` }}
      />
      {editing && <StreetDrawer id={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={refresh} streets={lite.data ?? []} />}
      {geoEdit && <GeometryDrawer id={geoEdit} onClose={() => setGeoEdit(null)} onSaved={refresh} />}
    </div>
  )
}

function StreetDrawer({ id, onClose, onSaved, streets }: { id: string | null; onClose: () => void; onSaved: () => void; streets: { id: string; name: string }[] }) {
  const [form] = Form.useForm()
  const { message } = App.useApp()
  const { options } = useEnums()
  const hamlets = useHamlets()
  const can = useAuth((s) => s.can)
  const [geometry, setGeometry] = React.useState<LineString | null>(null)
  const [saving, setSaving] = React.useState(false)
  const detail = useQuery({ queryKey: ['streets', 'detail', id], enabled: !!id, queryFn: async () => (await api.get(`/streets/${id}`)).data })
  React.useEffect(() => {
    if (detail.data) {
      form.setFieldsValue({ ...detail.data, aliases: detail.data.aliases ?? [] })
      setGeometry(detail.data.geometry ?? null)
    }
  }, [detail.data, form])

  const save = async () => {
    const v = await form.validateFields()
    setSaving(true)
    try {
      const body = { ...v, geometry }
      if (id) await api.put(`/streets/${id}`, body)
      else await api.post('/streets', body)
      message.success('Đã lưu tuyến')
      onSaved()
      onClose()
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setSaving(false)
    }
  }

  return (
    <Drawer
      open
      width={Math.min(980, window.innerWidth)}
      title={id ? `Sửa tuyến ${detail.data?.name ?? ''}` : 'Thêm tuyến'}
      onClose={onClose}
      extra={
        <Button type="primary" loading={saving} onClick={save}>
          Lưu
        </Button>
      }
    >
      <Form form={form} layout="vertical" initialValues={{ type: 'Duong', oddSide: 'Left', numberingMethod: 'Sequential', distanceUnitM: 2, aliases: [], hamletIds: [] }}>
        <Row gutter={12}>
          <Col xs={12} md={6}>
            <Form.Item name="code" label="Mã tuyến" rules={[{ required: true }]}>
              <Input />
            </Form.Item>
          </Col>
          <Col xs={12} md={12}>
            <Form.Item name="name" label="Tên tuyến" rules={[{ required: true }]}>
              <Input />
            </Form.Item>
          </Col>
          <Col xs={12} md={6}>
            <Form.Item name="type" label="Loại">
              <Select options={options('StreetType')} />
            </Form.Item>
          </Col>
          <Col xs={24} md={12}>
            <Form.Item name="parentStreetId" label="Tuyến cha (với hẻm/ngõ)">
              <Select allowClear showSearch optionFilterProp="label" options={streets.filter((s) => s.id !== id).map((s) => ({ value: s.id, label: s.name }))} />
            </Form.Item>
          </Col>
          <Col xs={24} md={12}>
            <Form.Item name="hamletIds" label="Thuộc khu phố">
              <Select mode="multiple" options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
            </Form.Item>
          </Col>
          <Col xs={24} md={12}>
            <Form.Item name="startPointName" label="Điểm đầu (tên)">
              <Input />
            </Form.Item>
          </Col>
          <Col xs={24} md={12}>
            <Form.Item name="endPointName" label="Điểm cuối (tên)">
              <Input />
            </Form.Item>
          </Col>
          <Col xs={12} md={6}>
            <Form.Item name="oddSide" label="Số lẻ nằm bên" tooltip="Theo hướng đánh số (điểm đầu → điểm cuối). TT 08/2024: mặc định bên trái">
              <Select options={options('Side')} />
            </Form.Item>
          </Col>
          <Col xs={12} md={6}>
            <Form.Item name="numberingMethod" label="Cách đánh số">
              <Select options={options('NumberingMethod')} />
            </Form.Item>
          </Col>
          <Col xs={12} md={6}>
            <Form.Item name="distanceUnitM" label="Khoảng cách / số (m)">
              <InputNumber min={0.5} step={0.5} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col xs={12} md={6}>
            <Form.Item name="widthM" label="Bề rộng (m)">
              <InputNumber min={0} style={{ width: '100%' }} />
            </Form.Item>
          </Col>
          <Col span={24}>
            <Form.Item name="aliases" label="Tên khác / cách viết khác (dùng khi đối soát dữ liệu nhập)">
              <Select mode="tags" tokenSeparators={[';']} />
            </Form.Item>
          </Col>
        </Row>
      </Form>
      {can('catalog.streets.edit_geometry') && (!id || detail.data) && <GeometryEditor kind="line" value={detail.data?.geometry} onChange={(g) => setGeometry(g as LineString | null)} height={380} />}
    </Drawer>
  )
}

function GeometryDrawer({ id, onClose, onSaved }: { id: string; onClose: () => void; onSaved: () => void }) {
  const { message } = App.useApp()
  const [geometry, setGeometry] = React.useState<LineString | null>(null)
  const detail = useQuery({ queryKey: ['streets', 'detail', id], queryFn: async () => (await api.get(`/streets/${id}`)).data })
  const ctx = useQuery({ queryKey: ['streets', 'geojson'], queryFn: async () => (await api.get<FeatureCollection>('/streets/geojson')).data })
  const save = async () => {
    try {
      const r = await api.put(`/streets/${id}/geometry`, geometry)
      message.success(`Đã lưu hình học (${fmtNum(r.data.lengthM)} m), tính lại vị trí ${r.data.housesRecomputed} nhà`)
      onSaved()
      onClose()
    } catch (e) {
      message.error(errMsg(e))
    }
  }
  return (
    <Drawer
      open
      width={Math.min(1100, window.innerWidth)}
      title={`Số hóa tuyến: ${detail.data?.name ?? ''}`}
      onClose={onClose}
      extra={
        <Button type="primary" onClick={save} disabled={!geometry}>
          Lưu hình học
        </Button>
      }
    >
      {detail.data && ctx.data && (
        <GeometryEditor
          kind="line"
          value={detail.data.geometry}
          context={{ type: 'FeatureCollection', features: ctx.data.features.filter((f) => f.properties?.id !== id) }}
          onChange={(g) => setGeometry(g as LineString | null)}
          height="calc(100vh - 170px)"
        />
      )}
    </Drawer>
  )
}
