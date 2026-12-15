// PA-02 chọn nhà + sinh số, PA-03 kiểm tra hợp lệ, PA-04 trình duyệt / phê duyệt.
import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { Alert, App, Button, Card, Col, Descriptions, Dropdown, Form, Input, Modal, Row, Segmented, Select, Space, Statistic, Table, Tag, Tooltip, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { CheckCircleOutlined, CloseCircleOutlined, DeleteOutlined, EditOutlined, GatewayOutlined, PlusOutlined, SafetyCertificateOutlined, SendOutlined, ThunderboltOutlined, UndoOutlined } from '@ant-design/icons'
import type { Feature, FeatureCollection, Polygon } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { GeometryEditor } from '../../components/map/GeometryEditor'
import { fmtDateTime, fmtM, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { askReason } from '../houses/houseShared'
import { PlanForm, PlanStatusTag, type PlanFormValues } from './planShared'

interface Issue { houseId: string; code: string; message: string; severity: string }
interface Item {
  id: string; houseId: string; houseCode: string; side?: 'Left' | 'Right'; computedSide?: string; orderIndex: number; oldNumber?: string; currentNumber?: string
  proposedNumber?: string; isManualOverride: boolean; chainageM?: number; ownerName?: string; hamlet?: string; lng?: number; lat?: number; needsPlate: boolean; diff?: string; issues: Issue[]
}
interface Plan extends PlanFormValues {
  id: string; status: string; street: string; streetLengthM?: number; createdAt: string; submittedAt?: string; approvedAt?: string; rejectReason?: string
  streetGeometry?: number[][]; items: Item[]; summary: { total: number; changed: number; new: number; critical: number; warning: number }
}

const SIDE_LABEL = (p: Plan, s?: string) => (!s ? '' : `${s === 'Left' ? 'Trái' : 'Phải'}${p.splitOddEven ? (s === p.oddSide ? ' (lẻ)' : ' (chẵn)') : ''}`)

export default function PlanDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const can = useAuth((s) => s.can)
  const q = useQuery({ queryKey: ['plan', id], queryFn: async () => (await api.get<Plan>(`/plans/${id}`)).data })
  const p = q.data
  const editable = !!p && (p.status === 'Draft' || p.status === 'Rejected') && can('plan.manage')
  const [busy, setBusy] = React.useState<string>()
  const [filter, setFilter] = React.useState<'all' | 'issues' | 'changed'>('all')
  const [sel, setSel] = React.useState<string[]>([])
  const [editOpen, setEditOpen] = React.useState(false)
  const [lassoOpen, setLassoOpen] = React.useState(false)
  const [lasso, setLasso] = React.useState<Polygon | null>(null)
  const [form] = Form.useForm<PlanFormValues>()
  const mapRef = React.useRef<MlMap | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['plan', id] }); qc.invalidateQueries({ queryKey: ['plans'] }) }

  const run = async (key: string, fn: () => Promise<unknown>, ok?: string) => {
    setBusy(key)
    try { await fn(); if (ok) message.success(ok); refresh() } catch (e) { message.error(errMsg(e)) } finally { setBusy(undefined) }
  }

  // ---- Map preview: street line + houses with "old → proposed" labels ----
  const fc = React.useMemo<FeatureCollection | null>(() => {
    if (!p) return null
    const feats: Feature[] = []
    if (p.streetGeometry) feats.push({ type: 'Feature', properties: { kind: 'street' }, geometry: { type: 'LineString', coordinates: p.streetGeometry } })
    for (const i of p.items) {
      if (i.lng == null || i.lat == null) continue
      const err = i.issues.some((x) => x.severity === 'Nghiêm trọng')
      feats.push({
        type: 'Feature', geometry: { type: 'Point', coordinates: [i.lng, i.lat] },
        properties: { kind: 'house', id: i.houseId, label: i.proposedNumber ? (i.oldNumber && i.oldNumber !== i.proposedNumber ? `${i.oldNumber}→${i.proposedNumber}` : i.proposedNumber) : (i.oldNumber ?? '?'), side: i.side ?? 'none', err: err ? 1 : 0, sel: sel.includes(i.id) ? 1 : 0 },
      })
    }
    return { type: 'FeatureCollection', features: feats }
  }, [p, sel])

  const fitted = React.useRef(false)
  const drawMap = React.useCallback((map: MlMap) => {
    if (!fc || !p) return
    whenStyleReady(map, (m) => {
      setGeoJson(m, 'plan', fc)
      if (!fitted.current && fc.features.length) { fitted.current = true; m.resize(); fitToGeoJson(m, fc, 50) }
      if (!m.getLayer('plan-street')) {
        m.addLayer({ id: 'plan-street', type: 'line', source: 'plan', filter: ['==', ['get', 'kind'], 'street'], paint: { 'line-color': '#0b5cab', 'line-width': 5, 'line-opacity': 0.7 } })
        m.addLayer({ id: 'plan-arrows', type: 'symbol', source: 'plan', filter: ['==', ['get', 'kind'], 'street'], layout: { 'symbol-placement': 'line', 'symbol-spacing': 90, 'text-field': '›', 'text-size': 22, 'text-keep-upright': false }, paint: { 'text-color': '#ffffff' } })
        m.addLayer({
          id: 'plan-houses', type: 'circle', source: 'plan', filter: ['==', ['get', 'kind'], 'house'],
          paint: {
            'circle-radius': ['case', ['==', ['get', 'sel'], 1], 9, 6],
            'circle-color': ['case', ['==', ['get', 'err'], 1], '#cf1322', ['==', ['get', 'side'], p.oddSide], '#d46b08', ['==', ['get', 'side'], 'none'], '#8c8c8c', '#389e0d'],
            'circle-stroke-color': '#fff', 'circle-stroke-width': 2,
          },
        })
        m.addLayer({
          id: 'plan-labels', type: 'symbol', source: 'plan', filter: ['==', ['get', 'kind'], 'house'],
          layout: { 'text-field': ['get', 'label'], 'text-size': 12, 'text-offset': [0, -1.3], 'text-allow-overlap': false },
          paint: { 'text-color': '#1f1f1f', 'text-halo-color': '#ffffff', 'text-halo-width': 1.6 },
        })
      }
    })
  }, [fc, p])

  React.useEffect(() => { if (mapRef.current) drawMap(mapRef.current) }, [drawMap])

  if (!p) return <Card loading />

  const shown = p.items.filter((i) => filter === 'all' || (filter === 'issues' ? i.issues.length > 0 : i.proposedNumber && i.proposedNumber !== i.oldNumber))

  const saveNumber = (it: Item, v: string) => run('item', () => api.put(`/plans/${id}/items/${it.id}`, { proposedNumber: v }))
  const cols: ColumnsType<Item> = [
    { title: '#', dataIndex: 'orderIndex', width: 50, render: (v: number) => v + 1 },
    { title: 'Mã hồ sơ', dataIndex: 'houseCode', width: 130, render: (v, r) => <Link to={`/houses/${r.houseId}`}>{v}</Link> },
    {
      title: 'Bên đường', dataIndex: 'side', width: 140,
      render: (v: string | undefined, r) => editable ? (
        <Select size="small" value={v} style={{ width: 120 }} placeholder="Chưa rõ" onChange={(s) => run('item', () => api.put(`/plans/${id}/items/${r.id}`, { side: s }))}
          options={[{ value: 'Left', label: SIDE_LABEL(p, 'Left') }, { value: 'Right', label: SIDE_LABEL(p, 'Right') }]} />
      ) : SIDE_LABEL(p, v),
    },
    { title: 'Cách đầu tuyến', dataIndex: 'chainageM', width: 120, align: 'right', render: (v?: number) => fmtM(v) },
    { title: 'Số cũ', dataIndex: 'oldNumber', width: 90, render: (v?: string) => v ?? <Typography.Text type="secondary">Chưa có</Typography.Text> },
    {
      title: 'Số đề xuất', dataIndex: 'proposedNumber', width: 150,
      render: (v: string | undefined, r) => editable ? (
        <Space size={4}>
          <Input size="small" defaultValue={v} key={`${r.id}-${v}`} style={{ width: 80, fontWeight: 600 }} onPressEnter={(e) => saveNumber(r, (e.target as HTMLInputElement).value)} onBlur={(e) => e.target.value !== (v ?? '') && saveNumber(r, e.target.value)} />
          {r.isManualOverride && <Tooltip title="Sửa tay — bấm để trả về số tự sinh"><Button size="small" type="text" icon={<UndoOutlined />} onClick={() => run('item', () => api.put(`/plans/${id}/items/${r.id}`, { resetOverride: true }))} /></Tooltip>}
        </Space>
      ) : <b>{v}</b>,
    },
    { title: 'Chênh lệch', dataIndex: 'diff', width: 110, render: (v?: string, r?: Item) => v && <Tag color={v === 'Giữ nguyên' ? 'default' : v === 'Cấp mới' ? 'blue' : 'orange'}>{v}{r?.isManualOverride ? ' · sửa tay' : ''}</Tag> },
    { title: 'Chủ hộ', dataIndex: 'ownerName', width: 160, ellipsis: true },
    {
      title: 'Kiểm tra', key: 'iss',
      render: (_, r) => r.issues.length === 0 ? <CheckCircleOutlined style={{ color: '#389e0d' }} /> : (
        <Space direction="vertical" size={0}>{r.issues.map((x, k) => <Typography.Text key={k} type={x.severity === 'Nghiêm trọng' ? 'danger' : 'warning'}>• {x.message}</Typography.Text>)}</Space>
      ),
    },
  ]

  const openEdit = () => { form.setFieldsValue(p); setEditOpen(true) }
  const approve = () => {
    let decisionNo = ''
    modal.confirm({
      title: `Phê duyệt phương án ${p.code}?`,
      content: (
        <Space direction="vertical" style={{ width: '100%' }}>
          <span>Số đề xuất của {fmtNum(p.summary.total)} nhà sẽ trở thành số chính thức, ghi lịch sử địa chỉ và cấp biển số cho nhà cần gắn biển.</span>
          <Input placeholder="Số quyết định (không bắt buộc), VD: 123/QĐ-UBND" onChange={(e) => (decisionNo = e.target.value)} />
        </Space>
      ),
      okText: 'Phê duyệt',
      onOk: () => run('approve', async () => {
        const r = (await api.post<{ created: number; changed: number; plates: number }>(`/plans/${id}/approve`, { decisionNo: decisionNo || undefined })).data
        message.success(`Đã phê duyệt: ${r.created} cấp mới, ${r.changed} cấp đổi, ${r.plates} biển số được cấp`)
        qc.invalidateQueries({ queryKey: ['houses'] })
      }),
    })
  }

  return (
    <>
      <PageHeader
        title={<Space>{p.code} — {p.name} <PlanStatusTag status={p.status} /></Space>}
        sub={<>Tuyến <b>{p.street}</b> ({fmtM(p.streetLengthM)}) · lập {fmtDateTime(p.createdAt)}{p.submittedAt && ` · trình ${fmtDateTime(p.submittedAt)}`}{p.approvedAt && ` · xử lý ${fmtDateTime(p.approvedAt)}`}</>}
        extra={
          <Space wrap>
            {editable && <Button icon={<EditOutlined />} onClick={openEdit}>Sửa cấu hình</Button>}
            {editable && (
              <Dropdown menu={{
                items: [
                  { key: 'all', label: p.scope === 'Segment' ? 'Lấy tất cả nhà trong đoạn' : 'Lấy tất cả nhà thuộc tuyến' },
                  { key: 'lasso', label: 'Khoanh vùng trên bản đồ', icon: <GatewayOutlined /> },
                ],
                onClick: ({ key }) => key === 'lasso' ? (setLasso(null), setLassoOpen(true)) : run('add', async () => {
                  const r = (await api.post<{ added: number; skipped: number; skippedInOtherPlans: string[] }>(`/plans/${id}/houses`, { allInScope: true })).data
                  message.success(`Đã thêm ${r.added} nhà${r.skipped ? `; ${r.skipped} nhà đang thuộc phương án khác (${r.skippedInOtherPlans.join(', ')})` : ''}`)
                }),
              }}>
                <Button icon={<PlusOutlined />} loading={busy === 'add'}>Thêm nhà</Button>
              </Dropdown>
            )}
            {editable && <Button type="primary" ghost icon={<ThunderboltOutlined />} loading={busy === 'gen'} disabled={p.items.length === 0}
              onClick={() => run('gen', async () => { const r = (await api.post<{ critical: number; warning: number }>(`/plans/${id}/generate`)).data; message.info(`Đã sinh số. ${r.critical} lỗi nghiêm trọng, ${r.warning} cảnh báo.`) })}>Sinh số tự động</Button>}
            <Button icon={<SafetyCertificateOutlined />} loading={busy === 'val'} disabled={p.items.length === 0}
              onClick={() => run('val', async () => { const r = (await api.post<{ critical: number; warning: number; canSubmit: boolean }>(`/plans/${id}/validate`)).data; (r.canSubmit ? message.success : message.warning)(`Kiểm tra: ${r.critical} lỗi nghiêm trọng, ${r.warning} cảnh báo`) })}>Kiểm tra</Button>
            {editable && can('plan.submit') && <Button type="primary" icon={<SendOutlined />} loading={busy === 'submit'} onClick={() => run('submit', () => api.post(`/plans/${id}/submit`), 'Đã trình duyệt')}>Trình duyệt</Button>}
            {p.status === 'Pending' && can('plan.approve') && <Button type="primary" icon={<CheckCircleOutlined />} loading={busy === 'approve'} onClick={approve}>Phê duyệt</Button>}
            {p.status === 'Pending' && can('plan.approve') && <Button danger icon={<CloseCircleOutlined />} onClick={async () => { const r = await askReason(modal, 'Từ chối phương án', 'Lý do từ chối (bắt buộc)'); if (r) run('reject', () => api.post(`/plans/${id}/reject`, { reason: r }), 'Đã từ chối') }}>Từ chối</Button>}
            {editable && <Button danger icon={<DeleteOutlined />} onClick={() => modal.confirm({ title: 'Xóa phương án?', okButtonProps: { danger: true }, onOk: async () => { await api.delete(`/plans/${id}`); nav('/plans') } })} />}
          </Space>
        }
      />
      {p.status === 'Rejected' && p.rejectReason && <Alert type="error" showIcon style={{ marginBottom: 12 }} message="Phương án bị từ chối" description={p.rejectReason} />}
      {p.status === 'Approved' && <Alert type="success" showIcon style={{ marginBottom: 12 }} message="Phương án đã được phê duyệt — số đề xuất đã trở thành số chính thức trong hồ sơ." />}
      <Row gutter={12}>
        <Col xs={24} xl={9}>
          <Card size="small" style={{ marginBottom: 12 }}>
            <Descriptions size="small" column={1} items={[
              { key: 's', label: 'Phạm vi', children: p.scope === 'Whole' ? 'Toàn tuyến' : `${fmtM(p.fromChainageM)} – ${fmtM(p.toChainageM)} từ điểm đầu tuyến` },
              { key: 'm', label: 'Phương pháp', children: p.method === 'Distance' ? `Theo khoảng cách (${p.distanceUnitM} m / số)` : `Tuần tự, bắt đầu ${p.startNumber}, bước ${p.step}` },
              { key: 'o', label: 'Chẵn/lẻ', children: p.splitOddEven ? `Tách hai bên — số lẻ bên ${p.oddSide === 'Left' ? 'trái' : 'phải'}` : 'Không tách' },
            ]} />
            <Row gutter={8} style={{ marginTop: 8 }}>
              <Col span={6}><Statistic title="Nhà" value={p.summary.total} /></Col>
              <Col span={6}><Statistic title="Đổi số" value={p.summary.changed} /></Col>
              <Col span={6}><Statistic title="Lỗi" value={p.summary.critical} valueStyle={{ color: p.summary.critical ? '#cf1322' : undefined }} /></Col>
              <Col span={6}><Statistic title="Cảnh báo" value={p.summary.warning} valueStyle={{ color: p.summary.warning ? '#d48806' : undefined }} /></Col>
            </Row>
          </Card>
          <Card size="small" title="Xem trước trên bản đồ" styles={{ body: { padding: 0 } }}>
            <BaseMap height={460} compact onMapCreated={(m) => { mapRef.current = m }} onStyleReady={drawMap} />
            <div style={{ padding: 8, fontSize: 12 }}>
              <Space wrap>
                <span><span className="ba-dot" style={{ background: '#d46b08' }} /> Bên lẻ</span>
                <span><span className="ba-dot" style={{ background: '#389e0d' }} /> Bên chẵn</span>
                <span><span className="ba-dot" style={{ background: '#cf1322' }} /> Có lỗi</span>
                <span>Nhãn: số cũ → số đề xuất; mũi tên: hướng đánh số</span>
              </Space>
            </div>
          </Card>
        </Col>
        <Col xs={24} xl={15}>
          <Card size="small" title="Đối chiếu số cũ | số đề xuất" extra={
            <Space>
              {editable && sel.length > 0 && <Button size="small" danger onClick={() => run('rm', () => api.post(`/plans/${id}/items/remove`, { itemIds: sel }).then(() => setSel([])), 'Đã bỏ nhà khỏi phương án')}>Bỏ {sel.length} nhà</Button>}
              <Segmented size="small" value={filter} onChange={(v) => setFilter(v as typeof filter)} options={[{ value: 'all', label: 'Tất cả' }, { value: 'changed', label: 'Đổi số' }, { value: 'issues', label: 'Có lỗi' }]} />
            </Space>
          }>
            <Table rowKey="id" size="small" columns={cols} dataSource={shown} loading={q.isFetching && !!busy}
              rowSelection={editable ? { selectedRowKeys: sel, onChange: (k) => setSel(k as string[]) } : undefined}
              onRow={(r) => ({ onClick: () => { if (r.lng != null && r.lat != null) mapRef.current?.flyTo({ center: [r.lng, r.lat], zoom: 18 }) } })}
              pagination={{ pageSize: 50, showSizeChanger: false }} scroll={{ x: 1100 }}
              locale={{ emptyText: editable ? 'Chưa có nhà. Bấm "Thêm nhà" để lấy nhà thuộc tuyến hoặc khoanh vùng trên bản đồ.' : 'Không có dữ liệu' }} />
          </Card>
        </Col>
      </Row>

      <Modal open={editOpen} title="Cấu hình phương án" width={760} okText="Lưu" onCancel={() => setEditOpen(false)}
        onOk={async () => { const v = await form.validateFields(); await run('edit', () => api.put(`/plans/${id}`, v), 'Đã lưu. Bấm "Sinh số tự động" để áp dụng cấu hình mới.'); setEditOpen(false) }}>
        <PlanForm form={form} lockStreet />
      </Modal>

      <Modal open={lassoOpen} title="Khoanh vùng chọn nhà" width={900} okText="Thêm nhà trong vùng" okButtonProps={{ disabled: !lasso }} onCancel={() => setLassoOpen(false)} destroyOnHidden
        onOk={() => run('add', async () => {
          const r = (await api.post<{ added: number; skipped: number }>(`/plans/${id}/houses`, { polygon: lasso!.coordinates[0] })).data
          message.success(`Đã thêm ${r.added} nhà`); setLassoOpen(false)
        })}>
        <Typography.Paragraph type="secondary">Vẽ đa giác bao quanh các nhà cần đưa vào phương án (chỉ lấy nhà thuộc tuyến {p.street}).</Typography.Paragraph>
        <GeometryEditor kind="polygon" value={lasso} onChange={(g) => setLasso(g as Polygon | null)} context={fc ?? undefined} height={480} />
      </Modal>
    </>
  )
}
