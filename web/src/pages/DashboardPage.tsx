// BC-01 Bảng điều khiển tổng quan: chỉ số bấm được để xem danh sách chi tiết, tuyến nhiều nhà nhất, bản đồ chuyên đề mini.
// Tự làm mới khi có phê duyệt (SignalR "changed" → invalidate ['dashboard'] trong NotificationBell).
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import type { FeatureCollection } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Card, Col, Progress, Row, Segmented, Skeleton, Statistic, Typography, theme } from 'antd'
import {
  AimOutlined, AlertOutlined, AppstoreOutlined, CheckCircleOutlined, FileDoneOutlined, FlagOutlined, HomeOutlined, NumberOutlined, ProfileOutlined,
  RedoOutlined, TagsOutlined, TeamOutlined,
} from '@ant-design/icons'
import { api } from '../api/client'
import { PageHeader } from '../components/common'
import { BaseMap, fitToGeoJson, whenStyleReady } from '../components/map/BaseMap'
import { ChoroLegend, drawChoropleth, METRIC_LABEL, type ChoroMetric, type HamletStat } from '../components/map/choropleth'
import { fmtDateTime, fmtNum } from '../lib/format'
import { useAuth } from '../stores/auth'

interface Dash {
  houses: number; households: number; surveyed: number; surveyedPct: number; numbered: number; numberedPct: number; plateTarget: number; plateInstalled: number; platedPct: number
  tasks: { total: number; completed: number; pct: number; byStatus: Record<string, number> }
  campaigns: { total: number; running: number }
  plans: { total: number; pending: number; approved: number }
  dossiers: { processing: number; overdue: number }
  warnings: number; resurvey: number; waitReview: number
  topStreets: { id: string; name: string; houses: number; numbered: number; plateInstalled: number }[]
  hamlets: HamletStat[]
  at: string
}

function Kpi({ title, value, icon, color, suffix, sub, to, pct }: { title: string; value?: number; icon: React.ReactNode; color: string; suffix?: string; sub?: React.ReactNode; to?: string; pct?: number }) {
  const nav = useNavigate()
  return (
    <Card hoverable={!!to} onClick={to ? () => nav(to) : undefined} size="small" style={{ height: '100%' }} styles={{ body: { padding: 14 } }}>
      <div style={{ display: 'flex', gap: 12, alignItems: 'flex-start' }}>
        <div style={{ fontSize: 22, color, background: color + '1a', borderRadius: 10, width: 42, height: 42, display: 'grid', placeItems: 'center', flex: 'none' }}>{icon}</div>
        <div style={{ minWidth: 0, flex: 1 }}>
          <Statistic title={title} value={value ?? 0} suffix={suffix} valueStyle={{ fontSize: 22, fontWeight: 600 }} formatter={(v) => fmtNum(Number(v))} />
          {pct != null && <Progress percent={pct} size="small" showInfo={false} strokeColor={color} style={{ margin: '2px 0 0' }} />}
          {sub && <Typography.Text type="secondary" style={{ fontSize: 12 }}>{sub}</Typography.Text>}
        </div>
      </div>
    </Card>
  )
}

export default function DashboardPage() {
  const { token } = theme.useToken()
  const nav = useNavigate()
  const me = useAuth((s) => s.me)
  const q = useQuery({ queryKey: ['dashboard'], queryFn: async () => (await api.get<Dash>('/reports/dashboard')).data, refetchInterval: 5 * 60_000 })
  const bounds = useQuery({ queryKey: ['boundaries'], queryFn: async () => (await api.get<FeatureCollection>('/admin-units/boundaries')).data, staleTime: 10 * 60_000 })
  const [metric, setMetric] = React.useState<ChoroMetric>('numberedPct')
  const mapRef = React.useRef<MlMap | null>(null)
  const fitted = React.useRef(false)
  const d = q.data

  const draw = React.useCallback((map: MlMap) => {
    if (!d || !bounds.data) return
    whenStyleReady(map, (m) => {
      drawChoropleth(m, bounds.data!, d.hamlets, metric)
      if (!fitted.current && bounds.data!.features.length) {
        fitted.current = true
        m.resize()
        fitToGeoJson(m, bounds.data!, 16)
      }
    })
  }, [d, bounds.data, metric])
  React.useEffect(() => { if (mapRef.current) draw(mapRef.current) }, [draw])

  if (q.isLoading || !d) return <Card><Skeleton active paragraph={{ rows: 10 }} /></Card>
  const axis = { fill: token.colorTextSecondary, fontSize: 12 }
  const tip = { contentStyle: { background: token.colorBgElevated, border: `1px solid ${token.colorBorder}` } }

  return (
    <>
      <PageHeader title="Bảng điều khiển" sub={`Xin chào, ${me?.fullName} · ${me?.scope.description} · cập nhật ${fmtDateTime(d.at)}`} />
      <Row gutter={[12, 12]}>
        <Col xs={12} md={8} xl={4}><Kpi title="Số nhà" value={d.houses} icon={<HomeOutlined />} color="#1677ff" to="/houses" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Số hộ" value={d.households} icon={<TeamOutlined />} color="#13c2c2" to="/reports?r=hamlets" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Đã khảo sát" value={d.surveyed} icon={<AimOutlined />} color="#722ed1" pct={d.surveyedPct} sub={`${d.surveyedPct}% số nhà`} to="/survey-stats" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Đã đánh số" value={d.numbered} icon={<NumberOutlined />} color="#52c41a" pct={d.numberedPct} sub={`${d.numberedPct}% số nhà`} to="/houses?numberStatus=HasNumber" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Đã gắn biển" value={d.plateInstalled} icon={<TagsOutlined />} color="#fa8c16" pct={d.platedPct} sub={`${d.platedPct}% của ${fmtNum(d.plateTarget)} biển`} to="/plates?status=Installed" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Nhiệm vụ hoàn thành" value={d.tasks.completed} suffix={`/ ${fmtNum(d.tasks.total)}`} icon={<CheckCircleOutlined />} color="#389e0d" pct={d.tasks.pct} sub={`${d.tasks.pct}%`} to="/tasks" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Đợt đang triển khai" value={d.campaigns.running} suffix={`/ ${fmtNum(d.campaigns.total)}`} icon={<FlagOutlined />} color="#2f54eb" to="/campaigns" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Phương án đánh số" value={d.plans.total} icon={<AppstoreOutlined />} color="#08979c" sub={`${d.plans.pending} chờ duyệt · ${d.plans.approved} đã duyệt`} to="/plans" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Hồ sơ hành chính đang xử lý" value={d.dossiers.processing} icon={<FileDoneOutlined />} color="#d4380d" sub={d.dossiers.overdue ? <span style={{ color: token.colorError }}>{d.dossiers.overdue} trễ hạn</span> : 'Không có hồ sơ trễ hạn'} to="/dossiers" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Cảnh báo trùng/sai quy tắc" value={d.warnings} icon={<AlertOutlined />} color="#f5222d" to="/warnings" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Cần khảo sát lại" value={d.resurvey} icon={<RedoOutlined />} color="#c41d7f" to="/houses?kpi=resurvey" /></Col>
        <Col xs={12} md={8} xl={4}><Kpi title="Hồ sơ chờ duyệt" value={d.waitReview} icon={<ProfileOutlined />} color="#faad14" to="/houses?kpi=waitCheck" /></Col>
      </Row>
      <Row gutter={[12, 12]} style={{ marginTop: 12 }}>
        <Col xs={24} xl={12}>
          <Card size="small" title="Bản đồ chuyên đề theo khu phố" extra={<Segmented size="small" value={metric} onChange={(v) => setMetric(v as ChoroMetric)}
            options={(Object.keys(METRIC_LABEL) as ChoroMetric[]).map((k) => ({ value: k, label: METRIC_LABEL[k].replace('% đã ', '') }))} />}
            styles={{ body: { padding: 0 } }}>
            <BaseMap height={360} compact onMapCreated={(m) => { mapRef.current = m }} onStyleReady={draw}>
              <ChoroLegend metric={metric} />
            </BaseMap>
          </Card>
        </Col>
        <Col xs={24} xl={12}>
          <Card size="small" title="Tiến độ theo khu phố (%)" extra={<a onClick={() => nav('/reports?r=progress')}>Báo cáo chi tiết</a>}>
            <div style={{ height: 330 }}>
              <ResponsiveContainer>
                <BarChart data={d.hamlets.filter((h) => h.id)} margin={{ top: 8, right: 8, bottom: 0, left: -12 }}>
                  <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
                  <XAxis dataKey="name" tick={axis} interval={0} angle={-20} textAnchor="end" height={50} />
                  <YAxis domain={[0, 100]} tick={axis} unit="%" />
                  <Tooltip {...tip} formatter={(v) => `${Number(v).toLocaleString('vi-VN')}%`} />
                  <Legend />
                  <Bar dataKey="surveyedPct" name="Khảo sát" fill="#722ed1" radius={[3, 3, 0, 0]} />
                  <Bar dataKey="numberedPct" name="Đánh số" fill="#52c41a" radius={[3, 3, 0, 0]} />
                  <Bar dataKey="platedPct" name="Gắn biển" fill="#fa8c16" radius={[3, 3, 0, 0]} />
                  <Bar dataKey="approvedPct" name="Phê duyệt" fill="#1677ff" radius={[3, 3, 0, 0]} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </Card>
        </Col>
        <Col xs={24}>
          <Card size="small" title="Tuyến có nhiều nhà nhất" extra={<a onClick={() => nav('/reports?r=streets')}>Báo cáo theo tuyến</a>}>
            <div style={{ height: Math.max(220, d.topStreets.length * 30) }}>
              <ResponsiveContainer>
                <BarChart data={d.topStreets} layout="vertical" margin={{ top: 0, right: 24, bottom: 0, left: 8 }}
                  onClick={(e) => { const p = (e as { activePayload?: { payload: { id: string } }[] })?.activePayload?.[0]?.payload; if (p) nav(`/houses?streetId=${p.id}`) }}>
                  <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} horizontal={false} />
                  <XAxis type="number" tick={axis} allowDecimals={false} />
                  <YAxis type="category" dataKey="name" tick={axis} width={190} />
                  <Tooltip {...tip} cursor={{ fill: token.colorFillTertiary }} />
                  <Legend />
                  <Bar dataKey="houses" name="Số nhà" fill={token.colorPrimary} radius={[0, 3, 3, 0]} style={{ cursor: 'pointer' }} />
                  <Bar dataKey="numbered" name="Đã có số" fill="#52c41a" radius={[0, 3, 3, 0]} />
                  <Bar dataKey="plateInstalled" name="Đã gắn biển" fill="#fa8c16" radius={[0, 3, 3, 0]} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </Card>
        </Col>
      </Row>
    </>
  )
}
