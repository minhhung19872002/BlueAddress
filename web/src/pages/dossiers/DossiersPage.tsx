// HC-01 tiếp nhận hồ sơ, danh sách có cảnh báo sắp đến hạn / trễ hạn (tiêu chí 21).
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { App, Badge, Button, Card, Form, Input, Modal, Segmented, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { PlusOutlined, PrinterOutlined } from '@ant-design/icons'
import { api, clean, download, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDate, fmtDateTime } from '../../lib/format'
import { useEnums } from '../../lib/meta'
import { useAuth } from '../../stores/auth'
import { DueTag, HousePicker, STATUS_COLORS, useHandlers } from './dossierShared'

interface Row {
  id: string; dossierNo: string; requestType: string; channel: string; applicantName: string; currentStep: string; status: string; receivedAt: string; dueDate: string; completedAt?: string
  trackingCode: string; houseId?: string; houseNumber?: string; houseCode?: string; assignee?: string; stepDueAt?: string; dueState: string; signed: boolean
}
interface ListRes { items: Row[]; total: number; counts?: { processing: number; overdue: number; completed: number; rejected: number; mine: number } }

export function CreateDossierModal({ open, onClose, initial }: { open: boolean; onClose: (id?: string) => void; initial?: Record<string, unknown> }) {
  const { message } = App.useApp()
  const { options } = useEnums()
  const [form] = Form.useForm()
  const [busy, setBusy] = React.useState(false)
  const assigners = useHandlers('dossier.assign', open)
  React.useEffect(() => { if (open) form.setFieldsValue({ requestType: 'NewNumber', channel: 'Direct', ...initial }) }, [open, initial, form])
  const submit = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = (await api.post<{ id: string; dossierNo: string; trackingCode: string }>('/dossiers', v)).data
      message.success(`Đã tiếp nhận hồ sơ ${r.dossierNo} – mã tra cứu ${r.trackingCode}`)
      form.resetFields()
      onClose(r.id)
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(false)
    }
  }
  return (
    <Modal open={open} title="Tiếp nhận hồ sơ hành chính" onCancel={() => onClose()} onOk={submit} okText="Tiếp nhận" confirmLoading={busy} width={720} destroyOnHidden>
      <Form form={form} layout="vertical">
        <Space.Compact block style={{ gap: 12 }}>
          <Form.Item name="requestType" label="Loại thủ tục" rules={[{ required: true }]} style={{ flex: 1 }}><Select options={options('DossierRequestType')} /></Form.Item>
          <Form.Item name="channel" label="Kênh tiếp nhận" rules={[{ required: true }]} style={{ flex: 1 }}><Select options={options('DossierChannel')} /></Form.Item>
        </Space.Compact>
        <Form.Item name="applicantName" label="Họ tên người nộp" rules={[{ required: true, message: 'Nhập họ tên người nộp' }]}><Input maxLength={150} /></Form.Item>
        <Space.Compact block style={{ gap: 12 }}>
          <Form.Item name="applicantIdNumber" label="Số CCCD" style={{ flex: 1 }} rules={[{ pattern: /^\d{9,12}$/, message: 'CCCD gồm 9–12 chữ số' }]}><Input maxLength={12} /></Form.Item>
          <Form.Item name="applicantPhone" label="Số điện thoại" style={{ flex: 1 }} rules={[{ pattern: /^[\d\s.]{9,14}$/, message: 'Số điện thoại không hợp lệ' }]}><Input maxLength={14} /></Form.Item>
        </Space.Compact>
        <Form.Item name="applicantAddress" label="Địa chỉ liên hệ"><Input maxLength={300} /></Form.Item>
        <Form.Item name="content" label="Nội dung đề nghị"><Input.TextArea rows={3} maxLength={2000} showCount /></Form.Item>
        <Form.Item name="houseId" label="Hồ sơ số nhà liên quan (HC-03, có thể bổ sung sau)"><HousePicker /></Form.Item>
        <Form.Item name="assigneeId" label="Người phân công (để trống: gửi tất cả người có quyền phân công)">
          <Select allowClear options={(assigners.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />
        </Form.Item>
        <Form.Item name="feedbackId" hidden><Input /></Form.Item>
      </Form>
    </Modal>
  )
}

export default function DossiersPage() {
  const nav = useNavigate()
  const enums = useEnums()
  const can = useAuth((s) => s.can)
  const [sp, setSp] = useSearchParams()
  const [f, setF] = React.useState({
    search: sp.get('q') ?? undefined as string | undefined, status: sp.get('status') ?? 'Processing', step: undefined as string | undefined, requestType: undefined as string | undefined,
    due: sp.get('due') ?? undefined as string | undefined, mine: sp.get('mine') === '1', page: 1, pageSize: 20,
  })
  const q = useQuery({ queryKey: ['dossiers', f], queryFn: async () => (await api.get<ListRes>('/dossiers', { params: clean({ ...f, status: f.status === 'all' ? undefined : f.status, mine: f.mine || undefined }) })).data })
  const [creating, setCreating] = React.useState(sp.get('new') === '1')
  const c = q.data?.counts

  const cols: ColumnsType<Row> = [
    { title: 'Số hồ sơ', dataIndex: 'dossierNo', width: 150, fixed: 'left', render: (v, r) => <Link to={`/dossiers/${r.id}`}><b>{v}</b></Link> },
    { title: 'Loại thủ tục', dataIndex: 'requestType', width: 150, render: (v) => enums.label('DossierRequestType', v) },
    { title: 'Người nộp', dataIndex: 'applicantName', width: 170, ellipsis: true },
    { title: 'Nhà', key: 'house', width: 150, render: (_, r) => (r.houseId ? <Link to={`/houses/${r.houseId}`}>{r.houseNumber ? `Số ${r.houseNumber}` : r.houseCode}</Link> : <Typography.Text type="secondary">Chưa liên kết</Typography.Text>) },
    { title: 'Bước hiện tại', dataIndex: 'currentStep', width: 130, render: (v, r) => (r.status === 'Processing' ? <Tag color="blue">{enums.label('DossierStep', v)}</Tag> : <Tag color={STATUS_COLORS[r.status]}>{enums.label('DossierStatus', r.status)}</Tag>) },
    { title: 'Người xử lý', dataIndex: 'assignee', width: 150, ellipsis: true },
    { title: 'Tiếp nhận', dataIndex: 'receivedAt', width: 140, render: fmtDateTime },
    { title: 'Hẹn trả', dataIndex: 'dueDate', width: 110, render: fmtDate },
    { title: 'Hạn bước', dataIndex: 'stepDueAt', width: 140, render: (v, r) => (r.status === 'Processing' ? fmtDateTime(v) : '') },
    { title: 'Thời hạn', dataIndex: 'dueState', width: 130, render: (v) => <DueTag state={v} /> },
    { title: 'Kênh', dataIndex: 'channel', width: 120, render: (v) => enums.label('DossierChannel', v) },
    { title: 'Mã tra cứu', dataIndex: 'trackingCode', width: 110 },
    {
      title: '', key: 'act', width: 60, fixed: 'right',
      render: (_, r) => <Button size="small" type="text" title="In phiếu tiếp nhận" icon={<PrinterOutlined />} onClick={() => download(`/dossiers/${r.id}/receipt.pdf`, undefined, `phieu-tiep-nhan-${r.dossierNo}.pdf`)} />,
    },
  ]

  return (
    <>
      <PageHeader
        title="Hồ sơ hành chính"
        sub="Tiếp nhận, xử lý theo 8 bước, cấp giấy chứng nhận số nhà; hồ sơ sắp đến hạn tô cam, trễ hạn tô đỏ"
        extra={can('dossier.receive') && <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>Tiếp nhận hồ sơ</Button>}
      />
      <Card size="small" style={{ marginBottom: 12 }}>
        <Space wrap>
          <Segmented
            value={f.due === 'overdue' ? 'overdue' : f.mine ? 'mine' : f.status}
            onChange={(v) => setF({ ...f, page: 1, due: v === 'overdue' ? 'overdue' : undefined, mine: v === 'mine', status: v === 'overdue' || v === 'mine' ? 'Processing' : String(v) })}
            options={[
              { value: 'Processing', label: <span>Đang xử lý <Badge count={c?.processing} color="blue" overflowCount={9999} /></span> },
              { value: 'mine', label: <span>Của tôi <Badge count={c?.mine} color="geekblue" /></span> },
              { value: 'overdue', label: <span>Trễ hạn <Badge count={c?.overdue} /></span> },
              { value: 'Completed', label: `Hoàn thành (${c?.completed ?? 0})` },
              { value: 'Rejected', label: `Từ chối (${c?.rejected ?? 0})` },
              { value: 'all', label: 'Tất cả' },
            ]}
          />
          <Input.Search allowClear placeholder="Số hồ sơ, người nộp, mã tra cứu" style={{ width: 260 }} defaultValue={f.search} onSearch={(v) => { setF({ ...f, search: v || undefined, page: 1 }); setSp(v ? { q: v } : {}) }} />
          <Select allowClear placeholder="Loại thủ tục" style={{ width: 180 }} value={f.requestType} onChange={(v) => setF({ ...f, requestType: v, page: 1 })} options={enums.options('DossierRequestType')} />
          <Select allowClear placeholder="Bước" style={{ width: 150 }} value={f.step} onChange={(v) => setF({ ...f, step: v, page: 1 })} options={enums.options('DossierStep')} />
          <Select allowClear placeholder="Thời hạn" style={{ width: 150 }} value={f.due} onChange={(v) => setF({ ...f, due: v, page: 1 })} options={[{ value: 'overdue', label: 'Trễ hạn' }, { value: 'soon', label: 'Sắp đến hạn' }]} />
        </Space>
      </Card>
      <Table
        rowKey="id" size="middle" loading={q.isLoading} columns={cols} dataSource={q.data?.items} scroll={{ x: 1700 }}
        rowClassName={(r) => (r.status === 'Processing' ? `ba-due-${r.dueState}` : '')}
        onRow={(r) => ({ onDoubleClick: () => nav(`/dossiers/${r.id}`) })}
        pagination={{ current: f.page, pageSize: f.pageSize, total: q.data?.total, showSizeChanger: true, showTotal: (t) => `${t} hồ sơ`, onChange: (page, pageSize) => setF({ ...f, page, pageSize }) }}
      />
      <CreateDossierModal open={creating} onClose={(id) => { setCreating(false); if (id) nav(`/dossiers/${id}`); else q.refetch() }} />
    </>
  )
}
