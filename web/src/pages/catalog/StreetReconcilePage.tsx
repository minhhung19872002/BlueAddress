// DM-03 Đối soát tên đường: tên đường thô (từ tệp nhập / khảo sát) chưa khớp danh mục → gán vào tuyến, lưu làm tên khác (alias).
import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { App, Button, Card, Empty, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useStreetsLite } from '../../lib/meta'
import { fmtNum } from '../../lib/format'

interface Unmatched { key: string; names: string[]; count: number; suggestions: { id: string; name: string; score: number }[] }

export default function StreetReconcilePage() {
  const { message } = App.useApp()
  const qc = useQueryClient()
  const streets = useStreetsLite()
  const list = useQuery({ queryKey: ['unmatched-streets'], queryFn: async () => (await api.get<Unmatched[]>('/imports/unmatched-streets')).data })
  const [pick, setPick] = React.useState<Record<string, string>>({})
  const [busy, setBusy] = React.useState<string>()

  const apply = async (u: Unmatched, streetId: string) => {
    setBusy(u.key)
    try {
      const r = (await api.post<{ updated: number }>('/imports/reconcile-streets', { names: u.names, streetId })).data
      message.success(`Đã gán ${fmtNum(r.updated)} hồ sơ vào tuyến; tên "${u.names.join('", "')}" được lưu làm tên khác của tuyến`)
      qc.invalidateQueries({ queryKey: ['unmatched-streets'] }); qc.invalidateQueries({ queryKey: ['streets'] }); qc.invalidateQueries({ queryKey: ['houses'] })
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(undefined) }
  }

  const cols: ColumnsType<Unmatched> = [
    { title: 'Tên trong dữ liệu', key: 'n', render: (_, u) => <Space wrap>{u.names.map((n) => <Tag key={n}>{n}</Tag>)}</Space> },
    { title: 'Số hồ sơ', dataIndex: 'count', width: 100, align: 'right', render: (v: number, u) => <Link to={`/houses?q=${encodeURIComponent(u.names[0])}`}>{fmtNum(v)}</Link> },
    {
      title: 'Gợi ý', key: 's', width: 320,
      render: (_, u) => u.suggestions.length === 0 ? <Typography.Text type="secondary">Không có tuyến gần giống</Typography.Text> : (
        <Space wrap>{u.suggestions.map((s) => (
          <Button key={s.id} size="small" loading={busy === u.key} onClick={() => apply(u, s.id)}>{s.name} <Typography.Text type="secondary">({Math.round(s.score * 100)}%)</Typography.Text></Button>
        ))}</Space>
      ),
    },
    {
      title: 'Hoặc chọn tuyến', key: 'p', width: 340,
      render: (_, u) => (
        <Space.Compact style={{ width: '100%' }}>
          <Select showSearch optionFilterProp="label" placeholder="Chọn tuyến trong danh mục" style={{ width: '100%' }} value={pick[u.key]}
            options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} onChange={(v) => setPick({ ...pick, [u.key]: v })} />
          <Button type="primary" disabled={!pick[u.key]} loading={busy === u.key} onClick={() => apply(u, pick[u.key])}>Gán</Button>
        </Space.Compact>
      ),
    },
  ]

  return (
    <>
      <PageHeader title="Đối soát tên đường" sub="Tên đường trong dữ liệu nhập chưa khớp danh mục. Gán vào tuyến đúng — tên cũ được lưu làm tên khác để lần sau tự khớp." />
      <Card>
        <Table rowKey="key" loading={list.isLoading} columns={cols} dataSource={list.data} locale={{ emptyText: <Empty description="Mọi hồ sơ đều đã khớp tuyến trong danh mục" /> }} pagination={{ pageSize: 30 }} />
        <Typography.Paragraph type="secondary" style={{ marginTop: 8 }}>
          Chưa có tuyến phù hợp? Thêm ở <Link to="/streets">Danh mục đường, hẻm</Link> hoặc nhập từ OpenStreetMap bằng công cụ <code>tools/osm-streets-import</code>.
        </Typography.Paragraph>
      </Card>
    </>
  )
}
