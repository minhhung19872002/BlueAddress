// §9 Cảnh báo trùng số / sai quy tắc đánh số (kết quả job kiểm tra hằng đêm hoặc chạy ngay).
import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { App, Badge, Button, Card, Input, Segmented, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { CheckOutlined, EnvironmentOutlined, StopOutlined, SyncOutlined } from '@ant-design/icons'
import { api, clean, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useEnums, useHamlets, useStreetsLite } from '../../lib/meta'
import { fmtDateTime, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { askReason } from '../houses/houseShared'

interface Warning {
  id: string; type: string; status: string; message: string; createdAt: string; handledAt?: string; handleNote?: string; relatedHouseId?: string
  houseId: string; houseCode: string; currentNumber?: string; newAddress?: string; street?: string; hamlet?: string; lng?: number; lat?: number
}
interface Res { total: number; items: Warning[]; counts: Record<string, number> }

const TYPE_COLOR: Record<string, string> = { Duplicate: 'red', WrongParity: 'volcano', WrongOrder: 'orange', SubWithoutMain: 'gold', FarFromStreet: 'purple' }
const STATUS_COLOR: Record<string, string> = { New: 'red', Processing: 'blue', Resolved: 'green', Ignored: 'default' }

export default function WarningsPage() {
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const { label, options } = useEnums()
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const can = useAuth((s) => s.can)
  const [sp, setSp] = useSearchParams()
  const f = Object.fromEntries(sp.entries()) as Record<string, string>
  const page = Number(f.page ?? 1)
  const set = (patch: Record<string, string | undefined>) => {
    const n = { ...f, ...patch, page: patch.page ?? '1' }
    setSp(clean(n) as Record<string, string>)
  }
  const [sel, setSel] = React.useState<string[]>([])
  const [running, setRunning] = React.useState(false)

  const q = useQuery({
    queryKey: ['warnings', f],
    queryFn: async () => (await api.get<Res>('/warnings', { params: clean({ type: f.type, status: f.status, streetId: f.streetId, hamletId: f.hamletId, q: f.q, page, pageSize: 50 }) })).data,
  })

  const run = async () => {
    setRunning(true)
    try {
      const r = (await api.post<{ found: number; created: number; resolved: number }>('/warnings/run')).data
      message.success(`Đã kiểm tra: ${fmtNum(r.found)} vi phạm, ${fmtNum(r.created)} cảnh báo mới, ${fmtNum(r.resolved)} cảnh báo tự đóng`)
      qc.invalidateQueries({ queryKey: ['warnings'] }); qc.invalidateQueries({ queryKey: ['houses'] })
    } catch (e) { message.error(errMsg(e)) } finally { setRunning(false) }
  }

  const handle = async (ids: string[], status: string) => {
    let note: string | undefined
    if (status === 'Ignored') {
      note = (await askReason(modal, 'Bỏ qua cảnh báo', 'Lý do bỏ qua (VD: nhà góc có 2 mặt tiền, đã xác minh thực địa)')) ?? undefined
      if (!note) return
    }
    try {
      await api.post('/warnings/handle', { ids, status, note })
      message.success('Đã cập nhật')
      setSel([])
      qc.invalidateQueries({ queryKey: ['warnings'] }); qc.invalidateQueries({ queryKey: ['houses'] })
    } catch (e) { message.error(errMsg(e)) }
  }

  const cols: ColumnsType<Warning> = [
    { title: 'Loại', dataIndex: 'type', width: 170, render: (v: string) => <Tag color={TYPE_COLOR[v]}>{label('WarningType', v)}</Tag> },
    { title: 'Hồ sơ', key: 'h', width: 200, render: (_, w) => <Space direction="vertical" size={0}><Link to={`/houses/${w.houseId}`}>{w.houseCode}</Link><Typography.Text type="secondary">{w.hamlet}</Typography.Text></Space> },
    { title: 'Số / tuyến', key: 'n', width: 200, render: (_, w) => <span><b>{w.currentNumber}</b> {w.street}</span> },
    { title: 'Nội dung', dataIndex: 'message', render: (v: string, w) => (
      <Space direction="vertical" size={0}>
        <span>{v}</span>
        {w.relatedHouseId && <Link to={`/houses/${w.relatedHouseId}`}>Xem hồ sơ liên quan</Link>}
        {w.handleNote && <Typography.Text type="secondary">Ghi chú: {w.handleNote}</Typography.Text>}
      </Space>
    ) },
    { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (v: string) => <Badge color={STATUS_COLOR[v]} text={label('WarningStatus', v)} /> },
    { title: 'Phát hiện', dataIndex: 'createdAt', width: 140, render: (v: string) => fmtDateTime(v) },
    {
      title: '', key: 'a', width: 230, render: (_, w) => (
        <Space size={4}>
          {w.lng != null && <Link to={`/map?focus=${w.houseId}`}><Button size="small" icon={<EnvironmentOutlined />} /></Link>}
          {can('house.update') && <Link to={`/houses/${w.houseId}/edit`}><Button size="small">Sửa hồ sơ</Button></Link>}
          {can('house.update') && w.status !== 'Ignored' && <Button size="small" icon={<StopOutlined />} onClick={() => handle([w.id], 'Ignored')}>Bỏ qua</Button>}
        </Space>
      ),
    },
  ]

  const counts = q.data?.counts ?? {}
  return (
    <>
      <PageHeader title="Cảnh báo trùng số, sai quy tắc" sub="Hệ thống tự kiểm tra lúc 01:00 hằng đêm; cảnh báo tự đóng khi hồ sơ đã được sửa đúng."
        extra={can('house.update') && <Button type="primary" icon={<SyncOutlined />} loading={running} onClick={run}>Kiểm tra ngay</Button>} />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Segmented value={f.type ?? ''} onChange={(v) => set({ type: (v as string) || undefined })}
            options={[{ value: '', label: `Tất cả (${fmtNum(Object.values(counts).reduce((a, b) => a + b, 0))})` }, ...options('WarningType').map((o) => ({ value: o.value, label: `${o.label}${counts[o.value] ? ` (${fmtNum(counts[o.value])})` : ''}` }))]} />
        </Space>
        <Space wrap style={{ marginBottom: 12 }}>
          <Input.Search allowClear placeholder="Mã hồ sơ, số nhà…" defaultValue={f.q} style={{ width: 220 }} onSearch={(v) => set({ q: v || undefined })} />
          <Select allowClear placeholder="Khu phố" style={{ width: 150 }} value={f.hamletId} onChange={(v) => set({ hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          <Select allowClear showSearch optionFilterProp="label" placeholder="Tuyến" style={{ width: 220 }} value={f.streetId} onChange={(v) => set({ streetId: v })} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
          <Select allowClear placeholder="Đang mở" style={{ width: 150 }} value={f.status} onChange={(v) => set({ status: v })} options={options('WarningStatus')} />
          {sel.length > 0 && can('house.update') && (
            <>
              <Button icon={<CheckOutlined />} onClick={() => handle(sel, 'Resolved')}>Đánh dấu đã xử lý ({sel.length})</Button>
              <Button onClick={() => handle(sel, 'Processing')}>Đang xử lý</Button>
              <Button icon={<StopOutlined />} onClick={() => handle(sel, 'Ignored')}>Bỏ qua</Button>
            </>
          )}
        </Space>
        <Table rowKey="id" size="middle" loading={q.isLoading} columns={cols} dataSource={q.data?.items}
          rowSelection={can('house.update') ? { selectedRowKeys: sel, onChange: (k) => setSel(k as string[]) } : undefined}
          pagination={{ current: page, pageSize: 50, total: q.data?.total, showSizeChanger: false, showTotal: (t) => `${fmtNum(t)} cảnh báo`, onChange: (p) => set({ page: String(p) }) }} />
      </Card>
    </>
  )
}
