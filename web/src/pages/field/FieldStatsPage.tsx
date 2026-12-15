// KS-05 lịch sử và thống kê khảo sát (và tiến độ gắn biển TC): biểu đồ theo ngày + trung bình động 7 ngày, so sánh kế hoạch, xuất Excel 3 mẫu.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { useSearchParams } from 'react-router-dom'
import dayjs from 'dayjs'
import { Bar, CartesianGrid, ComposedChart, Legend, Line, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Button, Card, Col, DatePicker, Dropdown, Row, Segmented, Select, Space, Statistic, Table, theme } from 'antd'
import { DownloadOutlined } from '@ant-design/icons'
import { api, clean, download } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtNum } from '../../lib/format'
import { useHamlets } from '../../lib/meta'
import { useAuth } from '../../stores/auth'

interface DayPoint { date: string; actual: number; planned: number; ma7: number }
interface GroupRow { id?: string; name: string; actual: number; planned: number; passed: number; resurvey: number }
interface Stats { days: DayPoint[]; byHamlet: GroupRow[]; byUser: GroupRow[]; total: number; planned: number; passed: number; resurvey: number; from: string; to: string }

export default function FieldStatsPage() {
  const [sp] = useSearchParams()
  const can = useAuth((s) => s.can)
  const { token } = theme.useToken()
  const hamlets = useHamlets()
  const personalOnly = !can('report.view') && !can('survey.accept') && !can('install.accept') && !can('survey.campaign.manage') && !can('install.campaign.manage')
  const [f, setF] = React.useState({
    type: sp.get('type') ?? 'Survey',
    campaignId: sp.get('campaignId') ?? undefined as string | undefined,
    hamletId: undefined as string | undefined,
    userId: undefined as string | undefined,
    mine: personalOnly,
    from: dayjs().subtract(29, 'day'),
    to: dayjs(),
  })
  const params = clean({ type: f.type, campaignId: f.campaignId, hamletId: f.hamletId, userId: f.userId, mine: f.mine || undefined, from: f.from.format('YYYY-MM-DD'), to: f.to.format('YYYY-MM-DD') })
  const q = useQuery({ queryKey: ['field-stats', params], queryFn: async () => (await api.get<Stats>('/field-stats', { params })).data })
  const campaigns = useQuery({ queryKey: ['campaigns', f.type], queryFn: async () => (await api.get<{ id: string; name: string }[]>('/campaigns', { params: { type: f.type } })).data, enabled: !personalOnly })
  const people = useQuery({ queryKey: ['assignees', f.type], queryFn: async () => (await api.get<{ id: string; fullName: string }[]>('/campaigns/assignees', { params: { type: f.type } })).data, enabled: can('survey.task.assign') || can('install.campaign.manage') })
  const s = q.data
  const unit = f.type === 'Survey' ? 'Số nhà khảo sát' : 'Số biển đã gắn'
  const pct = s && s.planned > 0 ? Math.round((s.total * 1000) / s.planned) / 10 : null

  const groupCols = (first: string) => [
    { title: first, dataIndex: 'name' },
    { title: unit, dataIndex: 'actual', width: 140, align: 'right' as const, render: (v: number) => fmtNum(v) },
    { title: 'Kế hoạch', dataIndex: 'planned', width: 110, align: 'right' as const, render: (v: number) => (v ? fmtNum(v) : '') },
    { title: 'Đạt kế hoạch', key: 'r', width: 120, align: 'right' as const, render: (_: unknown, r: GroupRow) => (r.planned ? `${fmtNum((r.actual * 100) / r.planned, 1)}%` : '') },
    { title: 'Nghiệm thu đạt', dataIndex: 'passed', width: 130, align: 'right' as const, render: (v: number) => fmtNum(v) },
    { title: 'Làm lại', dataIndex: 'resurvey', width: 90, align: 'right' as const, render: (v: number) => fmtNum(v) },
  ]

  return (
    <>
      <PageHeader
        title={f.type === 'Survey' ? 'Thống kê khảo sát' : 'Thống kê tiến độ gắn biển'}
        sub="Số lượng theo ngày, trung bình động 7 ngày, so sánh kế hoạch với thực hiện"
        extra={
          <Dropdown menu={{
            items: [
              { key: 'summary', label: 'Mẫu 1: Tổng hợp theo ngày' },
              { key: 'hamlet', label: 'Mẫu 2: Theo ấp / khu phố' },
              { key: 'detail', label: 'Mẫu 3: Chi tiết từng hộ' },
            ],
            onClick: ({ key }) => download('/field-stats/export.xlsx', { ...params, template: key }, 'thong-ke.xlsx'),
          }}>
            <Button icon={<DownloadOutlined />}>Xuất Excel</Button>
          </Dropdown>
        }
      />
      <Card>
        <Space wrap style={{ marginBottom: 16 }}>
          <Segmented value={f.type} onChange={(v) => setF({ ...f, type: String(v), campaignId: undefined, userId: undefined })} options={[{ value: 'Survey', label: 'Khảo sát' }, { value: 'Install', label: 'Gắn biển' }]} />
          {!personalOnly && <Segmented value={f.mine ? 'me' : 'all'} onChange={(v) => setF({ ...f, mine: v === 'me' })} options={[{ value: 'all', label: 'Toàn hệ thống' }, { value: 'me', label: 'Cá nhân' }]} />}
          <DatePicker.RangePicker format="DD/MM/YYYY" allowClear={false} value={[f.from, f.to]} onChange={(v) => v && setF({ ...f, from: v[0]!, to: v[1]! })}
            presets={[{ label: '7 ngày', value: [dayjs().subtract(6, 'day'), dayjs()] }, { label: '30 ngày', value: [dayjs().subtract(29, 'day'), dayjs()] }, { label: '90 ngày', value: [dayjs().subtract(89, 'day'), dayjs()] }]} />
          {!personalOnly && <Select allowClear placeholder="Đợt" style={{ width: 240 }} value={f.campaignId} onChange={(v) => setF({ ...f, campaignId: v })} options={(campaigns.data ?? []).map((c) => ({ value: c.id, label: c.name }))} />}
          <Select allowClear placeholder="Ấp / khu phố" style={{ width: 170 }} value={f.hamletId} onChange={(v) => setF({ ...f, hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          {!f.mine && people.data && <Select allowClear showSearch optionFilterProp="label" placeholder="Cán bộ" style={{ width: 200 }} value={f.userId} onChange={(v) => setF({ ...f, userId: v })} options={people.data.map((u) => ({ value: u.id, label: u.fullName }))} />}
        </Space>
        <Row gutter={16} style={{ marginBottom: 16 }}>
          <Col xs={12} md={6}><Statistic title={unit} value={s?.total ?? 0} loading={q.isLoading} /></Col>
          <Col xs={12} md={6}><Statistic title="Kế hoạch" value={s?.planned ?? 0} suffix={pct != null ? <span style={{ fontSize: 14 }}>({pct}% đạt)</span> : undefined} loading={q.isLoading} /></Col>
          <Col xs={12} md={6}><Statistic title="Nghiệm thu đạt" value={s?.passed ?? 0} valueStyle={{ color: token.colorSuccess }} loading={q.isLoading} /></Col>
          <Col xs={12} md={6}><Statistic title="Cần làm lại" value={s?.resurvey ?? 0} valueStyle={{ color: token.colorError }} loading={q.isLoading} /></Col>
        </Row>
        <div style={{ width: '100%', height: 340 }}>
          <ResponsiveContainer>
            <ComposedChart data={(s?.days ?? []).map((d) => ({ ...d, label: dayjs(d.date).format('DD/MM') }))} margin={{ top: 8, right: 16, bottom: 0, left: 0 }}>
              <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
              <XAxis dataKey="label" tick={{ fill: token.colorTextSecondary, fontSize: 12 }} />
              <YAxis allowDecimals={false} tick={{ fill: token.colorTextSecondary, fontSize: 12 }} />
              <Tooltip contentStyle={{ background: token.colorBgElevated, border: `1px solid ${token.colorBorder}` }} formatter={(v) => fmtNum(Number(v), 1)} />
              <Legend />
              <Bar dataKey="actual" name={unit} fill={token.colorPrimary} radius={[3, 3, 0, 0]} />
              <Line type="monotone" dataKey="ma7" name="Trung bình động 7 ngày" stroke="#fa8c16" strokeWidth={2.5} dot={false} />
              <Line type="stepAfter" dataKey="planned" name="Kế hoạch" stroke={token.colorSuccess} strokeDasharray="6 4" strokeWidth={2} dot={false} />
            </ComposedChart>
          </ResponsiveContainer>
        </div>
      </Card>
      <Row gutter={16} style={{ marginTop: 16 }}>
        <Col xs={24} xl={12}>
          <Card title="Theo ấp / khu phố" size="small">
            <Table rowKey={(r) => r.id ?? r.name} size="small" pagination={false} loading={q.isLoading} dataSource={s?.byHamlet} columns={groupCols('Ấp / khu phố')} />
          </Card>
        </Col>
        <Col xs={24} xl={12}>
          <Card title="Theo cán bộ" size="small">
            <Table rowKey={(r) => r.id ?? r.name} size="small" pagination={false} loading={q.isLoading} dataSource={s?.byUser} columns={groupCols('Cán bộ')} />
          </Card>
        </Col>
      </Row>
    </>
  )
}
