// BS-01 cấp biển (mới / đổi / lại), BS-02 xác nhận gắn, BS-03 thu hồi / hủy, BS-04 vòng đời từng biển.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import {
  Alert, App, Button, Card, Checkbox, Descriptions, Drawer, Empty, Form, Input, Modal, Radio, Select, Space, Spin, Table, Tag, Timeline, Typography, Upload,
} from 'antd'
import type { ColumnsType } from 'antd/es/table'
import type { UploadFile } from 'antd/es/upload/interface'
import { CameraOutlined, DownloadOutlined, PlusOutlined, StopOutlined } from '@ant-design/icons'
import { api, clean, download, errMsg, type Paged } from '../../api/client'
import { PhotoPreview } from '../../components/AuthImage'
import { PageHeader } from '../../components/common'
import { fmtDateTime, fmtNum } from '../../lib/format'
import { useEnums, useHamlets, useStreetsLite } from '../../lib/meta'
import { useAuth } from '../../stores/auth'
import { askReason, PLATE_COLORS } from '../houses/houseShared'

interface PlateRow {
  id: string; plateNumber: string; issueType: string; status: string; issuedAt: string; installedAt?: string; notInstalledReason?: string; revokedAt?: string; revokeReason?: string
  houseId: string; houseCode: string; currentNumber?: string; street?: string; hamlet?: string; ownerName?: string; newAddress?: string; photoCount: number; installTaskId?: string
}
interface ListRes { total: number; items: PlateRow[]; byStatus: { status: string; count: number }[] }
interface PlateDetail {
  plate: PlateRow
  events: { id: string; from?: string; to: string; note?: string; byUserName?: string; at: string }[]
  photos: { id: string; photoType: string; takenAt?: string }[]
  siblings: { id: string; plateNumber: string; status: string; issueType: string; issuedAt: string }[]
}

export default function PlatesPage() {
  const { message, modal } = App.useApp()
  const enums = useEnums()
  const can = useAuth((s) => s.can)
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const [sp] = useSearchParams()
  const [f, setF] = React.useState<{ status?: string; hamletId?: string; streetId?: string; search?: string; page: number; pageSize: number }>({ page: 1, pageSize: 20, search: sp.get('q') ?? undefined, status: sp.get('status') ?? undefined })
  const q = useQuery({ queryKey: ['plates', f], queryFn: async () => (await api.get<ListRes>('/plates', { params: clean(f) })).data })
  const [openId, setOpenId] = React.useState<string | null>(null)
  const [issueOpen, setIssueOpen] = React.useState(false)
  const [install, setInstall] = React.useState<PlateRow | null>(null)
  const label = (s: string) => enums.label('PlateStatus', s)
  const counts = Object.fromEntries((q.data?.byStatus ?? []).map((b) => [b.status, b.count]))
  const allCount = Object.values(counts).reduce((a, b) => a + b, 0)

  const revoke = async (p: PlateRow, cancel: boolean) => {
    const reason = await askReason(modal, cancel ? `Hủy biển ${p.plateNumber}` : `Thu hồi biển ${p.plateNumber}`, 'Lý do (bắt buộc)')
    if (!reason) return
    try {
      await api.post(`/plates/${p.id}/revoke`, { reason, cancel })
      message.success(cancel ? 'Đã hủy biển' : 'Đã thu hồi biển')
      q.refetch()
    } catch (e) { message.error(errMsg(e)) }
  }

  const cols: ColumnsType<PlateRow> = [
    { title: 'Số biển', dataIndex: 'plateNumber', width: 140, render: (v, r) => <a onClick={() => setOpenId(r.id)}><b>{v}</b></a> },
    { title: 'Mã hồ sơ', dataIndex: 'houseCode', width: 140, render: (v, r) => <Link to={`/houses/${r.houseId}`}>{v}</Link> },
    { title: 'Địa chỉ', key: 'addr', ellipsis: true, render: (_, r) => r.newAddress ?? `${r.currentNumber ?? ''} ${r.street ?? ''}` },
    { title: 'Khu phố', dataIndex: 'hamlet', width: 110 },
    { title: 'Hình thức', dataIndex: 'issueType', width: 100, render: (v: string) => enums.label('PlateIssueType', v) },
    { title: 'Trạng thái', dataIndex: 'status', width: 140, render: (v: string, r) => <span title={r.notInstalledReason ?? r.revokeReason}><Tag color={PLATE_COLORS[v]}>{label(v)}</Tag></span> },
    { title: 'Ngày cấp', dataIndex: 'issuedAt', width: 140, render: (v: string) => fmtDateTime(v) },
    { title: 'Ngày gắn', dataIndex: 'installedAt', width: 140, render: (v?: string) => fmtDateTime(v) },
    {
      key: 'act', width: 190,
      render: (_, r) => (
        <Space size={4}>
          {can('plate.confirm_install') && (r.status === 'Issued' || r.status === 'NotInstalled') && <Button size="small" onClick={() => setInstall(r)}>Xác nhận gắn</Button>}
          {can('plate.revoke') && r.status !== 'Revoked' && <Button size="small" danger onClick={() => revoke(r, false)}>Thu hồi</Button>}
        </Space>
      ),
    },
  ]

  return (
    <>
      <PageHeader
        title="Biển số nhà"
        sub="Cấp mới, cấp đổi, cấp lại; xác nhận gắn kèm ảnh hiện trường; thu hồi, hủy; vòng đời từng biển"
        extra={
          <Space>
            <Button icon={<DownloadOutlined />} onClick={() => download('/plates/export.xlsx', clean(f), 'bien-so-nha.xlsx')}>Xuất Excel</Button>
            {can('plate.issue') && <Button type="primary" icon={<PlusOutlined />} onClick={() => setIssueOpen(true)}>Cấp biển</Button>}
          </Space>
        }
      />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Radio.Group value={f.status ?? ''} onChange={(e) => setF({ ...f, status: e.target.value || undefined, page: 1 })} buttonStyle="solid">
            <Radio.Button value="">Tất cả ({fmtNum(allCount)})</Radio.Button>
            {['Issued', 'Installed', 'NotInstalled', 'Revoked'].map((s) => <Radio.Button key={s} value={s}>{label(s)} ({fmtNum(counts[s] ?? 0)})</Radio.Button>)}
          </Radio.Group>
          <Input.Search allowClear placeholder="Số biển, mã hồ sơ, số nhà" defaultValue={f.search} style={{ width: 240 }} onSearch={(v) => setF({ ...f, search: v || undefined, page: 1 })} />
          <Select allowClear placeholder="Khu phố" style={{ width: 150 }} value={f.hamletId} onChange={(v) => setF({ ...f, hamletId: v, page: 1 })} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} />
          <Select allowClear showSearch optionFilterProp="label" placeholder="Tuyến" style={{ width: 220 }} value={f.streetId} onChange={(v) => setF({ ...f, streetId: v, page: 1 })} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
        </Space>
        <Table
          rowKey="id" size="middle" loading={q.isLoading} columns={cols} dataSource={q.data?.items} scroll={{ x: 1200 }}
          pagination={{ current: f.page, pageSize: f.pageSize, total: q.data?.total, showSizeChanger: true, showTotal: (t) => `${fmtNum(t)} biển`, onChange: (page, pageSize) => setF({ ...f, page, pageSize }) }}
        />
      </Card>
      {openId && <PlateDrawer id={openId} onClose={() => setOpenId(null)} onOpen={setOpenId} onInstall={(p) => setInstall(p)} onRevoke={revoke} />}
      {issueOpen && <IssueModal onClose={(ok) => { setIssueOpen(false); if (ok) q.refetch() }} />}
      {install && <InstallModal plate={install} onClose={(ok) => { setInstall(null); if (ok) q.refetch() }} />}
    </>
  )
}

/** BS-04 dòng thời gian một biển + các biển khác của cùng nhà. */
function PlateDrawer({ id, onClose, onOpen, onInstall, onRevoke }: { id: string; onClose: () => void; onOpen: (id: string) => void; onInstall: (p: PlateRow) => void; onRevoke: (p: PlateRow, cancel: boolean) => void }) {
  const enums = useEnums()
  const can = useAuth((s) => s.can)
  const q = useQuery({ queryKey: ['plate', id], queryFn: async () => (await api.get<PlateDetail>(`/plates/${id}`)).data })
  const d = q.data
  const label = (s?: string) => (s ? enums.label('PlateStatus', s) : '')
  return (
    <Drawer open width={560} onClose={onClose} title={d ? `Biển ${d.plate.plateNumber}` : 'Biển số'}
      extra={d && d.plate.status !== 'Revoked' && (
        <Space>
          {can('plate.confirm_install') && d.plate.status !== 'Installed' && <Button onClick={() => onInstall(d.plate)}>Xác nhận gắn</Button>}
          {can('plate.revoke') && <Button danger icon={<StopOutlined />} onClick={() => onRevoke(d.plate, true)}>Hủy biển</Button>}
        </Space>
      )}>
      {!d ? <Spin /> : (
        <>
          <Descriptions size="small" column={1} bordered items={[
            { label: 'Trạng thái', children: <Tag color={PLATE_COLORS[d.plate.status]}>{label(d.plate.status)}</Tag> },
            { label: 'Hình thức', children: enums.label('PlateIssueType', d.plate.issueType) },
            { label: 'Hồ sơ', children: <Link to={`/houses/${d.plate.houseId}`}>{d.plate.houseCode}</Link> },
            { label: 'Địa chỉ', children: d.plate.newAddress },
            { label: 'Chủ hộ', children: d.plate.ownerName },
            ...(d.plate.notInstalledReason ? [{ label: 'Lý do chưa gắn', children: d.plate.notInstalledReason }] : []),
            ...(d.plate.revokeReason ? [{ label: 'Lý do thu hồi', children: d.plate.revokeReason }] : []),
          ]} />
          <Typography.Title level={5} style={{ marginTop: 16 }}>Vòng đời</Typography.Title>
          <Timeline items={d.events.map((e) => ({
            color: e.to === 'Installed' ? 'green' : e.to === 'Revoked' ? 'gray' : e.to === 'NotInstalled' ? 'orange' : 'blue',
            children: <><b>{e.from ? `${label(e.from)} → ` : ''}{label(e.to)}</b> · {fmtDateTime(e.at)}<br /><Typography.Text type="secondary">{e.byUserName}</Typography.Text>{e.note && <div>{e.note}</div>}</>,
          }))} />
          <Typography.Title level={5}>Ảnh hiện trường</Typography.Title>
          {d.photos.length === 0 ? <Empty description="Chưa có ảnh" image={Empty.PRESENTED_IMAGE_SIMPLE} /> : <Space wrap>{d.photos.map((p) => <PhotoPreview key={p.id} id={p.id} width={150} height={112} />)}</Space>}
          {d.siblings.length > 0 && (
            <>
              <Typography.Title level={5} style={{ marginTop: 16 }}>Biển khác của nhà này</Typography.Title>
              {d.siblings.map((s) => (
                <div key={s.id}><a onClick={() => onOpen(s.id)}>{s.plateNumber}</a> · {enums.label('PlateIssueType', s.issueType)} · <Tag color={PLATE_COLORS[s.status]}>{label(s.status)}</Tag>{fmtDateTime(s.issuedAt)}</div>
              ))}
            </>
          )}
        </>
      )}
    </Drawer>
  )
}

interface HouseOpt { id: string; houseCode: string; currentNumber?: string; newAddress?: string; plateStatus?: string }

function IssueModal({ onClose }: { onClose: (ok: boolean) => void }) {
  const { message } = App.useApp()
  const enums = useEnums()
  const [form] = Form.useForm()
  const [search, setSearch] = React.useState('')
  const [busy, setBusy] = React.useState(false)
  const houses = useQuery({
    queryKey: ['houses', 'pick', search],
    queryFn: async () => (await api.get<Paged<HouseOpt>>('/houses', { params: { q: search, pageSize: 20 } })).data.items,
    enabled: search.length >= 1,
  })
  const houseId = Form.useWatch('houseId', form)
  const picked = houses.data?.find((h) => h.id === houseId)
  const save = async () => {
    const v = await form.validateFields()
    setBusy(true)
    try {
      const r = (await api.post<{ plateNumber: string; revoked: string[] }>('/plates', v)).data
      message.success(`Đã cấp biển ${r.plateNumber}${r.revoked.length ? `; thu hồi ${r.revoked.join(', ')}` : ''}`)
      onClose(true)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }
  return (
    <Modal open title="Cấp biển số nhà" okText="Cấp biển" confirmLoading={busy} onOk={save} onCancel={() => onClose(false)} destroyOnHidden>
      <Form form={form} layout="vertical" initialValues={{ issueType: 'New' }}>
        <Form.Item name="houseId" label="Hồ sơ nhà" rules={[{ required: true, message: 'Chọn hồ sơ' }]}>
          <Select showSearch filterOption={false} onSearch={setSearch} placeholder="Gõ mã hồ sơ, số nhà, chủ hộ…" loading={houses.isFetching} notFoundContent={search ? 'Không tìm thấy' : 'Nhập để tìm'}
            options={(houses.data ?? []).map((h) => ({ value: h.id, label: `${h.houseCode} – ${h.newAddress ?? h.currentNumber ?? ''}` }))} />
        </Form.Item>
        {picked?.plateStatus && picked.plateStatus !== 'Revoked' && <Alert type="info" showIcon style={{ marginBottom: 12 }} message={`Nhà đang có biển (${enums.label('PlateStatus', picked.plateStatus)}). Cấp đổi / cấp lại sẽ tự thu hồi biển cũ.`} />}
        <Form.Item name="issueType" label="Hình thức">
          <Radio.Group options={enums.options('PlateIssueType')} optionType="button" buttonStyle="solid" />
        </Form.Item>
        <Form.Item name="note" label="Ghi chú"><Input.TextArea rows={2} /></Form.Item>
      </Form>
    </Modal>
  )
}

/** BS-02: Đã gắn / Chưa gắn được (bắt buộc lý do) + ảnh hiện trường. */
export function InstallModal({ plate, taskId, onClose }: { plate: Pick<PlateRow, 'id' | 'plateNumber'>; taskId?: string; onClose: (ok: boolean) => void }) {
  const { message } = App.useApp()
  const [installed, setInstalled] = React.useState(true)
  const [reason, setReason] = React.useState('')
  const [files, setFiles] = React.useState<UploadFile[]>([])
  const [useGps, setUseGps] = React.useState(true)
  const [busy, setBusy] = React.useState(false)
  const save = async () => {
    if (!installed && !reason.trim()) return message.warning('Nhập lý do chưa gắn được')
    setBusy(true)
    try {
      const fd = new FormData()
      fd.append('installed', String(installed))
      if (!installed) fd.append('reason', reason.trim())
      if (taskId) fd.append('taskId', taskId)
      fd.append('clientId', crypto.randomUUID())
      if (files[0]?.originFileObj) fd.append('file', files[0].originFileObj)
      if (useGps && navigator.geolocation) {
        const pos = await new Promise<GeolocationPosition | null>((res) => navigator.geolocation.getCurrentPosition(res, () => res(null), { timeout: 8000 }))
        if (pos) { fd.append('lng', String(pos.coords.longitude)); fd.append('lat', String(pos.coords.latitude)) }
      }
      await api.post(`/plates/${plate.id}/install`, fd)
      message.success(installed ? 'Đã xác nhận gắn biển' : 'Đã ghi nhận chưa gắn được')
      onClose(true)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }
  return (
    <Modal open title={`Xác nhận gắn biển ${plate.plateNumber}`} okText="Lưu" confirmLoading={busy} onOk={save} onCancel={() => onClose(false)} destroyOnHidden>
      <Radio.Group value={installed} onChange={(e) => setInstalled(e.target.value)} optionType="button" buttonStyle="solid" style={{ marginBottom: 12 }}
        options={[{ value: true, label: 'Đã gắn' }, { value: false, label: 'Chưa gắn được' }]} />
      {!installed && <Input.TextArea rows={2} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Lý do (bắt buộc): chủ nhà vắng, tường không phù hợp…" style={{ marginBottom: 12 }} />}
      <Upload accept="image/*" listType="picture-card" maxCount={1} fileList={files} beforeUpload={() => false} onChange={({ fileList }) => setFiles(fileList)}>
        {files.length === 0 && <div><CameraOutlined /><div>Ảnh hiện trường</div></div>}
      </Upload>
      <Checkbox checked={useGps} onChange={(e) => setUseGps(e.target.checked)}>Ghi tọa độ vị trí hiện tại</Checkbox>
    </Modal>
  )
}
