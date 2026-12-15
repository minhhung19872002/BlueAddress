// HC-02 xử lý hồ sơ theo 8 bước (người xử lý + thời hạn từng bước, từ chối, mở lại), HC-03 liên kết hồ sơ số nhà, đính kèm, ghi chú, lịch sử;
// giấy chứng nhận số nhà + ký số (tải lên bản ký USB token, ký từ xa, ký giả lập) và kiểm tra chữ ký.
import React from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import {
  Alert, App, Button, Card, Col, Descriptions, Dropdown, Empty, Form, Input, List, Result, Row, Select, Space, Spin, Steps, Tag, Timeline, Typography, Upload,
} from 'antd'
import {
  CheckOutlined, CloseCircleOutlined, DeleteOutlined, DownloadOutlined, EditOutlined, FilePdfOutlined, LinkOutlined, PaperClipOutlined, PlusOutlined, PrinterOutlined,
  RedoOutlined, SafetyCertificateOutlined, UploadOutlined, UserSwitchOutlined,
} from '@ant-design/icons'
import { api, download, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDate, fmtDateTime } from '../../lib/format'
import { useEnums } from '../../lib/meta'
import { useAuth } from '../../stores/auth'
import { askReason } from '../houses/houseShared'
import { DueTag, HousePicker, STATUS_COLORS, STEP_FLOW, useHandlers } from './dossierShared'

interface StepRec { id: string; step: string; assigneeUserId?: string; assigneeName?: string; startedAt: string; dueAt: string; completedAt?: string; note?: string; isOverdue: boolean; state: string }
interface Detail {
  id: string; dossierNo: string; requestType: string; channel: string; applicantName: string; applicantIdNumber?: string; applicantPhone?: string; applicantAddress?: string; content?: string
  currentStep: string; status: string; receivedAt: string; dueDate: string; completedAt?: string; result?: string; rejectReason?: string; trackingCode: string; currentAssigneeId?: string; currentAssignee?: string
  certificateNo?: string; hasCertificate: boolean; signed: boolean; signedAt?: string; signedBy?: string; signatureProvider?: string; overdue: boolean
  steps: StepRec[]; skippable: string[]
  house?: { id: string; houseCode: string; currentNumber?: string; newAddress?: string; oldAddress?: string; numberStatus: string; reviewStage: string; plateStatus?: string; ownerName?: string; street?: string; hamlet?: string }
  attachments: { id: string; fileName: string; docType: string; stepId?: string; uploadedAt: string; size: number; by?: string }[]
  notes: { id: string; content: string; byUserName?: string; at: string }[]
  surveyTask?: { id: string; status: string; assignee: string; dueDate?: string }
}
interface Verify { hasSignature: boolean; isValid: boolean; signer?: string; signedAt?: string; message: string }

const STEP_PERM: Record<string, string> = { Assign: 'dossier.assign', ApproveNumber: 'dossier.approve' }
const DOC_TYPES = ['Đơn đề nghị', 'Giấy tờ nhà, đất', 'CCCD / giấy tờ tùy thân', 'Biên bản khảo sát', 'Sơ đồ vị trí', 'Văn bản trả lời', 'Khác']

async function openPdf(url: string, params?: Record<string, unknown>) {
  const r = await api.get(url, { params, responseType: 'blob' })
  const u = URL.createObjectURL(new Blob([r.data], { type: 'application/pdf' }))
  window.open(u, '_blank', 'noopener')
  setTimeout(() => URL.revokeObjectURL(u), 60_000)
}

export default function DossierDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const { message, modal } = App.useApp()
  const enums = useEnums()
  const me = useAuth((s) => s.me)
  const can = useAuth((s) => s.can)
  const q = useQuery({ queryKey: ['dossier', id], queryFn: async () => (await api.get<Detail>(`/dossiers/${id}`)).data })
  const d = q.data
  const verify = useQuery({ queryKey: ['dossier', id, 'signature'], queryFn: async () => (await api.get<Verify>(`/dossiers/${id}/signature`)).data, enabled: !!d?.signed })
  const processors = useHandlers('dossier.process', !!d)
  const approvers = useHandlers('dossier.approve', !!d && d.currentStep === 'IssuePlate')
  const surveyors = useHandlers('survey.task.execute', !!d && d.currentStep === 'Survey')
  const [form] = Form.useForm()
  const [busy, setBusy] = React.useState<string | null>(null)
  const [linkId, setLinkId] = React.useState<string>()
  const [noteText, setNoteText] = React.useState('')
  const [docType, setDocType] = React.useState(DOC_TYPES[0])

  const run = async (key: string, fn: () => Promise<unknown>, ok?: string) => {
    setBusy(key)
    try {
      await fn()
      if (ok) message.success(ok)
      await q.refetch()
      if (key.startsWith('sign') || key === 'upload' || key === 'cert') verify.refetch()
    } catch (e) {
      message.error(errMsg(e))
    } finally {
      setBusy(null)
    }
  }

  if (q.isLoading) return <Card><Spin /></Card>
  if (!d) return <Result status="404" title="Không tìm thấy hồ sơ" extra={<Button onClick={() => nav('/dossiers')}>Về danh sách</Button>} />

  const processing = d.status === 'Processing'
  const step = d.currentStep
  const mineNow = d.currentAssigneeId === me?.id
  const canStep = processing && (can(STEP_PERM[step] ?? 'dossier.process') || (mineNow && step !== 'ApproveNumber' && can('dossier.process')))
  const skippable = d.skippable.includes(step)
  const open = d.steps.find((s) => !s.completedAt)
  const currentIdx = STEP_FLOW.indexOf(step as (typeof STEP_FLOW)[number])
  const lastRec = (s: string) => [...d.steps].reverse().find((r) => r.step === s)

  const advance = (skip = false) => run(skip ? 'skip' : 'advance', async () => {
    const v = form.getFieldsValue()
    await api.post(`/dossiers/${id}/advance`, { note: v.note, nextAssigneeId: v.nextAssigneeId, result: v.result, skip })
    form.resetFields()
  }, step === 'Return' ? 'Đã trả kết quả, hồ sơ hoàn thành' : skip ? `Đã bỏ qua bước ${enums.label('DossierStep', step)}` : 'Đã chuyển bước tiếp theo')

  const reject = async () => {
    const reason = await askReason(modal, `Từ chối hồ sơ ${d.dossierNo}`, 'Lý do từ chối (sẽ thông báo cho người dân)')
    if (reason) run('reject', () => api.post(`/dossiers/${id}/reject`, { reason }), 'Đã từ chối hồ sơ')
  }
  const reopen = async () => {
    const reason = await askReason(modal, `Mở lại hồ sơ ${d.dossierNo}`, 'Lý do mở lại (bắt buộc)')
    if (reason) run('reopen', () => api.post(`/dossiers/${id}/reopen`, { reason }), 'Đã mở lại hồ sơ, quay về bước Thẩm định')
  }
  const reassign = () => {
    let uid: string | undefined
    modal.confirm({
      title: `Chuyển người xử lý bước ${enums.label('DossierStep', step)}`,
      content: <Select style={{ width: '100%', marginTop: 8 }} placeholder="Chọn cán bộ" onChange={(v) => (uid = v)} options={(processors.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />,
      okText: 'Chuyển',
      onOk: () => (uid ? run('assign', () => api.post(`/dossiers/${id}/assign`, { userId: uid }), 'Đã chuyển người xử lý') : Promise.reject(message.warning('Chọn cán bộ'))),
    })
  }

  const handlerOptions = (step === 'IssuePlate' ? approvers.data : processors.data) ?? []
  const nextLabel: Record<string, string> = {
    Assign: 'Phân công', Appraise: 'Thẩm định xong', Survey: 'Hoàn thành khảo sát', ApproveNumber: 'Duyệt cấp số', IssuePlate: 'Đã cấp biển', Return: 'Trả kết quả, hoàn thành hồ sơ',
  }

  const stepPanel = processing && (
    <Card size="small" title={<span>Bước hiện tại: <Tag color="blue">{enums.label('DossierStep', step)}</Tag>{open && <Typography.Text type="secondary" style={{ fontWeight: 400 }}>hạn {fmtDateTime(open.dueAt)} {open.state === 'overdue' && <Tag color="red">Trễ hạn</Tag>}{open.state === 'soon' && <Tag color="orange">Sắp đến hạn</Tag>}</Typography.Text>}</span>}
      extra={can('dossier.assign') && <Button size="small" icon={<UserSwitchOutlined />} onClick={reassign}>Chuyển người xử lý</Button>} style={{ marginBottom: 12 }}>
      <div style={{ marginBottom: 8 }}>Người xử lý: <b>{d.currentAssignee ?? 'Chưa giao (mọi người có quyền)'}</b></div>
      {(step === 'Appraise' || step === 'ApproveNumber') && !d.house && (
        <Alert type="warning" showIcon style={{ marginBottom: 8 }} message="Chưa liên kết hồ sơ số nhà (HC-03)" description={
          <Space wrap style={{ marginTop: 6 }}>
            <HousePicker value={linkId} onChange={setLinkId} style={{ width: 420 }} />
            <Button icon={<LinkOutlined />} disabled={!linkId} loading={busy === 'link'} onClick={() => run('link', () => api.post(`/dossiers/${id}/link-house`, { houseId: linkId }), 'Đã liên kết hồ sơ nhà')}>Liên kết</Button>
            {can('house.create') && <Button icon={<PlusOutlined />} onClick={() => nav(`/houses/new?dossierId=${id}`)}>Tạo hồ sơ nhà mới</Button>}
          </Space>
        } />
      )}
      {step === 'Survey' && (
        <Alert type="info" showIcon style={{ marginBottom: 8 }} message="Khảo sát hiện trường" description={
          d.surveyTask ? (
            <span>Nhiệm vụ <Link to={`/tasks/${d.surveyTask.id}`}>{d.surveyTask.assignee}</Link> – {enums.label('FieldTaskStatus', d.surveyTask.status)}{d.surveyTask.dueDate ? `, hạn ${fmtDate(d.surveyTask.dueDate)}` : ''}. Hoàn thành bước khi nhiệm vụ đã được nghiệm thu.</span>
          ) : canStep ? (
            <Space wrap style={{ marginTop: 6 }}>
              <Select style={{ width: 260 }} placeholder="Cán bộ khảo sát" id="survey-assignee" onChange={(v) => form.setFieldValue('surveyor', v)} options={(surveyors.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />
              <Button loading={busy === 'task'} onClick={() => {
                const uid = form.getFieldValue('surveyor')
                if (!uid) return message.warning('Chọn cán bộ khảo sát')
                run('task', () => api.post(`/dossiers/${id}/survey-task`, { assigneeUserId: uid }), 'Đã tạo nhiệm vụ khảo sát trên app mobile')
              }}>Tạo nhiệm vụ khảo sát (mobile)</Button>
            </Space>
          ) : 'Chưa có nhiệm vụ khảo sát'
        } />
      )}
      {step === 'ApproveNumber' && d.house && (
        <Alert type={d.house.currentNumber ? 'success' : 'warning'} showIcon style={{ marginBottom: 8 }}
          message={d.house.currentNumber ? `Số đề xuất: ${d.house.currentNumber} ${d.house.street ?? ''}` : 'Nhà chưa có số'}
          description={<Space wrap><span>Dùng chức năng gợi ý số trong hồ sơ nhà rồi lưu trước khi duyệt.</span>{can('house.update') && <Button size="small" icon={<EditOutlined />} onClick={() => nav(`/houses/${d.house!.id}/edit`)}>Gợi ý / sửa số nhà</Button>}</Space>} />
      )}
      {step === 'IssuePlate' && d.house && (
        <Alert type={d.house.plateStatus ? 'success' : 'info'} showIcon style={{ marginBottom: 8 }}
          message={d.house.plateStatus ? `Biển số: ${enums.label('PlateStatus', d.house.plateStatus)}` : 'Chưa cấp biển cho nhà này'}
          description={<Link to={`/plates?q=${d.house.houseCode}`}>Mở trang Biển số nhà để cấp biển →</Link>} />
      )}
      {canStep ? (
        <Form form={form} layout="vertical">
          {(step === 'Assign' || step === 'IssuePlate') && (
            <Form.Item name="nextAssigneeId" label={step === 'Assign' ? 'Cán bộ thụ lý' : 'Người trả kết quả'} rules={[{ required: step === 'Assign' }]}>
              <Select allowClear options={handlerOptions.map((u) => ({ value: u.id, label: u.fullName }))} placeholder="Chọn cán bộ" />
            </Form.Item>
          )}
          {step === 'ApproveNumber' && (
            <Form.Item name="nextAssigneeId" label="Người cấp biển (để trống: giữ cán bộ thụ lý)">
              <Select allowClear options={(processors.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />
            </Form.Item>
          )}
          {step === 'Return' && (
            <Form.Item name="result" label="Kết quả trả cho người dân"><Input placeholder="Để trống: dùng nội dung mặc định theo loại thủ tục" maxLength={500} /></Form.Item>
          )}
          <Form.Item name="note" label="Ý kiến xử lý"><Input.TextArea rows={2} maxLength={1000} /></Form.Item>
          <Space wrap>
            <Button type="primary" icon={<CheckOutlined />} loading={busy === 'advance'} onClick={() => advance(false)}>{nextLabel[step] ?? 'Hoàn thành bước'}</Button>
            {skippable && <Button loading={busy === 'skip'} onClick={() => (form.getFieldValue('note') ? advance(true) : message.warning('Nhập lý do bỏ qua vào ô Ý kiến xử lý'))}>Bỏ qua bước này</Button>}
          </Space>
        </Form>
      ) : (
        <Typography.Text type="secondary">Bạn không có quyền xử lý bước này.</Typography.Text>
      )}
    </Card>
  )

  const certCard = (
    <Card size="small" title={<span><SafetyCertificateOutlined /> Giấy chứng nhận số nhà {d.certificateNo && <Tag>{d.certificateNo}</Tag>}</span>} style={{ marginBottom: 12 }}>
      {!['IssuePlate', 'Return'].includes(step) && d.status !== 'Completed' ? (
        <Typography.Text type="secondary">In được sau khi hồ sơ đã được duyệt cấp số.</Typography.Text>
      ) : (
        <Space direction="vertical" style={{ width: '100%' }}>
          <Space wrap>
            {(can('dossier.process') || can('dossier.approve') || can('dossier.sign')) && (
              <Button icon={<FilePdfOutlined />} loading={busy === 'cert'} onClick={() => run('cert', () => api.post(`/dossiers/${id}/certificate`), d.hasCertificate ? 'Đã tạo lại giấy chứng nhận (chữ ký cũ bị hủy)' : 'Đã tạo giấy chứng nhận')}>
                {d.hasCertificate ? 'Tạo lại' : 'Tạo giấy chứng nhận'}
              </Button>
            )}
            {d.hasCertificate && <Button icon={<PrinterOutlined />} onClick={() => openPdf(`/dossiers/${id}/certificate.pdf`).catch((e) => message.error(errMsg(e)))}>Xem bản chưa ký</Button>}
            {d.hasCertificate && can('dossier.sign') && (
              <Dropdown menu={{
                items: [{ key: 'demo', label: 'Ký số giả lập (môi trường trình diễn)' }, { key: 'remote', label: 'Ký số từ xa (VNPT SmartCA / Viettel MySign)' }],
                onClick: ({ key }) => run('sign-' + key, () => api.post(`/dossiers/${id}/sign`, null, { params: { provider: key } }), 'Đã ký số giấy chứng nhận'),
              }}>
                <Button type="primary" icon={<SafetyCertificateOutlined />} loading={busy?.startsWith('sign')}>Ký số</Button>
              </Dropdown>
            )}
            {d.hasCertificate && can('dossier.sign') && (
              <Upload accept=".pdf" showUploadList={false} customRequest={({ file }) => run('upload', async () => {
                const fd = new FormData()
                fd.append('file', file as Blob)
                await api.post(`/dossiers/${id}/signed-upload`, fd)
              }, 'Đã nhận bản PDF đã ký – chữ ký hợp lệ')}>
                <Button icon={<UploadOutlined />} loading={busy === 'upload'}>Tải lên bản đã ký (USB token)</Button>
              </Upload>
            )}
          </Space>
          {d.signed && (
            <Alert
              type={verify.data?.isValid ? 'success' : verify.isLoading ? 'info' : 'error'} showIcon
              message={verify.isLoading ? 'Đang kiểm tra chữ ký…' : verify.data?.message}
              description={
                <Space wrap>
                  <span>Người ký: <b>{d.signedBy}</b> · {fmtDateTime(d.signedAt)} · {d.signatureProvider}</span>
                  <Button size="small" icon={<FilePdfOutlined />} onClick={() => openPdf(`/dossiers/${id}/certificate.pdf`, { signed: true }).catch((e) => message.error(errMsg(e)))}>Xem bản đã ký</Button>
                  <Button size="small" icon={<DownloadOutlined />} onClick={() => download(`/dossiers/${id}/certificate.pdf`, { signed: true }, `giay-chung-nhan-${d.dossierNo}.pdf`)}>Tải về</Button>
                </Space>
              }
            />
          )}
        </Space>
      )}
    </Card>
  )

  const history = [
    ...d.steps.map((s) => ({ at: s.completedAt ?? s.startedAt, key: 's' + s.id, color: s.step === 'Rejected' ? 'red' : s.completedAt ? (s.isOverdue ? 'orange' : 'green') : 'blue',
      text: <span><b>{enums.label('DossierStep', s.step)}</b> {s.completedAt ? 'hoàn thành' : 'đang xử lý'}{s.assigneeName ? ` – ${s.assigneeName}` : ''}{s.isOverdue && <Tag color="orange" style={{ marginLeft: 6 }}>trễ hạn</Tag>}{s.note && <div style={{ color: 'var(--ant-color-text-secondary)' }}>{s.note}</div>}</span> })),
    ...d.notes.map((n) => ({ at: n.at, key: 'n' + n.id, color: 'gray', text: <span>{n.content}<div style={{ fontSize: 12, opacity: 0.7 }}>{n.byUserName}</div></span> })),
  ].sort((a, b) => a.at.localeCompare(b.at))

  return (
    <>
      <PageHeader
        title={<span>Hồ sơ {d.dossierNo} <Tag color={STATUS_COLORS[d.status]}>{enums.label('DossierStatus', d.status)}</Tag>{processing && <DueTag state={d.overdue ? 'overdue' : undefined} />}</span>}
        sub={`${enums.label('DossierRequestType', d.requestType)} · ${enums.label('DossierChannel', d.channel)} · tiếp nhận ${fmtDateTime(d.receivedAt)} · hẹn trả ${fmtDate(d.dueDate)} · mã tra cứu ${d.trackingCode}`}
        extra={
          <Space wrap>
            <Button icon={<PrinterOutlined />} onClick={() => download(`/dossiers/${id}/receipt.pdf`, undefined, `phieu-tiep-nhan-${d.dossierNo}.pdf`)}>Phiếu tiếp nhận</Button>
            {processing && (can('dossier.process') || can('dossier.approve')) && <Button danger icon={<CloseCircleOutlined />} loading={busy === 'reject'} onClick={reject}>Từ chối</Button>}
            {!processing && can('dossier.reopen') && <Button icon={<RedoOutlined />} loading={busy === 'reopen'} onClick={reopen}>Mở lại hồ sơ</Button>}
          </Space>
        }
      />
      <Card size="small" style={{ marginBottom: 12 }}>
        <Steps
          size="small" responsive
          current={d.status === 'Completed' ? STEP_FLOW.length : Math.max(0, currentIdx)}
          status={d.status === 'Rejected' ? 'error' : open?.state === 'overdue' ? 'error' : 'process'}
          items={STEP_FLOW.map((s) => {
            const r = lastRec(s)
            return {
              title: enums.label('DossierStep', s),
              description: r ? <span style={{ fontSize: 12 }}>{r.assigneeName ?? ''}<br />{r.completedAt ? fmtDateTime(r.completedAt) : `hạn ${fmtDateTime(r.dueAt)}`}{r.note?.startsWith('[Bỏ qua]') ? ' (bỏ qua)' : ''}</span> : undefined,
            }
          })}
        />
        {d.status === 'Rejected' && <Alert type="error" showIcon style={{ marginTop: 8 }} message={`Đã từ chối: ${d.rejectReason}`} />}
        {d.status === 'Completed' && <Alert type="success" showIcon style={{ marginTop: 8 }} message={`Hoàn thành ${fmtDateTime(d.completedAt)}: ${d.result}`} />}
      </Card>
      <Row gutter={12}>
        <Col xs={24} xl={15}>
          {stepPanel}
          {certCard}
          <Card size="small" title="Lịch sử xử lý" style={{ marginBottom: 12 }}>
            <Timeline items={history.map((h) => ({ key: h.key, color: h.color, children: <><Typography.Text type="secondary" style={{ fontSize: 12 }}>{fmtDateTime(h.at)}</Typography.Text><div>{h.text}</div></> }))} />
            <Space.Compact style={{ width: '100%' }}>
              <Input placeholder="Thêm ghi chú" value={noteText} onChange={(e) => setNoteText(e.target.value)} maxLength={1000}
                onPressEnter={() => noteText.trim() && run('note', () => api.post(`/dossiers/${id}/notes`, { content: noteText }).then(() => setNoteText('')))} />
              <Button loading={busy === 'note'} disabled={!noteText.trim()} onClick={() => run('note', () => api.post(`/dossiers/${id}/notes`, { content: noteText }).then(() => setNoteText('')))}>Ghi chú</Button>
            </Space.Compact>
          </Card>
        </Col>
        <Col xs={24} xl={9}>
          <Card size="small" title="Người nộp hồ sơ" style={{ marginBottom: 12 }}>
            <Descriptions size="small" column={1} items={[
              { key: 'n', label: 'Họ tên', children: <b>{d.applicantName}</b> },
              { key: 'id', label: 'CCCD', children: d.applicantIdNumber || '—' },
              { key: 'p', label: 'Điện thoại', children: d.applicantPhone || '—' },
              { key: 'a', label: 'Địa chỉ', children: d.applicantAddress || '—' },
              { key: 'c', label: 'Nội dung', children: d.content || '—' },
            ]} />
          </Card>
          <Card size="small" title="Hồ sơ số nhà liên kết (HC-03)" style={{ marginBottom: 12 }}
            extra={d.house && processing && (can('dossier.process') || can('dossier.receive')) && <a onClick={() => modal.confirm({
              title: 'Đổi hồ sơ nhà liên kết', content: <HousePicker style={{ width: '100%', marginTop: 8 }} onChange={setLinkId} />,
              onOk: () => linkId && run('link', () => api.post(`/dossiers/${id}/link-house`, { houseId: linkId }), 'Đã đổi liên kết'),
            })}>Đổi</a>}>
            {d.house ? (
              <Descriptions size="small" column={1} items={[
                { key: 'c', label: 'Mã hồ sơ', children: <Link to={`/houses/${d.house.id}`}>{d.house.houseCode}</Link> },
                { key: 'n', label: 'Số nhà', children: d.house.currentNumber ? <b>{d.house.currentNumber} {d.house.street}</b> : 'Chưa có số' },
                { key: 'a', label: 'Địa chỉ', children: d.house.newAddress ?? '—' },
                { key: 'h', label: 'Khu phố', children: d.house.hamlet ?? '—' },
                { key: 'r', label: 'Giai đoạn duyệt', children: enums.label('ReviewStage', d.house.reviewStage) },
                { key: 'p', label: 'Biển số', children: d.house.plateStatus ? enums.label('PlateStatus', d.house.plateStatus) : 'Chưa cấp' },
              ]} />
            ) : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chưa liên kết" />}
          </Card>
          <Card size="small" title={<span><PaperClipOutlined /> Tài liệu đính kèm</span>} style={{ marginBottom: 12 }}
            extra={(can('dossier.process') || can('dossier.receive')) && (
              <Space.Compact>
                <Select size="small" value={docType} onChange={setDocType} style={{ width: 170 }} options={DOC_TYPES.map((t) => ({ value: t, label: t }))} />
                <Upload showUploadList={false} accept=".pdf,.jpg,.jpeg,.png,.doc,.docx,.xls,.xlsx" customRequest={({ file }) => run('att', async () => {
                  const fd = new FormData()
                  fd.append('file', file as Blob)
                  fd.append('docType', docType)
                  await api.post(`/dossiers/${id}/attachments`, fd)
                }, 'Đã đính kèm tệp')}>
                  <Button size="small" icon={<UploadOutlined />} loading={busy === 'att'}>Tải lên</Button>
                </Upload>
              </Space.Compact>
            )}>
            <List size="small" dataSource={d.attachments} locale={{ emptyText: 'Chưa có tài liệu' }}
              renderItem={(a) => {
                const stepOf = d.steps.find((s) => s.id === a.stepId)?.step
                return (
                  <List.Item actions={[
                    <a key="d" onClick={() => download(`/dossiers/${id}/attachments/${a.id}`, undefined, a.fileName)}><DownloadOutlined /></a>,
                    (can('dossier.process') || can('dossier.receive')) && <a key="x" onClick={() => modal.confirm({ title: `Xóa tệp ${a.fileName}?`, okType: 'danger', onOk: () => run('del', () => api.delete(`/dossiers/${id}/attachments/${a.id}`), 'Đã xóa tệp') })}><DeleteOutlined /></a>,
                  ]}>
                    <List.Item.Meta title={a.fileName} description={<span style={{ fontSize: 12 }}>{a.docType}{stepOf ? ` · bước ${enums.label('DossierStep', stepOf)}` : ''} · {a.by} · {fmtDateTime(a.uploadedAt)} · {(a.size / 1024).toFixed(0)} KB</span>} />
                  </List.Item>
                )
              }} />
          </Card>
        </Col>
      </Row>
    </>
  )
}
