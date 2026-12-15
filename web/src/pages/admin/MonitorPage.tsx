import { Alert, Badge, Card, Col, Descriptions, Row, Segmented, Space, Statistic, Table, Tag, Tooltip, Typography, theme } from 'antd'
import { ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import React from 'react'
import { Bar, BarChart, CartesianGrid, Legend, Line, ComposedChart, ResponsiveContainer, Tooltip as RTooltip, XAxis, YAxis } from 'recharts'
import { api } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDateOnly, fmtDateTime, fmtNum } from '../../lib/format'

type HealthStatus = 'Healthy' | 'Degraded' | 'Unhealthy'
interface Check { key: string; name: string; status: HealthStatus; description?: string; durationMs: number; data: Record<string, unknown> }
interface Status {
  overall: HealthStatus
  checkedAt: string
  api: { version: string; environment: string; startedAt: string; uptimeSeconds: number; memoryMb: number; dotnet: string }
  checks: Check[]
  database: { dbSizeBytes: number; houses: number; users: number; auditLogs: number; postgresVersion?: string }
}
interface Telemetry {
  daily: { date: string; errors: number; mapLoads: number; mapAvgMs?: number; mapP95Ms?: number; tileFails: number }[]
  recent: { at: string; message?: string; url?: string; userAgent?: string }[]
  top: { message: string; count: number; lastAt: string }[]
}

const STATUS: Record<HealthStatus, { color: 'success' | 'warning' | 'error'; label: string }> = {
  Healthy: { color: 'success', label: 'Bình thường' },
  Degraded: { color: 'warning', label: 'Cảnh báo' },
  Unhealthy: { color: 'error', label: 'Lỗi' },
}

const bytes = (b?: number) => (b === undefined ? '' : b >= 1073741824 ? `${fmtNum(b / 1073741824, 1)} GB` : `${fmtNum(b / 1048576, 1)} MB`)
const uptime = (s: number) => {
  const d = Math.floor(s / 86400), h = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60)
  return `${d ? `${d} ngày ` : ''}${h} giờ ${m} phút`
}

/** QT-10 Giám sát hệ thống: tình trạng thành phần (ASP.NET HealthChecks), lỗi JS và thời gian tải bản đồ phía người dùng. */
export default function MonitorPage() {
  const { token } = theme.useToken()
  const [days, setDays] = React.useState(14)
  const status = useQuery({ queryKey: ['system-status'], queryFn: async () => (await api.get<Status>('/system/status')).data, refetchInterval: 30_000 })
  const tel = useQuery({ queryKey: ['telemetry', days], queryFn: async () => (await api.get<Telemetry>('/system/telemetry', { params: { days } })).data })
  const s = status.data
  const daily = (tel.data?.daily ?? []).map((d) => ({ ...d, label: fmtDateOnly(d.date).slice(0, 5) }))
  const axis = { fill: token.colorTextSecondary, fontSize: 12 }
  const tip = { contentStyle: { background: token.colorBgElevated, border: `1px solid ${token.colorBorderSecondary}` }, labelStyle: { color: token.colorText } }

  return (
    <>
      <PageHeader
        title="Giám sát hệ thống"
        sub="Tình trạng các thành phần tự làm mới mỗi 30 giây; lỗi giao diện và thời gian tải bản đồ do trình duyệt người dùng gửi về"
        extra={<Tooltip title="Làm mới"><ReloadOutlined style={{ cursor: 'pointer', fontSize: 18 }} spin={status.isFetching} onClick={() => { status.refetch(); tel.refetch() }} /></Tooltip>}
      />
      {s && s.overall !== 'Healthy' && (
        <Alert style={{ marginBottom: 16 }} type={s.overall === 'Unhealthy' ? 'error' : 'warning'} showIcon
          message={s.overall === 'Unhealthy' ? 'Có thành phần đang lỗi' : 'Có thành phần cần chú ý'}
          description={s.checks.filter((c) => c.status !== 'Healthy').map((c) => `${c.name}: ${c.description ?? ''}`).join(' · ')} />
      )}
      <Row gutter={[16, 16]}>
        <Col xs={24} lg={14}>
          <Card title="Tình trạng thành phần" loading={status.isLoading} extra={s && <Typography.Text type="secondary">Kiểm tra lúc {fmtDateTime(s.checkedAt)}</Typography.Text>}>
            <Table<Check>
              rowKey="key" size="small" pagination={false} dataSource={s?.checks ?? []}
              columns={[
                { title: 'Thành phần', dataIndex: 'name', render: (v) => <b>{v}</b> },
                { title: 'Trạng thái', dataIndex: 'status', width: 130, render: (v: HealthStatus) => <Badge status={STATUS[v].color} text={STATUS[v].label} /> },
                { title: 'Chi tiết', dataIndex: 'description' },
                { title: 'Thời gian', dataIndex: 'durationMs', width: 90, align: 'right', render: (v) => `${fmtNum(v)} ms` },
              ]}
            />
          </Card>
        </Col>
        <Col xs={24} lg={10}>
          <Card title="Máy chủ ứng dụng và CSDL" loading={status.isLoading}>
            {s && (
              <Descriptions column={1} size="small">
                <Descriptions.Item label="Phiên bản">{s.api.version} <Tag>{s.api.environment}</Tag></Descriptions.Item>
                <Descriptions.Item label="Thời gian chạy">{uptime(s.api.uptimeSeconds)} (từ {fmtDateTime(s.api.startedAt)})</Descriptions.Item>
                <Descriptions.Item label="Bộ nhớ">{fmtNum(s.api.memoryMb)} MB · .NET {s.api.dotnet}</Descriptions.Item>
                <Descriptions.Item label="Dung lượng CSDL">{bytes(s.database.dbSizeBytes)}</Descriptions.Item>
                <Descriptions.Item label="PostgreSQL">{s.database.postgresVersion}</Descriptions.Item>
                <Descriptions.Item label="Hồ sơ số nhà">{fmtNum(s.database.houses)}</Descriptions.Item>
                <Descriptions.Item label="Người dùng">{fmtNum(s.database.users)}</Descriptions.Item>
                <Descriptions.Item label="Bản ghi nhật ký">{fmtNum(s.database.auditLogs)}</Descriptions.Item>
              </Descriptions>
            )}
          </Card>
        </Col>

        <Col span={24}>
          <Card
            title="Phía người dùng"
            extra={<Segmented value={days} onChange={(v) => setDays(v as number)} options={[{ label: '7 ngày', value: 7 }, { label: '14 ngày', value: 14 }, { label: '30 ngày', value: 30 }]} />}
            loading={tel.isLoading}
          >
            <Row gutter={16} style={{ marginBottom: 12 }}>
              <Col xs={12} md={6}><Statistic title="Lỗi giao diện" value={daily.reduce((a, d) => a + d.errors, 0)} /></Col>
              <Col xs={12} md={6}><Statistic title="Lượt tải bản đồ" value={daily.reduce((a, d) => a + d.mapLoads, 0)} /></Col>
              <Col xs={12} md={6}>
                <Statistic title="Tải bản đồ trung bình" suffix="ms"
                  value={(() => { const w = daily.filter((d) => d.mapAvgMs); const n = w.reduce((a, d) => a + d.mapLoads, 0); return n ? Math.round(w.reduce((a, d) => a + (d.mapAvgMs ?? 0) * d.mapLoads, 0) / n) : 0 })()} />
              </Col>
              <Col xs={12} md={6}><Statistic title="Chuyển nền dự phòng" value={daily.reduce((a, d) => a + d.tileFails, 0)} /></Col>
            </Row>
            <Row gutter={[16, 16]}>
              <Col xs={24} lg={12}>
                <Typography.Text strong>Thời gian tải bản đồ (ms)</Typography.Text>
                <div style={{ height: 260 }}>
                  <ResponsiveContainer>
                    <ComposedChart data={daily}>
                      <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
                      <XAxis dataKey="label" tick={axis} />
                      <YAxis tick={axis} />
                      <RTooltip {...tip} />
                      <Legend verticalAlign="top" />
                      <Line type="monotone" dataKey="mapAvgMs" name="Trung bình" stroke={token.colorPrimary} strokeWidth={2} connectNulls />
                      <Line type="monotone" dataKey="mapP95Ms" name="P95" stroke={token.colorWarning} strokeDasharray="4 3" connectNulls />
                    </ComposedChart>
                  </ResponsiveContainer>
                </div>
              </Col>
              <Col xs={24} lg={12}>
                <Typography.Text strong>Lỗi giao diện theo ngày</Typography.Text>
                <div style={{ height: 260 }}>
                  <ResponsiveContainer>
                    <BarChart data={daily}>
                      <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
                      <XAxis dataKey="label" tick={axis} />
                      <YAxis tick={axis} allowDecimals={false} />
                      <RTooltip {...tip} cursor={{ fill: token.colorFillTertiary }} />
                      <Legend verticalAlign="top" />
                      <Bar dataKey="errors" name="Lỗi JS" fill={token.colorError} />
                      <Bar dataKey="tileFails" name="Chuyển nền dự phòng" fill={token.colorWarning} />
                    </BarChart>
                  </ResponsiveContainer>
                </div>
              </Col>
            </Row>
          </Card>
        </Col>

        <Col xs={24} lg={10}>
          <Card title="Lỗi gặp nhiều nhất" size="small">
            <Table rowKey="message" size="small" pagination={false} dataSource={tel.data?.top ?? []} locale={{ emptyText: 'Không có lỗi' }}
              columns={[
                { title: 'Thông điệp', dataIndex: 'message', ellipsis: true },
                { title: 'Số lần', dataIndex: 'count', width: 80, align: 'right' },
                { title: 'Gần nhất', dataIndex: 'lastAt', width: 140, render: fmtDateTime },
              ]} />
          </Card>
        </Col>
        <Col xs={24} lg={14}>
          <Card title="Lỗi gần đây" size="small">
            <Table rowKey={(r) => r.at + (r.message ?? '')} size="small" pagination={{ pageSize: 8 }} dataSource={tel.data?.recent ?? []} locale={{ emptyText: 'Không có lỗi' }}
              columns={[
                { title: 'Thời điểm', dataIndex: 'at', width: 140, render: fmtDateTime },
                { title: 'Trang', dataIndex: 'url', width: 140, ellipsis: true },
                { title: 'Thông điệp', dataIndex: 'message', ellipsis: true },
                { title: 'Trình duyệt', dataIndex: 'userAgent', width: 160, ellipsis: true, render: (v?: string) => <Space size={4}><Typography.Text type="secondary" ellipsis>{v}</Typography.Text></Space> },
              ]} />
          </Card>
        </Col>
      </Row>
    </>
  )
}
