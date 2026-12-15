import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { App, Badge, Button, Card, DatePicker, Dropdown, Input, Select, Space, Table, Tag, Tooltip, Typography } from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import type { SorterResult } from 'antd/es/table/interface'
import { DeleteOutlined, DownloadOutlined, DownOutlined, EnvironmentOutlined, PlusOutlined, PrinterOutlined, QrcodeOutlined, ReloadOutlined } from '@ant-design/icons'
import dayjs from 'dayjs'
import { api, clean, download, errMsg, postDownload, type Paged } from '../../api/client'
import { PageHeader, useColumnPicker } from '../../components/common'
import { useEnums, useHamlets, useStreetsLite } from '../../lib/meta'
import { fmtDateTime, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { askReason, Flags, PLATE_COLORS, REVIEW_ACTIONS, ReviewTag, StatusTag, useReview } from './houseShared'

export interface HouseRow {
  id: string
  houseCode: string
  currentNumber?: string
  street?: string
  streetId?: string
  hamlet?: string
  newAddress?: string
  oldAddress?: string
  ownerName?: string
  representativeName?: string
  ownerIdNumber?: string
  ownerPhone?: string
  numberStatus: string
  numberType: string
  positionType: string
  side?: string
  reviewStage: string
  source: string
  plateStatus?: string
  needsResurvey: boolean
  hasRuleWarning: boolean
  statusName?: string
  statusColor?: string
  lng?: number
  lat?: number
  chainageM?: number
  createdAt: string
  updatedAt?: string
  buildingType?: string
  floors?: number
  householdCount?: number
  submittedAt?: string
  resurveyReason?: string
}

const KPIS: { key: string; label: string; color: string }[] = [
  { key: '', label: 'Tổng số hồ sơ', color: '#0b5cab' },
  { key: 'hasNumber', label: 'Đã có số', color: '#52c41a' },
  { key: 'noNumber', label: 'Chưa có số', color: '#8c8c8c' },
  { key: 'plannedNew', label: 'Dự kiến cấp mới', color: '#faad14' },
  { key: 'plannedChange', label: 'Dự kiến cấp đổi', color: '#fa8c16' },
  { key: 'waitCheck', label: 'Chờ kiểm tra', color: '#d4b106' },
  { key: 'waitApprove', label: 'Chờ phê duyệt', color: '#1677ff' },
  { key: 'resurvey', label: 'Cần khảo sát lại', color: '#c41d7f' },
  { key: 'noPlate', label: 'Chưa gắn biển', color: '#13c2c2' },
  { key: 'warning', label: 'Cảnh báo quy tắc', color: '#f5222d' },
]

const FILTER_KEYS = ['q', 'hamletId', 'streetId', 'numberStatus', 'reviewStage', 'plateStatus', 'source', 'positionType', 'kpi', 'createdFrom', 'createdTo', 'importBatchId'] as const

/** HS-01 Danh sách hồ sơ số nhà. */
export default function HousesPage() {
  const [sp, setSp] = useSearchParams()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message, modal } = App.useApp()
  const can = useAuth((s) => s.can)
  const { options, label } = useEnums()
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const [selected, setSelected] = React.useState<string[]>([])
  const [qText, setQText] = React.useState(sp.get('q') ?? '')

  const filters = Object.fromEntries(FILTER_KEYS.map((k) => [k, sp.get(k) ?? undefined])) as Record<(typeof FILTER_KEYS)[number], string | undefined>
  const page = Number(sp.get('page') ?? 1)
  const pageSize = Number(sp.get('pageSize') ?? 20)
  const sort = sp.get('sort') ?? undefined
  const order = sp.get('order') ?? undefined

  const set = (patch: Record<string, string | undefined | null>, resetPage = true) => {
    const n = new URLSearchParams(sp)
    Object.entries(patch).forEach(([k, v]) => (v === undefined || v === null || v === '' ? n.delete(k) : n.set(k, v)))
    if (resetPage) n.delete('page')
    setSp(n, { replace: true })
  }

  const params = clean({ ...filters, page, pageSize, sort, order })
  const list = useQuery({
    queryKey: ['houses', 'list', params],
    queryFn: async () => (await api.get<Paged<HouseRow>>('/houses', { params })).data,
    placeholderData: (p) => p,
  })
  const kpis = useQuery({
    queryKey: ['houses', 'kpis', clean({ q: filters.q, hamletId: filters.hamletId, streetId: filters.streetId })],
    queryFn: async () => (await api.get<Record<string, number>>('/houses/kpis', { params: clean({ q: filters.q, hamletId: filters.hamletId, streetId: filters.streetId }) })).data,
  })
  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['houses'] })
    setSelected([])
  }
  const review = useReview(refresh)

  const columns: ColumnsType<HouseRow> = [
    {
      key: 'houseCode',
      title: 'Mã định danh',
      dataIndex: 'houseCode',
      sorter: true,
      width: 130,
      fixed: 'left',
      render: (v, r) => <Link to={`/houses/${r.id}`}>{v}</Link>,
    },
    { key: 'currentNumber', title: 'Số nhà', dataIndex: 'currentNumber', sorter: true, width: 80, render: (v) => (v ? <b>{v}</b> : <Typography.Text type="secondary">—</Typography.Text>) },
    { key: 'street', title: 'Tuyến đường', dataIndex: 'street', sorter: true, width: 180 },
    { key: 'hamlet', title: 'Khu phố', dataIndex: 'hamlet', width: 100 },
    { key: 'newAddress', title: 'Địa chỉ mới', dataIndex: 'newAddress', ellipsis: true, width: 280 },
    { key: 'oldAddress', title: 'Địa chỉ cũ', dataIndex: 'oldAddress', ellipsis: true, width: 220 },
    { key: 'ownerName', title: 'Chủ hộ', dataIndex: 'ownerName', sorter: true, width: 170 },
    { key: 'ownerIdNumber', title: 'CCCD', dataIndex: 'ownerIdNumber', width: 130 },
    { key: 'ownerPhone', title: 'Điện thoại', dataIndex: 'ownerPhone', width: 120 },
    { key: 'numberStatus', title: 'Trạng thái số', width: 140, render: (_, r) => <StatusTag name={r.statusName} color={r.statusColor} /> },
    { key: 'reviewStage', title: 'Giai đoạn duyệt', width: 130, render: (_, r) => <ReviewTag stage={r.reviewStage} submitted={r.submittedAt} /> },
    {
      key: 'plateStatus',
      title: 'Biển số',
      width: 110,
      render: (_, r) => (r.plateStatus ? <Tag color={PLATE_COLORS[r.plateStatus]}>{label('PlateStatus', r.plateStatus)}</Tag> : <Typography.Text type="secondary">Chưa cấp</Typography.Text>),
    },
    { key: 'flags', title: 'Cờ', width: 150, render: (_, r) => <Flags resurvey={r.needsResurvey} warning={r.hasRuleWarning} reason={r.resurveyReason} /> },
    { key: 'positionType', title: 'Vị trí', width: 90, render: (_, r) => label('PositionType', r.positionType) },
    { key: 'side', title: 'Phía', width: 70, render: (_, r) => label('Parity', r.side) },
    { key: 'chainageM', title: 'Cách đầu tuyến', dataIndex: 'chainageM', sorter: true, width: 110, align: 'right', render: (v) => (v != null ? `${fmtNum(v)} m` : '') },
    { key: 'source', title: 'Nguồn gốc', width: 110, render: (_, r) => label('RecordSource', r.source) },
    { key: 'buildingType', title: 'Loại công trình', dataIndex: 'buildingType', width: 130 },
    { key: 'createdAt', title: 'Ngày tạo', dataIndex: 'createdAt', sorter: true, width: 140, render: fmtDateTime },
    { key: 'updatedAt', title: 'Cập nhật', dataIndex: 'updatedAt', sorter: true, width: 140, render: fmtDateTime },
  ]
  const { visible, picker, visibleKeys } = useColumnPicker('houses', columns)

  const onTable = (p: TablePaginationConfig, _f: unknown, s: SorterResult<HouseRow> | SorterResult<HouseRow>[]) => {
    const one = Array.isArray(s) ? s[0] : s
    set(
      {
        page: String(p.current ?? 1),
        pageSize: String(p.pageSize ?? 20),
        sort: one?.order ? String(one.columnKey ?? one.field) : undefined,
        order: one?.order === 'descend' ? 'desc' : one?.order ? 'asc' : undefined,
      },
      false,
    )
  }

  const bulk = async (key: string) => {
    if (!selected.length) return
    try {
      if (key === 'labels') await postDownload('/houses/qr-labels', { ids: selected }, 'tem-qr.pdf')
      else if (key === 'plates') await postDownload('/houses/plate-designs', { ids: selected }, 'mau-bien.pdf')
      else if (key === 'resurvey') {
        const reason = await askReason(modal, `Đánh dấu ${selected.length} nhà cần khảo sát lại`)
        if (!reason) return
        await api.post('/houses/mark-resurvey', { ids: selected, reason })
        message.success('Đã đánh dấu khảo sát lại và gửi thông báo cho cán bộ phụ trách')
        refresh()
      } else if (key === 'delete') {
        const reason = await askReason(modal, `Xóa ${selected.length} hồ sơ`, 'Lý do xóa (bắt buộc)')
        if (!reason) return
        const r = await api.post<{ deleted: number }>('/houses/delete', { ids: selected, reason })
        message.success(`Đã xóa ${r.data.deleted} hồ sơ`)
        refresh()
      } else if (key === 'map') nav(`/map?ids=${selected.slice(0, 200).join(',')}`)
      else await review(selected, key)
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const reviewItems = REVIEW_ACTIONS.filter((a) => can(...a.perms)).map((a) => ({ key: a.action, label: a.label, danger: a.danger }))
  const bulkItems = [
    ...reviewItems,
    { type: 'divider' as const },
    ...(can('house.mark_resurvey') ? [{ key: 'resurvey', label: 'Đánh dấu khảo sát lại' }] : []),
    ...(can('house.qr.print')
      ? [
          { key: 'labels', label: 'In tem QR', icon: <QrcodeOutlined /> },
          { key: 'plates', label: 'Xuất mẫu biển số nhà có QR', icon: <PrinterOutlined /> },
        ]
      : []),
    { key: 'map', label: 'Xem trên bản đồ', icon: <EnvironmentOutlined /> },
    ...(can('house.delete') ? [{ type: 'divider' as const }, { key: 'delete', label: 'Xóa hồ sơ', danger: true, icon: <DeleteOutlined /> }] : []),
  ]

  const exportParams = { ...clean({ ...filters, sort, order }), columns: visibleKeys.filter((k) => k !== 'flags').join(',') }

  return (
    <div>
      <PageHeader
        title="Hồ sơ số nhà"
        sub="Danh sách, tìm kiếm, lọc và thao tác hàng loạt (HS-01)"
        extra={
          <>
            {can('house.create') && (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/houses/new')}>
                Lập hồ sơ
              </Button>
            )}
            {can('house.export') && (
              <Dropdown
                menu={{
                  items: [
                    { key: 'xlsx', label: 'Xuất Excel (theo bộ lọc, cột đang chọn)' },
                    { key: 'geojson', label: 'Xuất GeoJSON lớp nhà (theo bộ lọc)' },
                  ],
                  onClick: async ({ key }) => {
                    try {
                      if (key === 'xlsx') await download('/houses/export', exportParams, 'ho-so.xlsx')
                      else await download('/houses/export.geojson', clean(filters), 'lop-nha.geojson')
                    } catch (e) {
                      message.error(errMsg(e))
                    }
                  },
                }}
              >
                <Button icon={<DownloadOutlined />}>
                  Xuất dữ liệu <DownOutlined />
                </Button>
              </Dropdown>
            )}
          </>
        }
      />

      <div className="ba-kpis">
        {KPIS.map((k) => {
          const v = kpis.data?.[k.key || 'total'] ?? 0
          const active = (filters.kpi ?? '') === k.key
          return (
            <div key={k.key || 'total'} className={'ba-kpi' + (active ? ' active' : '')} onClick={() => set({ kpi: k.key || undefined })} role="button" tabIndex={0}>
              <div style={{ fontSize: 12, opacity: 0.75 }}>{k.label}</div>
              <div style={{ fontSize: 22, fontWeight: 600, color: k.color }}>{fmtNum(v)}</div>
            </div>
          )
        })}
      </div>

      <Card size="small" style={{ marginBottom: 12 }}>
        <Space wrap>
          <Input.Search
            allowClear
            style={{ width: 320 }}
            placeholder="Mã, số nhà + tên đường, chủ hộ, CCCD, SĐT, địa chỉ"
            value={qText}
            onChange={(e) => setQText(e.target.value)}
            onSearch={(v) => set({ q: v.trim() || undefined })}
          />
          <Select allowClear placeholder="Khu phố" style={{ width: 140 }} value={filters.hamletId} onChange={(v) => set({ hamletId: v })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          <Select
            allowClear
            showSearch
            optionFilterProp="label"
            placeholder="Tuyến đường"
            style={{ width: 220 }}
            value={filters.streetId}
            onChange={(v) => set({ streetId: v })}
            options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
          />
          <Select allowClear placeholder="Trạng thái số" style={{ width: 160 }} value={filters.numberStatus} onChange={(v) => set({ numberStatus: v })} options={options('NumberStatus')} />
          <Select allowClear placeholder="Giai đoạn duyệt" style={{ width: 150 }} value={filters.reviewStage} onChange={(v) => set({ reviewStage: v })} options={options('ReviewStage')} />
          <Select allowClear placeholder="Biển số" style={{ width: 140 }} value={filters.plateStatus} onChange={(v) => set({ plateStatus: v })} options={options('PlateStatus')} />
          <Select allowClear placeholder="Nguồn gốc" style={{ width: 150 }} value={filters.source} onChange={(v) => set({ source: v })} options={options('RecordSource')} />
          <DatePicker.RangePicker
            format="DD/MM/YYYY"
            placeholder={['Tạo từ ngày', 'đến ngày']}
            value={filters.createdFrom ? [dayjs(filters.createdFrom), filters.createdTo ? dayjs(filters.createdTo) : null] : null}
            onChange={(v) => set({ createdFrom: v?.[0]?.startOf('day').toISOString(), createdTo: v?.[1]?.endOf('day').toISOString() })}
          />
          <Button
            onClick={() => {
              setQText('')
              setSp(new URLSearchParams(), { replace: true })
            }}
          >
            Xóa lọc
          </Button>
          <Tooltip title="Tải lại">
            <Button icon={<ReloadOutlined />} onClick={refresh} />
          </Tooltip>
          {picker}
        </Space>
      </Card>

      {selected.length > 0 && (
        <Card size="small" style={{ marginBottom: 8 }}>
          <Space wrap>
            <Badge count={selected.length} color="#0b5cab" overflowCount={9999} />
            <span>hồ sơ đã chọn</span>
            <Dropdown menu={{ items: bulkItems, onClick: ({ key }) => bulk(key) }}>
              <Button type="primary">
                Thao tác <DownOutlined />
              </Button>
            </Dropdown>
            <Button onClick={() => setSelected([])}>Bỏ chọn</Button>
          </Space>
        </Card>
      )}

      <Table<HouseRow>
        rowKey="id"
        size="small"
        loading={list.isFetching}
        dataSource={list.data?.items}
        columns={visible}
        scroll={{ x: 1400 }}
        sticky
        rowSelection={{ selectedRowKeys: selected, onChange: (k) => setSelected(k as string[]), preserveSelectedRowKeys: true }}
        onChange={onTable}
        onRow={(r) => ({ onDoubleClick: () => nav(`/houses/${r.id}`) })}
        pagination={{
          current: page,
          pageSize,
          total: list.data?.total,
          showSizeChanger: true,
          pageSizeOptions: [20, 50, 100, 200],
          showTotal: (t, [a, b]) => `${fmtNum(a)}–${fmtNum(b)} / ${fmtNum(t)} hồ sơ`,
        }}
      />
    </div>
  )
}
