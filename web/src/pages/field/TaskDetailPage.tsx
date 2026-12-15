// KS-03 dòng thời gian, KS-04 nghiệm thu từng nhà / hàng loạt với kiểm soát chất lượng; TC-02..03 cho nhiệm vụ gắn biển.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import type { FeatureCollection } from 'geojson'
import type { Map as MlMap } from 'maplibre-gl'
import { Alert, App, Button, Card, Col, Descriptions, Drawer, Empty, Row, Segmented, Space, Spin, Table, Tag, Timeline, Tooltip, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { CheckOutlined, ExclamationCircleOutlined, PlayCircleOutlined, RedoOutlined, SendOutlined, WarningOutlined } from '@ant-design/icons'
import { api, errMsg } from '../../api/client'
import { PhotoPreview } from '../../components/AuthImage'
import { PageHeader } from '../../components/common'
import { BaseMap, fitToGeoJson, setGeoJson, whenStyleReady } from '../../components/map/BaseMap'
import { fmtDateOnly, fmtDateTime, fmtNum } from '../../lib/format'
import { askReason, PLATE_COLORS } from '../houses/houseShared'
import { useEnums } from '../../lib/meta'
import { EVENT_LABEL, RESULT, ResultTag, TaskProgress, TaskStatusTag, typeLabel, type TaskRow } from './fieldShared'

interface TaskHouse {
  houseId: string; result: string; reviewNote?: string; addedAt: string; reviewedAt?: string; houseCode: string; currentNumber?: string; street?: string; hamlet?: string
  ownerName?: string; newAddress?: string; lng?: number; lat?: number; locationAccuracyM?: number; createdAt: string; needsResurvey: boolean; photoCount: number
  plate?: { id: string; plateNumber: string; status: string; notInstalledReason?: string; installedAt?: string; photos: number }
  issues: string[]
}
interface TaskDto {
  task: TaskRow
  events: { id: string; eventType: string; message: string; byUserName?: string; at: string }[]
  houses: TaskHouse[]
  zone?: { id: string; name: string; color: string; polygon?: number[][] }
  can: { start: boolean; submit: boolean; review: boolean; manage: boolean }
}
interface HousePhotos { photos: { id: string; photoType: string }[] }

const EVENT_COLOR: Record<string, string> = { Issue: 'red', Redo: 'red', Reviewed: 'blue', Completed: 'green', Submitted: 'gold' }

export default function TaskDetailPage() {
  const { id } = useParams()
  const { message, modal } = App.useApp()
  const enums = useEnums()
  const q = useQuery({ queryKey: ['task', id], queryFn: async () => (await api.get<TaskDto>(`/tasks/${id}`)).data })
  const [sel, setSel] = React.useState<React.Key[]>([])
  const [filter, setFilter] = React.useState<string>('all')
  const [view, setView] = React.useState<TaskHouse | null>(null)
  const mapRef = React.useRef<MlMap | null>(null)
  const fitted = React.useRef(false)
  const d = q.data

  const fc = React.useMemo<FeatureCollection | null>(() => {
    if (!d) return null
    return {
      type: 'FeatureCollection',
      features: [
        ...(d.zone?.polygon?.length ? [{ type: 'Feature' as const, properties: { kind: 'zone', color: d.zone.color }, geometry: { type: 'Polygon' as const, coordinates: [d.zone.polygon] } }] : []),
        ...d.houses.filter((h) => h.lng != null).map((h) => ({
          type: 'Feature' as const,
          properties: { kind: 'house', id: h.houseId, label: h.currentNumber ?? '?', color: h.result === 'Passed' ? '#389e0d' : h.result === 'Resurvey' ? '#cf1322' : h.issues.length ? '#d48806' : '#1677ff' },
          geometry: { type: 'Point' as const, coordinates: [h.lng!, h.lat!] },
        })),
      ],
    }
  }, [d])

  const drawMap = React.useCallback((map: MlMap) => {
    if (!fc) return
    whenStyleReady(map, (m) => {
      setGeoJson(m, 'task', fc)
      if (!m.getLayer('task-zone')) {
        m.addLayer({ id: 'task-zone', type: 'line', source: 'task', filter: ['==', ['get', 'kind'], 'zone'], paint: { 'line-color': ['get', 'color'], 'line-width': 2.5, 'line-dasharray': [2, 1] } })
        m.addLayer({ id: 'task-house', type: 'circle', source: 'task', filter: ['==', ['get', 'kind'], 'house'], paint: { 'circle-radius': 7, 'circle-color': ['get', 'color'], 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 } })
        m.addLayer({
          id: 'task-label', type: 'symbol', source: 'task', filter: ['==', ['get', 'kind'], 'house'], minzoom: 16,
          layout: { 'text-field': ['get', 'label'], 'text-size': 11, 'text-offset': [0, -1.3], 'text-font': ['Open Sans Semibold'] }, paint: { 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
        })
      }
      if (!fitted.current && fc.features.length) { fitted.current = true; m.resize(); fitToGeoJson(m, fc, 40) }
    })
  }, [fc])
  React.useEffect(() => { if (mapRef.current) drawMap(mapRef.current) }, [drawMap])

  if (q.isLoading || !d) return <Spin style={{ margin: 48 }} />
  const t = d.task
  const isSurvey = t.type === 'Survey'

  const act = async (path: string, body?: unknown, ok = 'Đã cập nhật') => {
    try {
      await api.post(`/tasks/${t.id}/${path}`, body ?? {})
      message.success(ok)
      q.refetch()
    } catch (e) { message.error(errMsg(e)) }
  }
  const review = async (ids: string[], result: 'Passed' | 'Resurvey') => {
    let note: string | null = null
    if (result === 'Resurvey') {
      note = await askReason(modal, isSurvey ? 'Yêu cầu khảo sát lại' : 'Yêu cầu thi công lại', 'Lý do (cán bộ sẽ nhận được trên ứng dụng)')
      if (!note) return
    }
    try {
      const r = (await api.post<{ passed: number; redo: number }>(`/tasks/${t.id}/review`, { items: ids.map((houseId) => ({ houseId, result, note })) })).data
      message.success(`Đã nghiệm thu: ${r.passed} đạt, ${r.redo} làm lại`)
      setSel([])
      q.refetch()
    } catch (e) { message.error(errMsg(e)) }
  }
  const passClean = () => {
    const ids = d.houses.filter((h) => h.result === 'Pending' && h.issues.length === 0).map((h) => h.houseId)
    if (!ids.length) return message.info('Không có nhà nào chờ nghiệm thu mà không có cảnh báo')
    modal.confirm({ title: `Nghiệm thu đạt ${ids.length} nhà không có cảnh báo chất lượng?`, onOk: () => review(ids, 'Passed') })
  }

  const rows = d.houses.filter((h) => filter === 'all' || (filter === 'issues' ? h.issues.length > 0 : h.result === filter))
  const cols: ColumnsType<TaskHouse> = [
    { title: 'Mã hồ sơ', dataIndex: 'houseCode', width: 140, render: (v, r) => <Link to={`/houses/${r.houseId}`}>{v}</Link> },
    { title: 'Số nhà', dataIndex: 'currentNumber', width: 80 },
    { title: 'Tuyến', dataIndex: 'street', width: 180, ellipsis: true },
    { title: 'Chủ hộ', dataIndex: 'ownerName', width: 160, ellipsis: true },
    ...(isSurvey
      ? [
          { title: 'Ảnh', dataIndex: 'photoCount', width: 60, align: 'right' as const },
          { title: 'GPS', dataIndex: 'locationAccuracyM', width: 70, align: 'right' as const, render: (v?: number) => (v == null ? '' : `${fmtNum(v)} m`) },
        ]
      : [{
          title: 'Biển', key: 'pl', width: 200,
          render: (_: unknown, r: TaskHouse) => r.plate && (
            <Tooltip title={r.plate.notInstalledReason}>
              <Tag color={PLATE_COLORS[r.plate.status]}>{r.plate.plateNumber} · {enums.label('PlateStatus', r.plate.status)}</Tag>
            </Tooltip>
          ),
        }]),
    {
      title: 'Kiểm soát chất lượng', dataIndex: 'issues', width: 250,
      render: (v: string[]) => v.length === 0 ? <Tag color="green">Không có cảnh báo</Tag> : v.map((i) => <Tag key={i} color="orange" icon={<WarningOutlined />} style={{ marginBottom: 2 }}>{i}</Tag>),
    },
    { title: 'Nghiệm thu', dataIndex: 'result', width: 150, render: (v: string, r) => <Tooltip title={r.reviewNote}><ResultTag r={v} />{r.reviewNote && <ExclamationCircleOutlined />}</Tooltip> },
    ...(d.can.review ? [{
      key: 'act', width: 170, fixed: 'right' as const,
      render: (_: unknown, r: TaskHouse) => (
        <Space size={4}>
          <Button size="small" icon={<CheckOutlined />} onClick={() => review([r.houseId], 'Passed')} disabled={r.result === 'Passed'}>Đạt</Button>
          <Button size="small" danger icon={<RedoOutlined />} onClick={() => review([r.houseId], 'Resurvey')}>Làm lại</Button>
        </Space>
      ),
    }] : []),
  ]

  return (
    <>
      <PageHeader
        title={`${typeLabel(t.type)}: ${t.campaign}${t.zone ? ' – ' + t.zone : ''}`}
        sub={<Space wrap><TaskStatusTag status={t.status} overdue={t.overdue} /><span>Cán bộ: <b>{t.assignee}</b></span>{t.dueDate && <span>Hạn: {fmtDateOnly(t.dueDate)}</span>}<Link to={`/campaigns/${t.campaignId}`}>Xem đợt</Link></Space>}
        extra={
          <Space wrap>
            {d.can.start && <Button icon={<PlayCircleOutlined />} onClick={() => act('start', undefined, 'Đã bắt đầu')}>Bắt đầu</Button>}
            {d.can.submit && <Button type="primary" icon={<SendOutlined />} onClick={() => act('submit', {}, 'Đã gửi kết quả')}>Gửi kết quả</Button>}
            {(d.can.start || d.can.submit) && (
              <Button icon={<WarningOutlined />} onClick={async () => { const r = await askReason(modal, 'Báo cáo vấn đề', 'Mô tả vấn đề tại hiện trường'); if (r) act('issue', { reason: r }, 'Đã gửi báo cáo') }}>Báo cáo vấn đề</Button>
            )}
            {d.can.review && (
              <Button type="primary" icon={<CheckOutlined />} disabled={t.status === 'Completed'} onClick={() => modal.confirm({ title: 'Xác nhận nghiệm thu hoàn thành nhiệm vụ?', onOk: () => act('complete', undefined, 'Nhiệm vụ đã hoàn thành') })}>
                Hoàn thành
              </Button>
            )}
            {d.can.review && (
              <Button danger icon={<RedoOutlined />} onClick={async () => { const r = await askReason(modal, 'Yêu cầu làm lại nhiệm vụ', 'Lý do'); if (r) act('redo', { reason: r }, 'Đã yêu cầu làm lại') }}>Cần làm lại</Button>
            )}
          </Space>
        }
      />
      <Row gutter={16}>
        <Col xs={24} lg={8}>
          <Card size="small" title="Tiến độ">
            <TaskProgress t={t} width={280} />
            <Descriptions size="small" column={1} style={{ marginTop: 8 }} items={[
              { label: 'Chỉ tiêu', children: fmtNum(t.quotaHouses) },
              { label: isSurvey ? 'Đã khảo sát' : 'Đã xử lý biển', children: fmtNum(t.done) },
              { label: 'Đạt / chờ / làm lại', children: `${t.passed} / ${t.pending} / ${t.resurvey}` },
              { label: 'Ghi chú', children: t.notes || '—' },
            ]} />
          </Card>
          <Card size="small" title="Dòng thời gian" style={{ marginTop: 16 }}>
            <Timeline items={d.events.map((e) => ({
              color: EVENT_COLOR[e.eventType] ?? 'gray',
              children: <><b>{EVENT_LABEL[e.eventType] ?? e.eventType}</b> · {fmtDateTime(e.at)}<br /><Typography.Text type="secondary">{e.byUserName}</Typography.Text><div>{e.message}</div></>,
            }))} />
          </Card>
        </Col>
        <Col xs={24} lg={16}>
          <Card size="small" styles={{ body: { padding: 0 } }}>
            <BaseMap height={340} compact onMapCreated={(m) => { mapRef.current = m }} onStyleReady={drawMap} />
          </Card>
        </Col>
      </Row>
      <Card style={{ marginTop: 16 }} title={`Nhà trong nhiệm vụ (${d.houses.length})`}
        extra={d.can.review && (
          <Space wrap>
            <Button onClick={passClean}>Đạt tất cả nhà không cảnh báo</Button>
            <Button disabled={!sel.length} icon={<CheckOutlined />} onClick={() => review(sel.map(String), 'Passed')}>Đạt ({sel.length})</Button>
            <Button disabled={!sel.length} danger icon={<RedoOutlined />} onClick={() => review(sel.map(String), 'Resurvey')}>Làm lại ({sel.length})</Button>
          </Space>
        )}>
        {d.houses.some((h) => h.issues.length) && <Alert type="warning" showIcon style={{ marginBottom: 12 }} message={`${d.houses.filter((h) => h.issues.length).length} nhà có cảnh báo chất lượng (thiếu ảnh, GPS kém, ngoài phân vùng)`} />}
        <Segmented style={{ marginBottom: 12 }} value={filter} onChange={(v) => setFilter(String(v))} options={[
          { value: 'all', label: 'Tất cả' }, { value: 'Pending', label: RESULT.Pending.label }, { value: 'issues', label: 'Có cảnh báo' },
          { value: 'Passed', label: RESULT.Passed.label }, { value: 'Resurvey', label: RESULT.Resurvey.label },
        ]} />
        <Table
          rowKey="houseId" size="small" columns={cols} dataSource={rows} pagination={{ pageSize: 20 }} scroll={{ x: 1250 }}
          rowSelection={d.can.review ? { selectedRowKeys: sel, onChange: setSel } : undefined}
          onRow={(r) => ({ onDoubleClick: () => setView(r) })}
          locale={{ emptyText: <Empty description={isSurvey ? 'Chưa có nhà nào được khảo sát trong nhiệm vụ' : 'Không có biển nào trong nhiệm vụ'} /> }}
        />
        <Typography.Text type="secondary">Nhấp đúp một dòng để xem ảnh và vị trí.</Typography.Text>
      </Card>
      {view && <HouseReview h={view} canReview={d.can.review} onClose={() => setView(null)} onReview={(r) => { const h = view; setView(null); review([h.houseId], r) }} />}
    </>
  )
}

/** KS-04 duyệt từng nhà: ảnh, tọa độ trên bản đồ mini, thông tin. */
function HouseReview({ h, canReview, onClose, onReview }: { h: TaskHouse; canReview: boolean; onClose: () => void; onReview: (r: 'Passed' | 'Resurvey') => void }) {
  const enums = useEnums()
  const detail = useQuery({ queryKey: ['house', h.houseId], queryFn: async () => (await api.get<HousePhotos>(`/houses/${h.houseId}`)).data })
  const drawMini = React.useCallback((map: MlMap) => {
    if (h.lng == null) return
    whenStyleReady(map, (m) => {
      setGeoJson(m, 'one', { type: 'Feature', properties: {}, geometry: { type: 'Point', coordinates: [h.lng!, h.lat!] } })
      if (!m.getLayer('one')) m.addLayer({ id: 'one', type: 'circle', source: 'one', paint: { 'circle-radius': 8, 'circle-color': '#cf1322', 'circle-stroke-color': '#fff', 'circle-stroke-width': 2 } })
      m.jumpTo({ center: [h.lng!, h.lat!], zoom: 18 })
    })
  }, [h])
  return (
    <Drawer open width={560} title={`${h.currentNumber ?? 'Chưa số'} ${h.street ?? ''}`} onClose={onClose}
      extra={canReview && <Space><Button icon={<CheckOutlined />} onClick={() => onReview('Passed')}>Đạt</Button><Button danger icon={<RedoOutlined />} onClick={() => onReview('Resurvey')}>Làm lại</Button></Space>}>
      {h.issues.map((i) => <Alert key={i} type="warning" showIcon message={i} style={{ marginBottom: 8 }} />)}
      <Descriptions size="small" column={1} bordered items={[
        { label: 'Mã hồ sơ', children: h.houseCode }, { label: 'Chủ hộ', children: h.ownerName }, { label: 'Khu phố', children: h.hamlet },
        { label: 'Địa chỉ', children: h.newAddress }, { label: 'Sai số GPS', children: h.locationAccuracyM == null ? '—' : `${fmtNum(h.locationAccuracyM)} m` },
        { label: 'Lập lúc', children: fmtDateTime(h.createdAt) }, { label: 'Nghiệm thu', children: <><ResultTag r={h.result} /> {h.reviewNote}</> },
      ]} />
      <div style={{ marginTop: 12 }}>
        {h.lng == null ? <Empty description="Chưa có tọa độ" /> : <BaseMap height={220} compact onStyleReady={drawMini} />}
      </div>
      <Typography.Title level={5} style={{ marginTop: 12 }}>Ảnh</Typography.Title>
      {detail.isLoading ? <Spin /> : (detail.data?.photos.length ?? 0) === 0 ? <Empty description="Chưa có ảnh" /> : (
        <Space wrap>{detail.data!.photos.map((p) => <div key={p.id}><PhotoPreview id={p.id} width={150} height={112} /><div style={{ fontSize: 12 }}>{enums.label('PhotoType', p.photoType)}</div></div>)}</Space>
      )}
    </Drawer>
  )
}

