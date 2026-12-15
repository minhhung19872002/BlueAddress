// BC-02 + 6 báo cáo theo tiêu chí 15–20: bảng + biểu đồ, xuất Excel / PDF theo biểu mẫu, bấm dòng để xem danh sách chi tiết.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { useNavigate, useSearchParams } from 'react-router-dom'
import dayjs from 'dayjs'
import type { FeatureCollection } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { Bar, BarChart, CartesianGrid, Cell, Legend, Line, LineChart, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Button, Card, Col, DatePicker, Empty, Menu, Row, Segmented, Select, Space, Table, Typography, theme } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { EnvironmentOutlined, FileExcelOutlined, FilePdfOutlined } from '@ant-design/icons'
import { api, clean, download } from '../api/client'
import { PageHeader } from '../components/common'
import { BaseMap, fitToGeoJson, whenStyleReady } from '../components/map/BaseMap'
import { ChoroLegend, drawChoropleth, METRIC_LABEL, type ChoroMetric, type HamletStat } from '../components/map/choropleth'
import { fmtDateOnly, fmtDateTime, fmtNum } from '../lib/format'
import { useHamlets, useStreetsLite } from '../lib/meta'
import { useAuth } from '../stores/auth'

interface Col { key: string; title: string; kind: 'text' | 'num' | 'pct' | 'date'; width: number }
interface Chart { type: 'bar' | 'line' | 'pie'; x: number; series: number[]; stacked: boolean }
interface ReportTable { key: string; title: string; subtitle?: string; columns: Col[]; rows: unknown[][]; chart?: Chart; ids?: (string | null)[]; sections?: ReportTable[] }

const PALETTE = ['#1677ff', '#52c41a', '#fa8c16', '#722ed1', '#13c2c2', '#eb2f96', '#a0d911', '#2f54eb', '#faad14']
const CATALOG = [
  { key: 'deployment', label: 'BC-02 Báo cáo triển khai' },
  { key: 'houses', label: '1. Báo cáo số nhà' },
  { key: 'hamlets', label: '2. Theo khu phố' },
  { key: 'streets', label: '3. Theo tuyến đường' },
  { key: 'warnings', label: '4. Trùng số, sai quy tắc' },
  { key: 'survey', label: '5. Tiến độ khảo sát' },
  { key: 'progress', label: '6. Tiến độ đánh số, gắn biển' },
]
/** Drill-down target per report row id. */
const DRILL: Record<string, (id: string) => string> = {
  houses: (id) => `/houses?hamletId=${id}`,
  hamlets: (id) => `/houses?hamletId=${id}`,
  deployment: (id) => `/houses?hamletId=${id}`,
  progress: (id) => `/houses?hamletId=${id}`,
  'progress-street': (id) => `/houses?streetId=${id}`,
  streets: (id) => `/houses?streetId=${id}`,
  warnings: (id) => `/houses/${id}`,
}

function cellText(v: unknown, kind: Col['kind']) {
  if (v == null || v === '') return ''
  if (kind === 'num') return fmtNum(Number(v))
  if (kind === 'pct') return `${Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`
  if (kind === 'date') return String(v).length <= 10 ? fmtDateOnly(String(v)) : fmtDateTime(String(v))
  return String(v)
}

function ReportChart({ t, height = 320 }: { t: ReportTable; height?: number }) {
  const { token } = theme.useToken()
  const c = t.chart
  if (!c || t.rows.length === 0) return null
  const rows = t.rows.filter((r) => r[0] !== 'Tổng cộng')
  const data = rows.map((r) => {
    const o: Record<string, unknown> = { x: t.columns[c.x].kind === 'date' ? dayjs(String(r[c.x])).format('DD/MM') : r[c.x] }
    c.series.forEach((i) => (o[t.columns[i].key] = Number(r[i] ?? 0)))
    return o
  })
  const axis = { fill: token.colorTextSecondary, fontSize: 12 }
  const tip = { contentStyle: { background: token.colorBgElevated, border: `1px solid ${token.colorBorder}` }, formatter: (v: unknown) => Number(v).toLocaleString('vi-VN') }
  if (c.type === 'pie') {
    const k = t.columns[c.series[0]].key
    return (
      <div style={{ height }}>
        <ResponsiveContainer>
          <PieChart>
            <Pie data={data} dataKey={k} nameKey="x" outerRadius="75%" label={(e) => `${e.name}: ${e.value}`}>
              {data.map((_, i) => <Cell key={i} fill={PALETTE[i % PALETTE.length]} />)}
            </Pie>
            <Tooltip {...tip} />
          </PieChart>
        </ResponsiveContainer>
      </div>
    )
  }
  const many = data.length > 8
  return (
    <div style={{ height: many ? height + 60 : height }}>
      <ResponsiveContainer>
        {c.type === 'line' ? (
          <LineChart data={data} margin={{ top: 8, right: 16, bottom: 0, left: 0 }}>
            <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
            <XAxis dataKey="x" tick={axis} />
            <YAxis tick={axis} allowDecimals={false} />
            <Tooltip {...tip} />
            <Legend />
            {c.series.map((i, n) => (
              <Line key={i} type="monotone" dataKey={t.columns[i].key} name={t.columns[i].title} stroke={PALETTE[n]} strokeWidth={2} dot={false} strokeDasharray={n === 0 ? '6 4' : undefined} />
            ))}
          </LineChart>
        ) : (
          <BarChart data={data.slice(0, 40)} margin={{ top: 8, right: 16, bottom: 0, left: 0 }}>
            <CartesianGrid strokeDasharray="3 3" stroke={token.colorBorderSecondary} />
            <XAxis dataKey="x" tick={axis} interval={0} angle={many ? -35 : 0} textAnchor={many ? 'end' : 'middle'} height={many ? 120 : 30} />
            <YAxis tick={axis} />
            <Tooltip {...tip} cursor={{ fill: token.colorFillTertiary }} />
            <Legend verticalAlign="top" />
            {c.series.map((i, n) => (
              <Bar key={i} dataKey={t.columns[i].key} name={t.columns[i].title} fill={PALETTE[n % PALETTE.length]} stackId={c.stacked ? 's' : undefined} radius={c.stacked ? 0 : [3, 3, 0, 0]} />
            ))}
          </BarChart>
        )}
      </ResponsiveContainer>
    </div>
  )
}

function ReportGrid({ t }: { t: ReportTable }) {
  const nav = useNavigate()
  const drill = DRILL[t.key] as ((id: string) => string) | undefined
  const cols: ColumnsType<{ k: number; r: unknown[]; id?: string | null }> = t.columns.map((c, i) => ({
    title: c.title,
    key: c.key,
    width: c.kind === 'text' ? undefined : Math.max(90, c.width * 7),
    align: c.kind === 'num' || c.kind === 'pct' ? 'right' : 'left',
    ellipsis: c.width >= 40,
    sorter: (a, b) => (c.kind === 'num' || c.kind === 'pct' ? Number(a.r[i] ?? 0) - Number(b.r[i] ?? 0) : String(a.r[i] ?? '').localeCompare(String(b.r[i] ?? ''), 'vi')),
    render: (_, row) => <span style={row.r[0] === 'Tổng cộng' ? { fontWeight: 600 } : undefined}>{cellText(row.r[i], c.kind)}</span>,
  }))
  const data = t.rows.map((r, k) => ({ k, r, id: t.ids?.[k] }))
  return (
    <Table
      rowKey="k" size="small" columns={cols} dataSource={data} scroll={{ x: 'max-content' }}
      pagination={data.length > 50 ? { pageSize: 50, showSizeChanger: false } : false}
      onRow={(row) => (drill && row.id ? { onClick: () => nav(drill(row.id!)), style: { cursor: 'pointer' } } : {})}
    />
  )
}

function HamletMap({ t }: { t: ReportTable }) {
  const bounds = useQuery({ queryKey: ['boundaries'], queryFn: async () => (await api.get<FeatureCollection>('/admin-units/boundaries')).data, staleTime: 10 * 60_000 })
  const [metric, setMetric] = React.useState<ChoroMetric>('numberedPct')
  const mapRef = React.useRef<MlMap | null>(null)
  const fitted = React.useRef(false)
  const stats: HamletStat[] = t.rows.map((r, i) => ({
    id: t.ids?.[i] ?? undefined, name: String(r[0]), houses: Number(r[1]), households: Number(r[2]), surveyed: Number(r[3]), numbered: Number(r[4]),
    plateTarget: 0, plateInstalled: Number(r[5]), surveyedPct: Number(r[6]), numberedPct: Number(r[7]), platedPct: Number(r[8]),
  }))
  const draw = React.useCallback((map: MlMap) => {
    if (!bounds.data) return
    whenStyleReady(map, (m) => {
      drawChoropleth(m, bounds.data!, stats, metric)
      if (!fitted.current) { fitted.current = true; m.resize(); fitToGeoJson(m, bounds.data!, 16) }
    })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bounds.data, metric, t])
  React.useEffect(() => { if (mapRef.current) draw(mapRef.current) }, [draw])
  return (
    <Card size="small" title="Bản đồ chuyên đề" style={{ marginTop: 12 }} styles={{ body: { padding: 0 } }}
      extra={<Segmented size="small" value={metric} onChange={(v) => setMetric(v as ChoroMetric)} options={(Object.keys(METRIC_LABEL) as ChoroMetric[]).map((k) => ({ value: k, label: METRIC_LABEL[k] }))} />}>
      <BaseMap height={380} compact onMapCreated={(m) => { mapRef.current = m }} onStyleReady={draw}>
        <ChoroLegend metric={metric} />
      </BaseMap>
    </Card>
  )
}

export default function ReportsPage() {
  const [sp, setSp] = useSearchParams()
  const nav = useNavigate()
  const can = useAuth((s) => s.can)
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const key = sp.get('r') ?? 'deployment'
  const [f, setF] = React.useState<{ hamletId?: string; streetId?: string; from?: string; to?: string; status?: string }>({})
  const params = clean({ ...f })
  const q = useQuery({ queryKey: ['reports', key, params], queryFn: async () => (await api.get<ReportTable>(`/reports/${key}`, { params })).data })
  const t = q.data
  const dated = key === 'survey' || key === 'deployment'

  return (
    <>
      <PageHeader
        title="Báo cáo"
        sub="Xem dạng bảng và biểu đồ, bấm một dòng để xem danh sách chi tiết; xuất Excel và PDF theo biểu mẫu"
        extra={can('report.export') && (
          <Space>
            <Button icon={<FileExcelOutlined />} onClick={() => download(`/reports/${key}/export`, { ...params, format: 'xlsx' }, `bao-cao-${key}.xlsx`)}>Xuất Excel</Button>
            <Button icon={<FilePdfOutlined />} onClick={() => download(`/reports/${key}/export`, { ...params, format: 'pdf' }, `bao-cao-${key}.pdf`)}>Xuất PDF</Button>
          </Space>
        )}
      />
      <Row gutter={12}>
        <Col xs={24} lg={5}>
          <Card size="small" styles={{ body: { padding: 4 } }}>
            <Menu mode="inline" selectedKeys={[key]} style={{ borderInlineEnd: 0 }} onClick={(e) => setSp({ r: e.key })} items={CATALOG.map((c) => ({ key: c.key, label: c.label }))} />
          </Card>
        </Col>
        <Col xs={24} lg={19}>
          <Card size="small" style={{ marginBottom: 12 }}>
            <Space wrap>
              <Select allowClear placeholder="Khu phố" style={{ width: 160 }} value={f.hamletId} onChange={(v) => setF({ ...f, hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
              {['streets', 'warnings', 'houses', 'progress'].includes(key) && (
                <Select allowClear showSearch optionFilterProp="label" placeholder="Tuyến" style={{ width: 220 }} value={f.streetId} onChange={(v) => setF({ ...f, streetId: v })}
                  options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
              )}
              {dated && (
                <DatePicker.RangePicker format="DD/MM/YYYY" value={f.from && f.to ? [dayjs(f.from), dayjs(f.to)] : null}
                  onChange={(v) => setF({ ...f, from: v?.[0]?.format('YYYY-MM-DD'), to: v?.[1]?.format('YYYY-MM-DD') })} />
              )}
              {key === 'warnings' && (
                <Select style={{ width: 200 }} value={f.status ?? ''} onChange={(v) => setF({ ...f, status: v || undefined })}
                  options={[{ value: '', label: 'Chưa xử lý xong' }, { value: 'New', label: 'Mới' }, { value: 'Processing', label: 'Đang xử lý' }, { value: 'Resolved', label: 'Đã xử lý' }, { value: 'Ignored', label: 'Bỏ qua' }, { value: 'all', label: 'Tất cả' }]} />
              )}
              {key === 'streets' && f.streetId && (
                <Button icon={<EnvironmentOutlined />} onClick={() => nav(`/map?streetId=${f.streetId}`)}>Xem tuyến trên bản đồ, chỉ đường</Button>
              )}
            </Space>
          </Card>
          <Card size="small" loading={q.isLoading} title={t && <span>{t.title}{t.subtitle && <Typography.Text type="secondary" style={{ fontWeight: 400 }}> · {t.subtitle}</Typography.Text>}</span>}>
            {!t ? null : t.rows.length === 0 ? <Empty description="Không có dữ liệu theo bộ lọc" /> : (
              <>
                <ReportChart t={t} />
                <ReportGrid t={t} />
              </>
            )}
          </Card>
          {t?.key === 'hamlets' && t.rows.length > 0 && <HamletMap t={t} />}
          {t?.sections?.map((s) => (
            <Card key={s.key} size="small" title={s.title} style={{ marginTop: 12 }}>
              {s.rows.length === 0 ? <Empty description="Không có dữ liệu" /> : (
                <Row gutter={12}>
                  {s.chart && <Col xs={24} xl={10}><ReportChart t={s} height={280} /></Col>}
                  <Col xs={24} xl={s.chart ? 14 : 24}><ReportGrid t={s} /></Col>
                </Row>
              )}
            </Card>
          ))}
        </Col>
      </Row>
    </>
  )
}
