import { Alert, App, Button, Card, Descriptions, Dropdown, Input, Modal, Popconfirm, Progress, Space, Table, Tag, Tooltip, Typography } from 'antd'
import { CloudDownloadOutlined, DeleteOutlined, ExperimentOutlined, HistoryOutlined, SaveOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import React from 'react'
import { api, download, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDateTime, fmtNum } from '../../lib/format'

interface Backup {
  id: string
  kind: string
  status: string
  startedAt: string
  finishedAt?: string
  sizeBytes: number
  path?: string
  message?: string
  lastRestoreTestAt?: string
  lastRestoreTestResult?: string
  hasDb: boolean
  hasFiles: boolean
}
interface Overview { items: Backup[]; dir: string; diskFreeBytes?: number; diskTotalBytes?: number; keepDaily: number; keepWeekly: number; schedule: string }
interface Prepared { token: string; expiresAt: string; confirmText: string; summary: string }

const KIND: Record<string, { label: string; color: string }> = {
  Daily: { label: 'Hằng ngày', color: 'blue' },
  Weekly: { label: 'Hằng tuần', color: 'geekblue' },
  Manual: { label: 'Thủ công', color: 'purple' },
  PreRestore: { label: 'Trước phục hồi', color: 'orange' },
  DemoBaseline: { label: 'Dữ liệu demo gốc', color: 'cyan' },
}
const STATUS: Record<string, { label: string; color: string }> = {
  Running: { label: 'Đang chạy', color: 'processing' },
  Succeeded: { label: 'Thành công', color: 'success' },
  Failed: { label: 'Lỗi', color: 'error' },
}
const size = (b: number) => (b >= 1073741824 ? `${fmtNum(b / 1073741824, 2)} GB` : `${fmtNum(b / 1048576, 1)} MB`)

/** §17.5 Sao lưu, phục hồi: danh sách, sao lưu ngay, tải về, phục hồi xác nhận 2 bước, thử nghiệm phục hồi. */
export default function BackupsPage() {
  const { message, modal } = App.useApp()
  const q = useQuery({ queryKey: ['backups'], queryFn: async () => (await api.get<Overview>('/backups')).data })
  const [busy, setBusy] = React.useState<string | null>(null)
  const [restore, setRestore] = React.useState<{ b: Backup; p: Prepared } | null>(null)
  const [confirm, setConfirm] = React.useState('')

  const run = async (key: string, fn: () => Promise<unknown>, ok?: string) => {
    setBusy(key)
    try {
      await fn()
      if (ok) message.success(ok)
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(null)
      q.refetch()
    }
  }

  const backupNow = () => run('backup', async () => {
    const r = (await api.post<Backup>('/backups')).data
    if (r.status !== 'Succeeded') throw new Error(r.message ?? 'Sao lưu không thành công')
  }, 'Đã sao lưu xong')

  // Step 1: get a confirmation token; step 2 happens in the modal (type the backup name).
  const prepare = (b: Backup) => run('prep' + b.id, async () => {
    const p = (await api.post<Prepared>(`/backups/${b.id}/restore/prepare`)).data
    setConfirm('')
    setRestore({ b, p })
  })

  const doRestore = async () => {
    if (!restore) return
    setBusy('restore')
    try {
      const r = (await api.post<{ message: string }>(`/backups/${restore.b.id}/restore`, { token: restore.p.token, confirmText: confirm })).data
      setRestore(null)
      modal.success({ title: 'Phục hồi thành công', content: `${r.message}. Vui lòng tải lại trang; phiên đăng nhập có thể cần đăng nhập lại.`, onOk: () => window.location.reload() })
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(null)
      q.refetch()
    }
  }

  const o = q.data
  const usedPct = o?.diskTotalBytes && o.diskFreeBytes !== undefined ? Math.round(100 * (1 - o.diskFreeBytes / o.diskTotalBytes)) : undefined
  const lastTest = o?.items.find((b) => b.lastRestoreTestAt)

  return (
    <>
      <PageHeader
        title="Sao lưu, phục hồi"
        sub={`Tự động sao lưu CSDL (pg_dump) và tệp đính kèm (MinIO) lúc 01:00 hằng ngày; giữ ${o?.keepDaily ?? 14} bản ngày, ${o?.keepWeekly ?? 8} bản tuần. Thử nghiệm phục hồi tự động mỗi Chủ nhật.`}
        extra={
          <Space>
            <Button icon={<ExperimentOutlined />} loading={busy === 'test'} onClick={() => run('test', () => api.post('/backups/restore-test'), 'Đã chạy thử nghiệm phục hồi')}>Thử nghiệm phục hồi</Button>
            <Button type="primary" icon={<SaveOutlined />} loading={busy === 'backup'} onClick={backupNow}>Sao lưu ngay</Button>
          </Space>
        }
      />
      <Card style={{ marginBottom: 16 }} loading={q.isLoading}>
        <Descriptions column={{ xs: 1, md: 3 }} size="small">
          <Descriptions.Item label="Thư mục lưu">{o?.dir}</Descriptions.Item>
          <Descriptions.Item label="Dung lượng đĩa">
            {usedPct !== undefined ? (
              <Space>
                <Progress percent={usedPct} size="small" style={{ width: 120 }} status={usedPct > 90 ? 'exception' : 'normal'} />
                <span>còn {size(o!.diskFreeBytes!)}</span>
              </Space>
            ) : '—'}
          </Descriptions.Item>
          <Descriptions.Item label="Thử nghiệm phục hồi gần nhất">
            {lastTest ? <Tooltip title={lastTest.lastRestoreTestResult}><Tag color={lastTest.lastRestoreTestResult?.startsWith('Thành công') ? 'success' : 'error'}>{fmtDateTime(lastTest.lastRestoreTestAt)}</Tag></Tooltip> : 'Chưa chạy'}
          </Descriptions.Item>
        </Descriptions>
        {lastTest?.lastRestoreTestResult && <Typography.Text type="secondary">{lastTest.lastRestoreTestResult}</Typography.Text>}
      </Card>
      <Card>
        <Table<Backup>
          rowKey="id" loading={q.isLoading} dataSource={o?.items ?? []} pagination={{ pageSize: 20, hideOnSinglePage: true }}
          columns={[
            { title: 'Bản sao lưu', dataIndex: 'path', render: (v, r) => <Space direction="vertical" size={0}><Typography.Text strong copyable={!!v}>{v}</Typography.Text><Typography.Text type="secondary">{r.message}</Typography.Text></Space> },
            { title: 'Loại', dataIndex: 'kind', width: 140, render: (v) => <Tag color={KIND[v]?.color}>{KIND[v]?.label ?? v}</Tag> },
            { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (v) => <Tag color={STATUS[v]?.color}>{STATUS[v]?.label ?? v}</Tag> },
            { title: 'Thời điểm', dataIndex: 'startedAt', width: 150, render: fmtDateTime },
            { title: 'Dung lượng', dataIndex: 'sizeBytes', width: 110, align: 'right', render: (v) => (v ? size(v) : '') },
            { title: 'Thử phục hồi', dataIndex: 'lastRestoreTestResult', width: 120, render: (v: string | undefined, r) => v ? <Tooltip title={v}><Tag color={v.startsWith('Thành công') ? 'success' : 'error'}>{fmtDateTime(r.lastRestoreTestAt).slice(0, 10)}</Tag></Tooltip> : '' },
            {
              title: '', key: 'a', width: 250, align: 'right',
              render: (_, r) => r.status === 'Succeeded' && (
                <Space>
                  <Dropdown menu={{
                    items: [
                      { key: 'db', label: 'CSDL (db.dump)', disabled: !r.hasDb },
                      { key: 'files', label: 'Tệp đính kèm (files.zip)', disabled: !r.hasFiles },
                      { key: 'manifest', label: 'Thông tin (manifest.json)' },
                    ],
                    onClick: ({ key }) => download(`/backups/${r.id}/download`, { part: key }).catch((e) => message.error(errMsg(e))),
                  }}>
                    <Button size="small" icon={<CloudDownloadOutlined />}>Tải về</Button>
                  </Dropdown>
                  <Button size="small" danger icon={<HistoryOutlined />} loading={busy === 'prep' + r.id} disabled={!r.hasDb} onClick={() => prepare(r)}>Phục hồi</Button>
                  <Popconfirm title="Xóa bản sao lưu này?" onConfirm={() => run('del' + r.id, () => api.delete(`/backups/${r.id}`), 'Đã xóa')}>
                    <Button size="small" type="text" danger icon={<DeleteOutlined />} />
                  </Popconfirm>
                </Space>
              ),
            },
          ]}
        />
      </Card>

      <Modal
        open={!!restore}
        title="Xác nhận phục hồi dữ liệu (bước 2/2)"
        okText="Phục hồi"
        okButtonProps={{ danger: true, disabled: confirm.trim() !== restore?.p.confirmText, loading: busy === 'restore' }}
        cancelText="Hủy"
        onOk={doRestore}
        onCancel={() => setRestore(null)}
        destroyOnHidden
      >
        <Alert type="warning" showIcon message="Thao tác không thể hoàn tác trực tiếp" description={restore?.p.summary} style={{ marginBottom: 12 }} />
        <Typography.Paragraph>
          Gõ chính xác tên bản sao lưu <Typography.Text code copyable>{restore?.p.confirmText}</Typography.Text> để xác nhận
          (mã xác nhận hết hạn lúc {restore && fmtDateTime(restore.p.expiresAt).slice(11)}).
        </Typography.Paragraph>
        <Input value={confirm} onChange={(e) => setConfirm(e.target.value)} placeholder="Tên bản sao lưu" autoFocus />
      </Modal>
    </>
  )
}
