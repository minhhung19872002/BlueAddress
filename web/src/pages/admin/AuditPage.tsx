import React from 'react'
import { useSearchParams } from 'react-router-dom'
import { Button, Card, DatePicker, Drawer, Input, Select, Space, Table, Tag, Descriptions } from 'antd'
import { FileExcelOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { api, clean, download, type Paged } from '../../api/client'
import { fmtDateTime } from '../../lib/format'
import { DiffView, PageHeader } from '../../components/common'

interface Log {
  id: string
  at: string
  userId?: string
  username?: string
  ip?: string
  userAgent?: string
  entityType: string
  entityId?: string
  action: string
  beforeJson?: string
  afterJson?: string
  summary?: string
}

const ACTIONS: Record<string, { label: string; color: string }> = {
  Create: { label: 'Thêm', color: 'green' },
  Update: { label: 'Sửa', color: 'blue' },
  Delete: { label: 'Xóa', color: 'red' },
  HardDelete: { label: 'Xóa cứng', color: 'magenta' },
  Approve: { label: 'Phê duyệt', color: 'purple' },
  Review: { label: 'Chuyển duyệt', color: 'geekblue' },
  Login: { label: 'Đăng nhập', color: 'cyan' },
  LoginFailed: { label: 'Đăng nhập lỗi', color: 'orange' },
  Lockout: { label: 'Khóa tạm', color: 'volcano' },
  SecurityAlert: { label: 'Cảnh báo an ninh', color: 'red' },
  ViewPii: { label: 'Xem dữ liệu cá nhân', color: 'gold' },
  Export: { label: 'Xuất dữ liệu', color: 'lime' },
}

/** QT-07 Nhật ký hệ thống — lọc theo người dùng, thời gian, đối tượng, hành động, từ khóa; xem diff trước/sau. */
export default function AuditPage() {
  const [sp] = useSearchParams()
  const [f, setF] = React.useState<Record<string, unknown>>({ page: 1, pageSize: 20, entityType: sp.get('entityType') ?? undefined, entityId: sp.get('entityId') ?? undefined })
  const q = useQuery({ queryKey: ['audit', f], queryFn: async () => (await api.get<Paged<Log>>('/audit-logs', { params: clean(f) })).data })
  const types = useQuery({ queryKey: ['audit', 'types'], queryFn: async () => (await api.get<string[]>('/audit-logs/entity-types')).data })
  const users = useQuery({ queryKey: ['users', 'all'], queryFn: async () => (await api.get('/users', { params: { pageSize: 500 } })).data.items })
  const [sel, setSel] = React.useState<Log | null>(null)

  return (
    <>
      <PageHeader
        title="Nhật ký hệ thống"
        sub={f.entityId ? `Đang lọc theo đối tượng ${f.entityType ?? ''} ${f.entityId}` : undefined}
        extra={<Button icon={<FileExcelOutlined />} onClick={() => download('/audit-logs/export', clean(f), 'nhat-ky.xlsx')}>Xuất Excel</Button>}
      />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Select allowClear showSearch optionFilterProp="label" placeholder="Người dùng" style={{ width: 200 }}
            options={(users.data ?? []).map((u: { id: string; fullName: string; username: string }) => ({ value: u.id, label: `${u.fullName} (${u.username})` }))}
            onChange={(v) => setF((x) => ({ ...x, userId: v, page: 1 }))} />
          <DatePicker.RangePicker showTime format="DD/MM/YYYY HH:mm" onChange={(r) => setF((x) => ({ ...x, from: r?.[0]?.toISOString(), to: r?.[1]?.toISOString(), page: 1 }))} />
          <Select allowClear placeholder="Loại đối tượng" style={{ width: 180 }} value={f.entityType as string} options={(types.data ?? []).map((t) => ({ value: t, label: t }))} onChange={(v) => setF((x) => ({ ...x, entityType: v, page: 1 }))} />
          <Select allowClear placeholder="Hành động" style={{ width: 170 }} options={Object.entries(ACTIONS).map(([value, a]) => ({ value, label: a.label }))} onChange={(v) => setF((x) => ({ ...x, action: v, page: 1 }))} />
          <Input.Search allowClear placeholder="Từ khóa / mã đối tượng" style={{ width: 230 }} onSearch={(v) => setF((x) => ({ ...x, q: v, page: 1 }))} />
          {!!f.entityId && <Button onClick={() => setF((x) => ({ ...x, entityId: undefined, entityType: undefined }))}>Bỏ lọc đối tượng</Button>}
        </Space>
        <Table<Log>
          rowKey="id"
          size="small"
          loading={q.isLoading}
          dataSource={q.data?.items}
          scroll={{ x: 900 }}
          onRow={(r) => ({ onClick: () => setSel(r), style: { cursor: 'pointer' } })}
          onChange={(p) => setF((x) => ({ ...x, page: p.current, pageSize: p.pageSize }))}
          pagination={{ current: q.data?.page, pageSize: q.data?.pageSize, total: q.data?.total, showSizeChanger: true, showTotal: (t) => `${t} bản ghi` }}
          columns={[
            { title: 'Thời điểm', dataIndex: 'at', render: fmtDateTime, width: 150 },
            { title: 'Người dùng', dataIndex: 'username', width: 120 },
            { title: 'Hành động', dataIndex: 'action', width: 140, render: (v) => <Tag color={ACTIONS[v]?.color}>{ACTIONS[v]?.label ?? v}</Tag> },
            { title: 'Đối tượng', dataIndex: 'entityType', width: 140 },
            { title: 'Nội dung', render: (_, r) => r.summary ?? summarize(r), ellipsis: true },
            { title: 'IP', dataIndex: 'ip', width: 120 },
          ]}
        />
      </Card>
      <Drawer open={!!sel} onClose={() => setSel(null)} width={720} title="Chi tiết nhật ký">
        {sel && (
          <>
            <Descriptions size="small" column={1} bordered style={{ marginBottom: 16 }}>
              <Descriptions.Item label="Thời điểm">{fmtDateTime(sel.at)}</Descriptions.Item>
              <Descriptions.Item label="Người thực hiện">{sel.username}</Descriptions.Item>
              <Descriptions.Item label="Hành động">{ACTIONS[sel.action]?.label ?? sel.action}</Descriptions.Item>
              <Descriptions.Item label="Đối tượng">{sel.entityType} — {sel.entityId}</Descriptions.Item>
              <Descriptions.Item label="IP / Thiết bị">{sel.ip} — {sel.userAgent}</Descriptions.Item>
              {sel.summary && <Descriptions.Item label="Ghi chú">{sel.summary}</Descriptions.Item>}
            </Descriptions>
            <DiffView before={sel.beforeJson} after={sel.afterJson} />
          </>
        )}
      </Drawer>
    </>
  )
}

function summarize(r: Log) {
  try {
    const a = r.afterJson ? Object.keys(JSON.parse(r.afterJson)) : r.beforeJson ? Object.keys(JSON.parse(r.beforeJson)) : []
    return a.slice(0, 6).join(', ')
  } catch {
    return ''
  }
}
