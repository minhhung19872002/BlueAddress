// DM-06 Nhập dữ liệu ban đầu: tải tệp → ghép cột → kiểm tra → nhập → tệp lỗi / hoàn tác lô.
import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Alert, App, Button, Card, Col, Form, Input, Modal, Result, Row, Select, Space, Statistic, Steps, Switch, Table, Tag, Tooltip, Typography, Upload } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { DownloadOutlined, InboxOutlined, RollbackOutlined } from '@ant-design/icons'
import { api, download, errCode, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useHamlets } from '../../lib/meta'
import { fmtDateTime, fmtNum } from '../../lib/format'

interface Field { key: string; label: string; required: boolean }
interface UploadRes { id: string; fileName: string; columns: string[]; sheets: string[]; sheet?: string; total: number; sample: Record<string, string | null>[]; mapping: Record<string, string>; fields: Field[] }
interface Issue { field: string; level: 'error' | 'warning' | 'skip'; message: string }
interface RowRes { row: number; status: 'ok' | 'warning' | 'error' | 'skip'; issues: Issue[]; values: Record<string, string | null> }
interface ValidateRes { total: number; ok: number; warning: number; error: number; skip: number; unknownStreets: number; rows: RowRes[] }
interface CommitRes { id: string; imported: number; errors: number; skipped: number; warnings: number; hasErrorFile: boolean }
interface Batch { id: string; fileName: string; sheetName?: string; status: string; totalRows: number; importedRows: number; errorRows: number; warningRows: number; skippedRows: number; createdAt: string; importedAt?: string; importedByName?: string; undoneAt?: string; undoReason?: string; hasErrorFile: boolean }

const STATUS: Record<string, { color: string; label: string }> = {
  ok: { color: 'green', label: 'Hợp lệ' },
  warning: { color: 'gold', label: 'Cảnh báo' },
  error: { color: 'red', label: 'Lỗi' },
  skip: { color: 'default', label: 'Bỏ qua' },
}
const BATCH_STATUS: Record<string, { color: string; label: string }> = {
  Uploaded: { color: 'default', label: 'Đã tải lên' },
  Validated: { color: 'blue', label: 'Đã kiểm tra' },
  Imported: { color: 'green', label: 'Đã nhập' },
  Undone: { color: 'red', label: 'Đã hoàn tác' },
}
const LABEL_HIDDEN: Record<string, string> = { __lng: 'Kinh độ (từ hình học)', __lat: 'Vĩ độ (từ hình học)' }

export default function ImportPage() {
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const hamlets = useHamlets()
  const [step, setStep] = React.useState(0)
  const [file, setFile] = React.useState<File>()
  const [up, setUp] = React.useState<UploadRes>()
  const [mapping, setMapping] = React.useState<Record<string, string>>({})
  const [opts, setOpts] = React.useState({ defaultHamletId: undefined as string | undefined, skipDuplicates: true, allowUnknownStreet: true })
  const [val, setVal] = React.useState<ValidateRes>()
  const [done, setDone] = React.useState<CommitRes>()
  const [busy, setBusy] = React.useState(false)
  const [filter, setFilter] = React.useState<string>('problem')

  const batches = useQuery({ queryKey: ['imports'], queryFn: async () => (await api.get<Batch[]>('/imports')).data })

  const reset = () => { setStep(0); setFile(undefined); setUp(undefined); setVal(undefined); setDone(undefined); setMapping({}) }

  const doUpload = async (f: File, sheet?: string) => {
    setBusy(true)
    try {
      const fd = new FormData()
      fd.append('file', f)
      const r = (await api.post<UploadRes>('/imports', fd, { params: { sheet } })).data
      setFile(f); setUp(r); setMapping(r.mapping); setStep(1)
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }

  const doValidate = async () => {
    if (!up) return
    setBusy(true)
    try {
      const r = (await api.post<ValidateRes>(`/imports/${up.id}/validate`, { mapping, options: opts })).data
      setVal(r); setStep(2); setFilter(r.error + r.warning + r.skip > 0 ? 'problem' : 'all')
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }

  const doCommit = async () => {
    if (!up || !val) return
    setBusy(true)
    try {
      const r = (await api.post<CommitRes>(`/imports/${up.id}/commit`)).data
      setDone(r); setStep(3)
      qc.invalidateQueries({ queryKey: ['imports'] }); qc.invalidateQueries({ queryKey: ['houses'] })
    } catch (e) { message.error(errMsg(e)) } finally { setBusy(false) }
  }

  const undo = (b: { id: string; fileName: string }) => {
    let reason = ''
    const run = async (force: boolean) => {
      try {
        const r = (await api.post<{ removed: number }>(`/imports/${b.id}/undo`, { reason, force })).data
        message.success(`Đã hoàn tác, xóa ${fmtNum(r.removed)} hồ sơ`)
        qc.invalidateQueries({ queryKey: ['imports'] }); qc.invalidateQueries({ queryKey: ['houses'] })
      } catch (e) {
        if (errCode(e) === 'IMPORT_UNDO_TOUCHED') modal.confirm({ title: 'Có hồ sơ đã được chỉnh sửa', content: errMsg(e), okText: 'Vẫn hoàn tác', okButtonProps: { danger: true }, onOk: () => run(true) })
        else message.error(errMsg(e))
      }
    }
    modal.confirm({
      title: `Hoàn tác lô nhập "${b.fileName}"?`,
      content: (<Space direction="vertical" style={{ width: '100%' }}><span>Mọi hồ sơ được tạo từ lô này sẽ bị xóa (xóa mềm, có ghi nhật ký).</span><Input.TextArea rows={2} placeholder="Lý do hoàn tác (bắt buộc)" onChange={(e) => (reason = e.target.value)} /></Space>),
      okText: 'Hoàn tác', okButtonProps: { danger: true },
      onOk: async () => { if (!reason.trim()) { message.warning('Phải nhập lý do'); throw new Error('reason') } await run(false) },
    })
  }

  const fieldLabel = (k: string) => up?.fields.find((f) => f.key === k)?.label ?? k
  const colLabel = (c: string) => LABEL_HIDDEN[c] ?? c

  const sampleCols: ColumnsType<Record<string, string | null>> = (up?.columns ?? []).map((c) => ({ title: colLabel(c), dataIndex: c, key: c, ellipsis: true, width: 140 }))

  const shownRows = (val?.rows ?? []).filter((r) => filter === 'all' || (filter === 'problem' ? r.status !== 'ok' : r.status === filter))
  const rowCols: ColumnsType<RowRes> = [
    { title: 'Dòng', dataIndex: 'row', width: 70 },
    { title: 'Kết quả', dataIndex: 'status', width: 100, render: (s: string) => <Tag color={STATUS[s].color}>{STATUS[s].label}</Tag> },
    { title: 'Khu phố', key: 'h', width: 120, render: (_, r) => r.values.hamlet ?? (r.values.hamletId ? hamlets.find((h) => h.id === r.values.hamletId)?.name : '') },
    { title: 'Tuyến', key: 's', width: 170, render: (_, r) => r.values.streetName ?? r.values.street },
    { title: 'Số nhà', key: 'n', width: 90, render: (_, r) => r.values.currentNumber },
    { title: 'Chủ hộ', key: 'o', width: 160, render: (_, r) => r.values.ownerName },
    {
      title: 'Ghi chú kiểm tra', key: 'i',
      render: (_, r) => (
        <Space direction="vertical" size={0}>
          {r.issues.map((i, k) => (<Typography.Text key={k} type={i.level === 'error' ? 'danger' : i.level === 'warning' ? 'warning' : 'secondary'}>• {fieldLabel(i.field)}: {i.message}</Typography.Text>))}
        </Space>
      ),
    },
  ]

  const batchCols: ColumnsType<Batch> = [
    { title: 'Tệp', dataIndex: 'fileName', render: (v, b) => <span>{v}{b.sheetName ? <Typography.Text type="secondary"> · {b.sheetName}</Typography.Text> : null}</span> },
    { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (s: string, b) => <Tooltip title={b.undoReason}><Tag color={BATCH_STATUS[s]?.color}>{BATCH_STATUS[s]?.label ?? s}</Tag></Tooltip> },
    { title: 'Tổng dòng', dataIndex: 'totalRows', width: 100, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Đã nhập', dataIndex: 'importedRows', width: 90, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Lỗi', dataIndex: 'errorRows', width: 70, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Bỏ qua', dataIndex: 'skippedRows', width: 80, align: 'right', render: (v: number) => fmtNum(v) },
    { title: 'Người nhập', dataIndex: 'importedByName', width: 150 },
    { title: 'Thời gian', dataIndex: 'createdAt', width: 140, render: fmtDateTime },
    {
      title: '', key: 'a', width: 200, render: (_, b) => (
        <Space>
          {b.status === 'Imported' && <Link to={`/houses?importBatchId=${b.id}`}>Xem hồ sơ</Link>}
          {b.hasErrorFile && <Button size="small" icon={<DownloadOutlined />} onClick={() => download(`/imports/${b.id}/errors.xlsx`, undefined, 'loi-nhap.xlsx')}>Tệp lỗi</Button>}
          {b.status === 'Imported' && <Button size="small" danger icon={<RollbackOutlined />} onClick={() => undo(b)}>Hoàn tác</Button>}
        </Space>
      ),
    },
  ]

  return (
    <>
      <PageHeader title="Nhập dữ liệu ban đầu" sub="Nhập hồ sơ số nhà từ tệp Excel (.xlsx), CSV hoặc GeoJSON hiện có của phường"
        extra={<Button icon={<DownloadOutlined />} onClick={() => download('/imports/template.xlsx', undefined, 'mau-nhap-ho-so-so-nha.xlsx')}>Tải tệp mẫu</Button>} />
      <Card>
        <Steps current={step} style={{ marginBottom: 24 }} items={[{ title: 'Tải tệp' }, { title: 'Ghép cột' }, { title: 'Kiểm tra' }, { title: 'Hoàn tất' }]} />

        {step === 0 && (
          <Upload.Dragger accept=".xlsx,.xlsm,.csv,.txt,.geojson,.json" showUploadList={false} disabled={busy} beforeUpload={(f) => { doUpload(f); return false }}>
            <p className="ant-upload-drag-icon"><InboxOutlined /></p>
            <p className="ant-upload-text">{busy ? 'Đang đọc tệp…' : 'Kéo thả hoặc bấm để chọn tệp'}</p>
            <p className="ant-upload-hint">Excel .xlsx (tự nhận dòng tiêu đề), CSV (UTF-8 hoặc Windows-1258, tự nhận dấu phân cách), GeoJSON (điểm hoặc vùng → lấy tâm). Tối đa 100.000 dòng.</p>
          </Upload.Dragger>
        )}

        {step === 1 && up && (
          <Space direction="vertical" size="large" style={{ width: '100%' }}>
            <Alert type="info" showIcon message={<>Tệp <b>{up.fileName}</b>: {fmtNum(up.total)} dòng, {up.columns.length} cột. Hệ thống đã tự ghép {Object.keys(up.mapping).length} cột — kiểm tra và chỉnh lại nếu cần.</>} />
            {up.sheets.length > 1 && (
              <Space>Trang tính: <Select value={up.sheet} style={{ width: 240 }} options={up.sheets.map((s) => ({ value: s, label: s }))} onChange={(s) => file && doUpload(file, s)} /></Space>
            )}
            <Row gutter={[16, 8]}>
              {up.fields.map((f) => (
                <Col xs={24} md={12} xl={8} key={f.key}>
                  <Form.Item label={<span>{f.label}{f.required && <Typography.Text type="danger"> *</Typography.Text>}</span>} style={{ marginBottom: 4 }} labelCol={{ span: 10 }}>
                    <Select allowClear placeholder="— Không nhập —" value={mapping[f.key]} options={up.columns.map((c) => ({ value: c, label: colLabel(c) }))}
                      onChange={(v) => setMapping((m) => { const n = { ...m }; if (v) n[f.key] = v; else delete n[f.key]; return n })} />
                  </Form.Item>
                </Col>
              ))}
            </Row>
            <Card size="small" title="Tùy chọn">
              <Space wrap size="large">
                <Space>Khu phố mặc định (khi dòng không có khu phố và tọa độ):
                  <Select allowClear style={{ width: 200 }} value={opts.defaultHamletId} options={hamlets.map((h) => ({ value: h.id, label: h.name }))} onChange={(v) => setOpts({ ...opts, defaultHamletId: v })} />
                </Space>
                <Space><Switch checked={opts.skipDuplicates} onChange={(v) => setOpts({ ...opts, skipDuplicates: v })} />Bỏ qua số nhà đã có trong hệ thống</Space>
                <Space><Switch checked={opts.allowUnknownStreet} onChange={(v) => setOpts({ ...opts, allowUnknownStreet: v })} />Cho phép tên đường chưa có (đối soát sau)</Space>
              </Space>
            </Card>
            <Typography.Title level={5}>20 dòng đầu</Typography.Title>
            <Table size="small" rowKey={(_, i) => String(i)} columns={sampleCols} dataSource={up.sample} pagination={false} scroll={{ x: 'max-content' }} />
            <Space><Button onClick={reset}>Chọn tệp khác</Button><Button type="primary" loading={busy} disabled={!mapping.street} onClick={doValidate}>Kiểm tra dữ liệu</Button></Space>
          </Space>
        )}

        {step === 2 && val && (
          <Space direction="vertical" size="large" style={{ width: '100%' }}>
            <Row gutter={16}>
              <Col span={4}><Statistic title="Tổng số dòng" value={val.total} formatter={(v) => fmtNum(Number(v))} /></Col>
              <Col span={4}><Statistic title="Hợp lệ" value={val.ok} valueStyle={{ color: '#389e0d' }} formatter={(v) => fmtNum(Number(v))} /></Col>
              <Col span={4}><Statistic title="Cảnh báo (vẫn nhập)" value={val.warning} valueStyle={{ color: '#d48806' }} formatter={(v) => fmtNum(Number(v))} /></Col>
              <Col span={4}><Statistic title="Bỏ qua (trùng)" value={val.skip} formatter={(v) => fmtNum(Number(v))} /></Col>
              <Col span={4}><Statistic title="Lỗi (không nhập)" value={val.error} valueStyle={{ color: '#cf1322' }} formatter={(v) => fmtNum(Number(v))} /></Col>
              <Col span={4}><Statistic title="Tên đường chưa khớp" value={val.unknownStreets} formatter={(v) => fmtNum(Number(v))} /></Col>
            </Row>
            <Select value={filter} onChange={setFilter} style={{ width: 240 }} options={[{ value: 'problem', label: 'Dòng có vấn đề' }, { value: 'error', label: 'Chỉ dòng lỗi' }, { value: 'warning', label: 'Chỉ dòng cảnh báo' }, { value: 'skip', label: 'Dòng bỏ qua' }, { value: 'all', label: 'Tất cả (mẫu)' }]} />
            <Table size="small" rowKey="row" columns={rowCols} dataSource={shownRows} pagination={{ pageSize: 50, showSizeChanger: false }} />
            <Space>
              <Button onClick={() => setStep(1)}>Quay lại ghép cột</Button>
              <Button type="primary" loading={busy} disabled={val.ok + val.warning === 0}
                onClick={() => Modal.confirm({ title: `Nhập ${fmtNum(val.ok + val.warning)} hồ sơ?`, content: val.error + val.skip > 0 ? `${fmtNum(val.error + val.skip)} dòng lỗi/bỏ qua sẽ được ghi ra tệp lỗi để sửa và nhập lại.` : undefined, okText: 'Nhập', onOk: doCommit })}>
                Nhập {fmtNum(val.ok + val.warning)} hồ sơ
              </Button>
            </Space>
          </Space>
        )}

        {step === 3 && done && (
          <Result status="success" title={`Đã nhập ${fmtNum(done.imported)} hồ sơ`}
            subTitle={`${fmtNum(done.warnings)} dòng có cảnh báo · ${fmtNum(done.errors)} dòng lỗi · ${fmtNum(done.skipped)} dòng bỏ qua`}
            extra={[
              <Link key="v" to={`/houses?importBatchId=${done.id}`}><Button type="primary">Xem hồ sơ vừa nhập</Button></Link>,
              done.hasErrorFile && <Button key="e" icon={<DownloadOutlined />} onClick={() => download(`/imports/${done.id}/errors.xlsx`, undefined, 'loi-nhap.xlsx')}>Tải tệp lỗi</Button>,
              <Link key="r" to="/street-reconcile"><Button>Đối soát tên đường</Button></Link>,
              <Button key="n" onClick={reset}>Nhập tệp khác</Button>,
            ]} />
        )}
      </Card>

      <Card title="Lịch sử nhập" style={{ marginTop: 16 }}>
        <Table size="small" rowKey="id" loading={batches.isLoading} columns={batchCols} dataSource={batches.data} pagination={{ pageSize: 10 }} />
      </Card>
    </>
  )
}
