// PA-01 Danh sách và lập phương án đánh số.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { App, Button, Card, Form, Input, Modal, Select, Space, Table } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { PlusOutlined } from '@ant-design/icons'
import { api, clean, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useStreetsLite } from '../../lib/meta'
import { fmtDateTime, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { PLAN_STATUS, PlanForm, PlanStatusTag, type PlanFormValues } from './planShared'

interface PlanRow { id: string; code: string; name: string; street: string; status: string; method: string; splitOddEven: boolean; scope: string; fromChainageM?: number; toChainageM?: number; items: number; changed: number; createdAt: string; submittedAt?: string; approvedAt?: string; rejectReason?: string }

export default function PlansPage() {
  const { message } = App.useApp()
  const nav = useNavigate()
  const can = useAuth((s) => s.can)
  const streets = useStreetsLite()
  const [f, setF] = React.useState<{ status?: string; streetId?: string; q?: string }>({})
  const [open, setOpen] = React.useState(false)
  const [busy, setBusy] = React.useState(false)
  const [form] = Form.useForm<PlanFormValues>()
  const list = useQuery({ queryKey: ['plans', f], queryFn: async () => (await api.get<PlanRow[]>('/plans', { params: clean(f) })).data })

  const create = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = (await api.post<{ id: string }>('/plans', v)).data
      message.success('Đã lập phương án. Tiếp theo: thêm nhà và sinh số.')
      nav(`/plans/${r.id}`)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }

  const cols: ColumnsType<PlanRow> = [
    { title: 'Mã', dataIndex: 'code', width: 130, render: (v, r) => <Link to={`/plans/${r.id}`}>{v}</Link> },
    { title: 'Tên phương án', dataIndex: 'name' },
    { title: 'Tuyến', dataIndex: 'street', width: 200 },
    { title: 'Phạm vi', key: 'sc', width: 150, render: (_, r) => (r.scope === 'Whole' ? 'Toàn tuyến' : `${fmtNum(r.fromChainageM)}–${fmtNum(r.toChainageM)} m`) },
    { title: 'Phương pháp', key: 'm', width: 170, render: (_, r) => `${r.method === 'Distance' ? 'Theo khoảng cách' : 'Tuần tự'}${r.splitOddEven ? ', tách chẵn/lẻ' : ''}` },
    { title: 'Số nhà', dataIndex: 'items', width: 90, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Đổi số', dataIndex: 'changed', width: 90, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (v: string, r) => <span title={r.rejectReason}><PlanStatusTag status={v} /></span> },
    { title: 'Ngày lập', dataIndex: 'createdAt', width: 140, render: (v: string) => fmtDateTime(v) },
  ]

  return (
    <>
      <PageHeader title="Phương án đánh số" sub="Lập phương án theo tuyến, sinh số tự động, kiểm tra quy tắc, trình duyệt"
        extra={can('plan.manage') && <Button type="primary" icon={<PlusOutlined />} onClick={() => { form.resetFields(); setOpen(true) }}>Lập phương án</Button>} />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Input.Search allowClear placeholder="Mã, tên, tuyến…" style={{ width: 240 }} onSearch={(q) => setF({ ...f, q: q || undefined })} />
          <Select allowClear placeholder="Trạng thái" style={{ width: 150 }} value={f.status} onChange={(v) => setF({ ...f, status: v })} options={Object.entries(PLAN_STATUS).map(([value, s]) => ({ value, label: s.label }))} />
          <Select allowClear showSearch optionFilterProp="label" placeholder="Tuyến" style={{ width: 240 }} value={f.streetId} onChange={(v) => setF({ ...f, streetId: v })} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
        </Space>
        <Table rowKey="id" loading={list.isLoading} columns={cols} dataSource={list.data} pagination={{ pageSize: 20 }} />
      </Card>
      <Modal open={open} title="Lập phương án đánh số" width={760} okText="Lập phương án" confirmLoading={busy} onOk={create} onCancel={() => setOpen(false)} destroyOnHidden>
        <PlanForm form={form} />
      </Modal>
    </>
  )
}
