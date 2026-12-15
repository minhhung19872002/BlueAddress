// KS-03 theo dõi nhiệm vụ; /acceptance = nhiệm vụ chờ nghiệm thu (KS-04).
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useLocation } from 'react-router-dom'
import { Card, Checkbox, Segmented, Select, Space, Table } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { api, clean } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDateOnly, fmtDateTime } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { TASK_STATUS, TaskProgress, TaskStatusTag, typeLabel, type TaskRow } from './fieldShared'

export default function TasksPage() {
  const acceptance = useLocation().pathname.startsWith('/acceptance')
  const can = useAuth((s) => s.can)
  const fieldOnly = !can('survey.accept') && !can('install.accept') && !can('survey.task.assign') && !can('install.campaign.manage')
  const [type, setType] = React.useState<string>('')
  const [status, setStatus] = React.useState<string | undefined>(acceptance ? 'Submitted' : undefined)
  const [mine, setMine] = React.useState(fieldOnly)
  React.useEffect(() => setStatus(acceptance ? 'Submitted' : undefined), [acceptance])
  const q = useQuery({
    queryKey: ['tasks', type, status, mine],
    queryFn: async () => (await api.get<TaskRow[]>('/tasks', { params: clean({ type: type || undefined, status, mine: mine || undefined }) })).data,
  })

  const cols: ColumnsType<TaskRow> = [
    { title: 'Đợt', dataIndex: 'campaign', render: (v, r) => <Link to={`/tasks/${r.id}`}>{v}</Link> },
    { title: 'Loại', dataIndex: 'type', width: 140, render: (v: string) => typeLabel(v) },
    { title: 'Phân vùng', dataIndex: 'zone', width: 140 },
    { title: 'Cán bộ', dataIndex: 'assignee', width: 170 },
    { title: 'Hạn', dataIndex: 'dueDate', width: 110, render: (v?: string) => fmtDateOnly(v) },
    { title: 'Trạng thái', dataIndex: 'status', width: 190, render: (v: string, r) => <TaskStatusTag status={v} overdue={r.overdue} /> },
    { title: 'Tiến độ', key: 'p', width: 190, render: (_, r) => <TaskProgress t={r} /> },
    { title: acceptance ? 'Gửi lúc' : 'Chờ nghiệm thu', key: 'x', width: 140, render: (_, r) => (acceptance ? fmtDateTime(r.submittedAt) : r.pending) },
  ]

  return (
    <>
      <PageHeader title={acceptance ? 'Nghiệm thu' : 'Nhiệm vụ hiện trường'} sub={acceptance ? 'Nhiệm vụ cán bộ đã gửi kết quả, chờ nghiệm thu từng nhà' : 'Theo dõi trạng thái, tiến độ và dòng thời gian từng nhiệm vụ'} />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Segmented value={type} onChange={(v) => setType(String(v))} options={[{ value: '', label: 'Tất cả' }, { value: 'Survey', label: 'Khảo sát' }, { value: 'Install', label: 'Thi công' }]} />
          <Select allowClear placeholder="Trạng thái" style={{ width: 170 }} value={status} onChange={setStatus}
            options={Object.entries(TASK_STATUS).map(([value, s]) => ({ value, label: s.label }))} />
          {!fieldOnly && <Checkbox checked={mine} onChange={(e) => setMine(e.target.checked)}>Chỉ nhiệm vụ của tôi</Checkbox>}
        </Space>
        <Table rowKey="id" loading={q.isLoading} columns={cols} dataSource={q.data} pagination={{ pageSize: 20 }} />
      </Card>
    </>
  )
}
