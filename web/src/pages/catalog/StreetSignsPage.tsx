import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Col, DatePicker, Form, Input, Modal, Popconfirm, Row, Select, Space, Table, Tag } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import * as maplibregl from 'maplibre-gl'
import type { Map as MlMap } from 'maplibre-gl'
import dayjs from 'dayjs'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { useEnums, useStreetsLite } from '../../lib/meta'
import { fmtDate } from '../../lib/format'
import { useAuth } from '../../stores/auth'

interface Sign {
  id: string
  streetId: string
  street?: string
  lng?: number
  lat?: number
  status: string
  installedAt?: string
  notes?: string
}

const COLORS: Record<string, string> = { Installed: '#52c41a', NotInstalled: '#8c8c8c', Damaged: '#f5222d' }

/** DM-07 Biển tên đường. */
export default function StreetSignsPage() {
  const qc = useQueryClient()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const { options, label } = useEnums()
  const streets = useStreetsLite()
  const [streetId, setStreetId] = React.useState<string>()
  const [editing, setEditing] = React.useState<Sign | 'new' | null>(null)
  const [pos, setPos] = React.useState<{ lng: number; lat: number } | null>(null)
  const [form] = Form.useForm()
  const mapRef = React.useRef<MlMap | null>(null)
  const pickRef = React.useRef<maplibregl.Marker | null>(null)
  const q = useQuery({ queryKey: ['street-signs', streetId], queryFn: async () => (await api.get<Sign[]>('/street-signs', { params: { streetId } })).data })
  const refresh = () => qc.invalidateQueries({ queryKey: ['street-signs'] })

  const draw = React.useCallback(
    (map: MlMap) => {
      setGeoJson(map, 'signs', {
        type: 'FeatureCollection',
        features: (q.data ?? []).filter((s) => s.lng != null).map((s) => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [s.lng!, s.lat!] }, properties: { id: s.id, street: s.street, color: COLORS[s.status] } })),
      })
      if (!map.getLayer('signs'))
        map.addLayer({ id: 'signs', type: 'circle', source: 'signs', paint: { 'circle-radius': 7, 'circle-color': ['get', 'color'], 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 } })
      if (!map.getLayer('signs-label'))
        map.addLayer({ id: 'signs-label', type: 'symbol', source: 'signs', minzoom: 16, layout: { 'text-field': ['get', 'street'], 'text-size': 11, 'text-offset': [0, 1.3], 'text-font': ['Open Sans Regular'] }, paint: { 'text-halo-color': '#fff', 'text-halo-width': 1.5 } })
    },
    [q.data],
  )
  React.useEffect(() => {
    if (mapRef.current) whenStyleReady(mapRef.current, draw)
  }, [draw])

  React.useEffect(() => {
    if (editing) {
      const s = editing === 'new' ? null : editing
      form.setFieldsValue(s ? { ...s, installedAt: s.installedAt ? dayjs(s.installedAt) : undefined } : { status: 'Installed', streetId })
      setPos(s?.lng != null ? { lng: s.lng, lat: s.lat! } : null)
    }
  }, [editing, form, streetId])

  React.useEffect(() => {
    const map = mapRef.current
    if (!map) return
    pickRef.current?.remove()
    pickRef.current = editing && pos ? new maplibregl.Marker({ color: '#d4380d' }).setLngLat([pos.lng, pos.lat]).addTo(map) : null
  }, [pos, editing])

  const save = async () => {
    const v = await form.validateFields()
    if (!pos) return message.warning('Bấm vào bản đồ để chọn vị trí biển')
    const body = { ...v, lng: pos.lng, lat: pos.lat, installedAt: v.installedAt?.toISOString() }
    try {
      if (editing === 'new') await api.post('/street-signs', body)
      else await api.put(`/street-signs/${(editing as Sign).id}`, body)
      setEditing(null)
      refresh()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <div>
      <PageHeader
        title="Biển tên đường"
        sub="Vị trí, tình trạng biển tên đường (DM-07)"
        extra={
          can('catalog.streets.manage') && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>
              Thêm biển
            </Button>
          )
        }
      />
      <Row gutter={12}>
        <Col xs={24} lg={10}>
          <Space style={{ marginBottom: 8 }}>
            <Select allowClear showSearch optionFilterProp="label" placeholder="Lọc theo tuyến" style={{ width: 260 }} value={streetId} onChange={setStreetId} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
          </Space>
          <Table<Sign>
            rowKey="id"
            size="small"
            loading={q.isLoading}
            dataSource={q.data}
            pagination={{ pageSize: 15 }}
            onRow={(r) => ({ onClick: () => r.lng != null && mapRef.current?.flyTo({ center: [r.lng, r.lat!], zoom: 18 }) })}
            columns={[
              { title: 'Tuyến', dataIndex: 'street' },
              { title: 'Tình trạng', dataIndex: 'status', width: 110, render: (v) => <Tag color={COLORS[v]}>{label('StreetSignStatus', v)}</Tag> },
              { title: 'Ngày gắn', dataIndex: 'installedAt', width: 100, render: fmtDate },
              {
                title: '',
                width: 110,
                render: (_, r) =>
                  can('catalog.streets.manage') && (
                    <Space size={4}>
                      <Button size="small" onClick={() => setEditing(r)}>
                        Sửa
                      </Button>
                      <Popconfirm title="Xóa biển?" okText="Xóa" cancelText="Hủy" onConfirm={async () => { await api.delete(`/street-signs/${r.id}`); refresh() }}>
                        <Button size="small" danger>
                          Xóa
                        </Button>
                      </Popconfirm>
                    </Space>
                  ),
              },
            ]}
          />
        </Col>
        <Col xs={24} lg={14}>
          <BaseMap
            height="calc(100vh - 200px)"
            style={{ minHeight: 400 }}
            onStyleReady={draw}
            onMapCreated={(m) => {
              mapRef.current = m
              m.on('click', (e) => setPos({ lng: e.lngLat.lng, lat: e.lngLat.lat }))
            }}
          />
        </Col>
      </Row>
      <Modal open={!!editing} title={editing === 'new' ? 'Thêm biển tên đường' : 'Sửa biển tên đường'} onCancel={() => setEditing(null)} onOk={save} okText="Lưu" cancelText="Hủy" mask={false} style={{ top: 20, right: 20, position: 'absolute' }}>
        <Form form={form} layout="vertical">
          <Form.Item name="streetId" label="Tuyến" rules={[{ required: true }]}>
            <Select showSearch optionFilterProp="label" options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
          </Form.Item>
          <Form.Item name="status" label="Tình trạng">
            <Select options={options('StreetSignStatus')} />
          </Form.Item>
          <Form.Item name="installedAt" label="Ngày gắn">
            <DatePicker format="DD/MM/YYYY" />
          </Form.Item>
          <Form.Item name="notes" label="Ghi chú">
            <Input.TextArea rows={2} />
          </Form.Item>
          <div style={{ fontSize: 12, opacity: 0.75 }}>{pos ? `Vị trí: ${pos.lat.toFixed(6)}, ${pos.lng.toFixed(6)}` : 'Bấm vào bản đồ để chọn vị trí biển'}</div>
        </Form>
      </Modal>
    </div>
  )
}
