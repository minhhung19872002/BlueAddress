// Phản ánh, đề nghị của người dân từ cổng công khai (chấm điểm III.15): xử lý, trả lời (gửi qua kênh SMS/email + hiện trên trang tra cứu),
// chuyển đề nghị cấp số thành hồ sơ hành chính.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { App, Badge, Button, Card, Descriptions, Drawer, Form, Input, Segmented, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { FileAddOutlined } from '@ant-design/icons'
import { api, clean, errMsg } from '../../api/client'
import { AuthImage } from '../../components/AuthImage'
import { PageHeader } from '../../components/common'
import { fmtDateTime } from '../../lib/format'
import { useEnums } from '../../lib/meta'
import { useAuth } from '../../stores/auth'
import { CreateDossierModal } from './DossiersPage'
import { HousePicker } from './dossierShared'

interface Row { id: string; trackingCode: string; type: string; status: string; content: string; addressText?: string; createdAt: string; respondedAt?: string; hasPhoto: boolean; houseId?: string; houseNumber?: string; houseStreet?: string }
interface Detail extends Row {
  response?: string; contactEmail?: string; contactPhone?: string; lng?: number; lat?: number; handledBy?: string
  house?: { id: string; houseCode: string; currentNumber?: string; street?: string; newAddress?: string }
  dossier?: { id: string; dossierNo: string }
}
const STATUS_COLOR: Record<string, string> = { New: 'red', Processing: 'blue', Resolved: 'green', Rejected: 'default' }

function FeedbackDrawer({ id, onClose }: { id: string | null; onClose: (changed?: boolean) => void }) {
  const { message } = App.useApp()
  const enums = useEnums()
  const can = useAuth((s) => s.can)
  const q = useQuery({ queryKey: ['feedback', id], queryFn: async () => (await api.get<Detail>(`/feedback/${id}`)).data, enabled: !!id })
  const d = q.data
  const [form] = Form.useForm()
  const [busy, setBusy] = React.useState(false)
  const [toDossier, setToDossier] = React.useState(false)
  React.useEffect(() => { if (d) form.setFieldsValue({ status: d.status === 'New' ? 'Processing' : d.status, response: d.response, houseId: d.house?.id }) }, [d, form])
  const save = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      await api.post(`/feedback/${id}/handle`, v)
      message.success(v.status === 'Resolved' || v.status === 'Rejected' ? 'Đã trả lời người dân' : 'Đã cập nhật')
      onClose(true)
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(false)
    }
  }
  return (
    <Drawer open={!!id} width={620} onClose={() => onClose()} title={d ? <span>Phản ánh {d.trackingCode} <Tag color={STATUS_COLOR[d.status]}>{enums.label('FeedbackStatus', d.status)}</Tag></span> : 'Phản ánh'}
      extra={d && d.type === 'NumberRequest' && !d.dossier && can('dossier.receive') && <Button icon={<FileAddOutlined />} onClick={() => setToDossier(true)}>Lập hồ sơ hành chính</Button>}>
      {d && (
        <>
          <Descriptions size="small" column={1} bordered items={[
            { key: 't', label: 'Loại', children: enums.label('FeedbackType', d.type) },
            { key: 'c', label: 'Nội dung', children: <div style={{ whiteSpace: 'pre-wrap' }}>{d.content}</div> },
            { key: 'a', label: 'Địa chỉ người dân ghi', children: d.addressText ?? '—' },
            { key: 'h', label: 'Nhà (quét QR)', children: d.house ? <Link to={`/houses/${d.house.id}`}>{d.house.newAddress ?? `${d.house.currentNumber ?? ''} ${d.house.street ?? ''}`} · {d.house.houseCode}</Link> : '—' },
            { key: 'l', label: 'Vị trí gửi kèm', children: d.lat != null ? <a href={`https://www.google.com/maps?q=${d.lat},${d.lng}`} target="_blank" rel="noreferrer">{d.lat.toFixed(6)}, {d.lng!.toFixed(6)} ↗</a> : '—' },
            { key: 'p', label: 'Liên hệ', children: [d.contactPhone, d.contactEmail].filter(Boolean).join(' · ') || 'Không để lại' },
            { key: 'at', label: 'Gửi lúc', children: fmtDateTime(d.createdAt) },
            ...(d.dossier ? [{ key: 'ds', label: 'Hồ sơ hành chính', children: <Link to={`/dossiers/${d.dossier.id}`}>{d.dossier.dossierNo}</Link> }] : []),
            ...(d.handledBy ? [{ key: 'hb', label: 'Người xử lý', children: `${d.handledBy}${d.respondedAt ? ` · trả lời ${fmtDateTime(d.respondedAt)}` : ''}` }] : []),
          ]} />
          {d.hasPhoto && <div style={{ marginTop: 12 }}><AuthImage src={`/api/v1/feedback/${d.id}/photo`} width={260} /></div>}
          <Card size="small" title="Xử lý" style={{ marginTop: 12 }}>
            <Form form={form} layout="vertical">
              <Form.Item name="status" label="Trạng thái" rules={[{ required: true }]}><Select options={enums.options('FeedbackStatus')} /></Form.Item>
              <Form.Item name="houseId" label="Gắn với hồ sơ nhà"><HousePicker /></Form.Item>
              <Form.Item name="response" label="Trả lời người dân (hiện trên trang tra cứu, gửi SMS/email nếu có)"
                rules={[({ getFieldValue }) => ({ validator: (_, v) => (['Resolved', 'Rejected'].includes(getFieldValue('status')) && !v?.trim() ? Promise.reject(new Error('Nhập nội dung trả lời')) : Promise.resolve()) })]}>
                <Input.TextArea rows={3} maxLength={1000} showCount />
              </Form.Item>
              <Button type="primary" loading={busy} onClick={save}>Lưu</Button>
            </Form>
          </Card>
          <CreateDossierModal open={toDossier} initial={{ channel: 'Portal', requestType: 'NewNumber', content: `${d.content}\n(Đề nghị từ cổng tra cứu, mã ${d.trackingCode})`, houseId: d.house?.id, applicantAddress: d.addressText, feedbackId: d.id }}
            onClose={(nid) => { setToDossier(false); if (nid) { q.refetch(); onClose(true) } }} />
        </>
      )}
    </Drawer>
  )
}

export default function FeedbackPage() {
  const enums = useEnums()
  const nav = useNavigate()
  const { id } = useParams()
  const [f, setF] = React.useState({ status: 'New' as string | undefined, type: undefined as string | undefined, search: undefined as string | undefined, page: 1, pageSize: 20 })
  const q = useQuery({ queryKey: ['feedback', 'list', f], queryFn: async () => (await api.get<{ items: Row[]; total: number; counts: Record<string, number> }>('/feedback', { params: clean({ ...f, status: f.status === 'all' ? undefined : f.status }) })).data })
  const c = q.data?.counts ?? {}
  const cols: ColumnsType<Row> = [
    { title: 'Mã', dataIndex: 'trackingCode', width: 120, render: (v, r) => <a onClick={() => nav(`/feedback/${r.id}`)}><b>{v}</b></a> },
    { title: 'Loại', dataIndex: 'type', width: 150, render: (v) => enums.label('FeedbackType', v) },
    { title: 'Nội dung', dataIndex: 'content', ellipsis: true },
    { title: 'Địa chỉ / nhà', key: 'addr', width: 220, ellipsis: true, render: (_, r) => (r.houseId ? `Số ${r.houseNumber ?? '?'} ${r.houseStreet ?? ''}` : r.addressText) },
    { title: 'Ảnh', dataIndex: 'hasPhoto', width: 60, render: (v) => (v ? '✓' : '') },
    { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (v) => <Tag color={STATUS_COLOR[v]}>{enums.label('FeedbackStatus', v)}</Tag> },
    { title: 'Gửi lúc', dataIndex: 'createdAt', width: 140, render: fmtDateTime },
  ]
  return (
    <>
      <PageHeader title="Phản ánh, đề nghị của người dân" sub="Tiếp nhận từ cổng tra cứu công khai (quét QR, tìm địa chỉ); người dân tra cứu kết quả bằng mã PA…" />
      <Card size="small" style={{ marginBottom: 12 }}>
        <Space wrap>
          <Segmented value={f.status ?? 'all'} onChange={(v) => setF({ ...f, status: String(v), page: 1 })} options={[
            { value: 'New', label: <span>Mới <Badge count={c.New} /></span> },
            { value: 'Processing', label: `Đang xử lý (${c.Processing ?? 0})` },
            { value: 'Resolved', label: `Đã xử lý (${c.Resolved ?? 0})` },
            { value: 'Rejected', label: `Không chấp nhận (${c.Rejected ?? 0})` },
            { value: 'all', label: 'Tất cả' },
          ]} />
          <Select allowClear placeholder="Loại" style={{ width: 180 }} value={f.type} onChange={(v) => setF({ ...f, type: v, page: 1 })} options={enums.options('FeedbackType')} />
          <Input.Search allowClear placeholder="Nội dung, mã, địa chỉ" style={{ width: 240 }} onSearch={(v) => setF({ ...f, search: v || undefined, page: 1 })} />
        </Space>
      </Card>
      <Table rowKey="id" size="middle" loading={q.isLoading} columns={cols} dataSource={q.data?.items} onRow={(r) => ({ onClick: () => nav(`/feedback/${r.id}`), style: { cursor: 'pointer' } })}
        pagination={{ current: f.page, pageSize: f.pageSize, total: q.data?.total, onChange: (page, pageSize) => setF({ ...f, page, pageSize }) }} />
      <Typography.Text type="secondary" style={{ fontSize: 12 }}>Số điện thoại người dân luôn được che; chỉ dùng để gửi kết quả qua kênh thông báo.</Typography.Text>
      <FeedbackDrawer id={id ?? null} onClose={(changed) => { nav('/feedback'); if (changed) q.refetch() }} />
    </>
  )
}
