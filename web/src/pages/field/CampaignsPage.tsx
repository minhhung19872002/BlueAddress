// KS-01 / TC-01 Đợt khảo sát, đợt thi công.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import dayjs from 'dayjs'
import { App, Button, Card, DatePicker, Form, Input, InputNumber, Modal, Progress, Segmented, Select, Table, Tag } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { PlusOutlined } from '@ant-design/icons'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDateOnly, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { CAMPAIGN_STATUS } from './fieldShared'

interface CampaignRow {
  id: string; type: string; name: string; startDate: string; endDate: string; status: string; plannedHouseCount: number
  tasks: number; quota: number; completedTasks: number; houses: number; passed: number
}

export interface CampaignFormValues { name: string; range: [dayjs.Dayjs, dayjs.Dayjs]; status?: string; plannedHouseCount?: number }

export function CampaignForm({ form, edit }: { form: ReturnType<typeof Form.useForm<CampaignFormValues>>[0]; edit?: boolean }) {
  return (
    <Form form={form} layout="vertical">
      <Form.Item name="name" label="Tên đợt" rules={[{ required: true, message: 'Nhập tên đợt' }]}>
        <Input placeholder="VD: Khảo sát khu phố 1–3 quý I/2027" />
      </Form.Item>
      <Form.Item name="range" label="Thời gian" rules={[{ required: true, message: 'Chọn thời gian' }]}>
        <DatePicker.RangePicker format="DD/MM/YYYY" style={{ width: '100%' }} />
      </Form.Item>
      <Form.Item name="plannedHouseCount" label="Số nhà dự kiến">
        <InputNumber min={0} style={{ width: '100%' }} />
      </Form.Item>
      {edit && (
        <Form.Item name="status" label="Trạng thái">
          <Select options={Object.entries(CAMPAIGN_STATUS).map(([value, s]) => ({ value, label: s.label }))} />
        </Form.Item>
      )}
    </Form>
  )
}

export const toCampaignBody = (type: string, v: CampaignFormValues) => ({
  type, name: v.name, startDate: v.range[0].format('YYYY-MM-DD'), endDate: v.range[1].format('YYYY-MM-DD'), status: v.status, plannedHouseCount: v.plannedHouseCount ?? 0,
})

export default function CampaignsPage() {
  const { message } = App.useApp()
  const nav = useNavigate()
  const can = useAuth((s) => s.can)
  const [type, setType] = React.useState<string>(can('survey.campaign.manage') || can('survey.accept') || !can('install.campaign.manage') ? 'Survey' : 'Install')
  const [open, setOpen] = React.useState(false)
  const [busy, setBusy] = React.useState(false)
  const [form] = Form.useForm<CampaignFormValues>()
  const list = useQuery({ queryKey: ['campaigns', type], queryFn: async () => (await api.get<CampaignRow[]>('/campaigns', { params: { type } })).data })
  const canManage = can(type === 'Survey' ? 'survey.campaign.manage' : 'install.campaign.manage')

  const create = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = (await api.post<{ id: string }>('/campaigns', toCampaignBody(type, v))).data
      message.success('Đã tạo đợt. Tiếp theo: vẽ phân vùng và giao nhiệm vụ.')
      nav(`/campaigns/${r.id}`)
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(false)
    }
  }

  const cols: ColumnsType<CampaignRow> = [
    { title: 'Tên đợt', dataIndex: 'name', render: (v, r) => <Link to={`/campaigns/${r.id}`}>{v}</Link> },
    { title: 'Thời gian', key: 't', width: 210, render: (_, r) => `${fmtDateOnly(r.startDate)} – ${fmtDateOnly(r.endDate)}` },
    { title: 'Trạng thái', dataIndex: 'status', width: 140, render: (v: string) => <Tag color={CAMPAIGN_STATUS[v]?.color}>{CAMPAIGN_STATUS[v]?.label ?? v}</Tag> },
    { title: 'Nhiệm vụ', key: 'tasks', width: 110, align: 'right', render: (_, r) => `${r.completedTasks}/${r.tasks}` },
    { title: 'Chỉ tiêu', dataIndex: 'quota', width: 100, align: 'right', render: (v: number) => fmtNum(v) },
    { title: type === 'Survey' ? 'Đã khảo sát' : 'Nhà trong nhiệm vụ', dataIndex: 'houses', width: 130, align: 'right', render: (v: number) => fmtNum(v) },
    {
      title: 'Tiến độ nghiệm thu', key: 'p', width: 200,
      render: (_, r) => {
        const base = Math.max(r.quota || r.plannedHouseCount || r.houses, 1)
        return <Progress size="small" percent={Math.min(100, Math.round((r.houses * 100) / base))} success={{ percent: Math.min(100, Math.round((r.passed * 100) / base)) }} />
      },
    },
  ]

  return (
    <>
      <PageHeader
        title="Đợt khảo sát và thi công"
        sub="Tạo đợt, vẽ phân vùng, gán tuyến, giao nhiệm vụ cho cán bộ hiện trường"
        extra={canManage && <Button type="primary" icon={<PlusOutlined />} onClick={() => { form.resetFields(); setOpen(true) }}>Tạo đợt {type === 'Survey' ? 'khảo sát' : 'thi công'}</Button>}
      />
      <Card>
        <Segmented style={{ marginBottom: 12 }} value={type} onChange={(v) => setType(String(v))} options={[{ value: 'Survey', label: 'Khảo sát' }, { value: 'Install', label: 'Thi công gắn biển' }]} />
        <Table rowKey="id" loading={list.isLoading} columns={cols} dataSource={list.data} pagination={{ pageSize: 20 }} />
      </Card>
      <Modal open={open} title={`Tạo đợt ${type === 'Survey' ? 'khảo sát' : 'thi công gắn biển'}`} okText="Tạo đợt" confirmLoading={busy} onOk={create} onCancel={() => setOpen(false)} destroyOnHidden>
        <CampaignForm form={form} />
      </Modal>
    </>
  )
}
