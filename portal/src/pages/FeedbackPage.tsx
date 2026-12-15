// Gửi đề nghị cấp số / phản ánh sai sót (chấm điểm III.15): loại, nội dung, ảnh, vị trí, SĐT tùy chọn, CAPTCHA; nhận mã tra cứu.
import React from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Alert, App, Button, Card, Form, Input, Radio, Result, Space, Typography, Upload } from 'antd'
import type { UploadFile } from 'antd/es/upload/interface'
import { AimOutlined, CameraOutlined, ReloadOutlined } from '@ant-design/icons'
import { api, errMsg, type PublicHouse } from '../api'
import { useConfig, useTitle } from '../config'

const TYPES = [
  { value: 'NumberRequest', label: 'Đề nghị cấp số nhà' },
  { value: 'WrongNumber', label: 'Sai số nhà' },
  { value: 'WrongLocation', label: 'Sai vị trí trên bản đồ' },
  { value: 'WrongStreetName', label: 'Sai tên đường' },
  { value: 'DamagedPlate', label: 'Biển số hư hỏng, mất' },
  { value: 'Other', label: 'Khác' },
]

export default function FeedbackPage() {
  useTitle('Gửi phản ánh, đề nghị')
  const { message } = App.useApp()
  const cfg = useConfig()
  const [sp] = useSearchParams()
  const qr = sp.get('qr') ?? undefined
  const [form] = Form.useForm()
  const [house, setHouse] = React.useState<PublicHouse | null>(null)
  const [captcha, setCaptcha] = React.useState<{ token: string; question: string } | null>(null)
  const [files, setFiles] = React.useState<UploadFile[]>([])
  const [loc, setLoc] = React.useState<{ lng: number; lat: number } | null>(null)
  const [busy, setBusy] = React.useState(false)
  const [done, setDone] = React.useState<string | null>(null)

  const loadCaptcha = React.useCallback(() => {
    form.setFieldValue('captchaAnswer', '')
    api.get('/public/captcha').then((r) => setCaptcha(r.data)).catch(() => setCaptcha(null))
  }, [form])
  React.useEffect(loadCaptcha, [loadCaptcha])
  React.useEffect(() => {
    if (qr) api.get<PublicHouse>(`/public/q/${encodeURIComponent(qr)}`).then((r) => { setHouse(r.data); form.setFieldsValue({ type: 'WrongNumber', addressText: r.data.address }) }).catch(() => undefined)
  }, [qr, form])

  const submit = async () => {
    const v = await form.validateFields()
    if (!captcha) return
    setBusy(true)
    try {
      const fd = new FormData()
      Object.entries({ ...v, captchaToken: captcha.token, qrToken: qr, lng: loc?.lng, lat: loc?.lat }).forEach(([k, val]) => {
        if (val !== undefined && val !== null && val !== '') fd.append(k, String(val))
      })
      const f = files[0]?.originFileObj
      if (f) fd.append('photo', f)
      const r = await api.post<{ trackingCode: string }>('/public/feedback', fd)
      setDone(r.data.trackingCode)
    } catch (e) {
      message.error(errMsg(e))
      loadCaptcha()
    } finally {
      setBusy(false)
    }
  }

  if (done)
    return (
      <Card>
        <Result status="success" title="Đã gửi thành công"
          subTitle={<span>Mã tra cứu của bạn: <Typography.Text copyable strong style={{ fontSize: 22 }}>{done}</Typography.Text><br />Hãy lưu lại mã này để theo dõi kết quả xử lý.</span>}
          extra={[<Link key="t" to={`/tra-cuu-ket-qua?ma=${done}`}><Button type="primary">Tra cứu kết quả</Button></Link>, <Link key="h" to="/"><Button>Về trang chủ</Button></Link>]} />
      </Card>
    )

  return (
    <Card title="Gửi phản ánh, đề nghị cấp số nhà" style={{ maxWidth: 720, margin: '0 auto' }}>
      {house && <Alert type="info" showIcon style={{ marginBottom: 16 }} message={`Phản ánh về địa chỉ: ${house.address}`} />}
      <Form form={form} layout="vertical" initialValues={{ type: 'NumberRequest' }} requiredMark="optional">
        <Form.Item name="type" label="Loại" rules={[{ required: true }]}>
          <Radio.Group optionType="button" buttonStyle="solid" options={TYPES} style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }} />
        </Form.Item>
        <Form.Item name="content" label="Nội dung" rules={[{ required: true, message: 'Nhập nội dung' }, { min: 10, message: 'Tối thiểu 10 ký tự' }]}>
          <Input.TextArea rows={4} maxLength={2000} showCount placeholder="Mô tả cụ thể: số nhà hiện tại, sai ở đâu, đề nghị gì…" />
        </Form.Item>
        <Form.Item name="addressText" label="Địa chỉ liên quan">
          <Input maxLength={300} placeholder="Số nhà, hẻm, tên đường, khu phố" />
        </Form.Item>
        <Form.Item label="Vị trí (không bắt buộc)">
          <Space wrap>
            <Button icon={<AimOutlined />} onClick={() => navigator.geolocation?.getCurrentPosition(
              (p) => { setLoc({ lng: p.coords.longitude, lat: p.coords.latitude }); message.success('Đã lấy vị trí hiện tại') },
              () => message.warning('Không lấy được vị trí, hãy cho phép định vị'), { enableHighAccuracy: true, timeout: 10000 })}>Dùng vị trí hiện tại</Button>
            {loc && <Typography.Text type="secondary">{loc.lat.toFixed(6)}, {loc.lng.toFixed(6)} <a onClick={() => setLoc(null)}>Bỏ</a></Typography.Text>}
          </Space>
        </Form.Item>
        <Form.Item label="Ảnh chụp (không bắt buộc, tối đa 10 MB)">
          <Upload listType="picture" accept="image/*" maxCount={1} fileList={files} beforeUpload={() => false} onChange={(i) => setFiles(i.fileList)}>
            <Button icon={<CameraOutlined />}>Chụp / chọn ảnh</Button>
          </Upload>
        </Form.Item>
        <Space.Compact block style={{ gap: 12, flexWrap: 'wrap' }}>
          <Form.Item name="contactPhone" label="Số điện thoại nhận kết quả" style={{ flex: 1, minWidth: 220 }} rules={[{ pattern: /^[\d\s.]{9,14}$/, message: 'Số điện thoại không hợp lệ' }]}>
            <Input inputMode="tel" maxLength={14} />
          </Form.Item>
          <Form.Item name="contactEmail" label="Email" style={{ flex: 1, minWidth: 220 }} rules={[{ type: 'email', message: 'Email không hợp lệ' }]}>
            <Input inputMode="email" maxLength={120} />
          </Form.Item>
        </Space.Compact>
        <Form.Item name="website" hidden><Input tabIndex={-1} autoComplete="off" /></Form.Item>
        <Form.Item label={<span>Mã kiểm tra: <b style={{ fontSize: 18 }}>{captcha?.question ?? '…'}</b></span>} required>
          <Space.Compact>
            <Form.Item name="captchaAnswer" noStyle rules={[{ required: true, message: 'Nhập kết quả phép tính' }]}><Input inputMode="numeric" style={{ width: 120 }} maxLength={3} /></Form.Item>
            <Button icon={<ReloadOutlined />} onClick={loadCaptcha} title="Đổi mã khác" />
          </Space.Compact>
        </Form.Item>
        <Typography.Paragraph type="secondary" style={{ fontSize: 13 }}>
          Thông tin liên hệ chỉ dùng để {cfg?.unitName ?? 'cơ quan'} báo kết quả xử lý, được mã hóa và không công khai (Nghị định 13/2023/NĐ-CP).
        </Typography.Paragraph>
        <Button type="primary" size="large" block loading={busy} onClick={submit}>Gửi</Button>
      </Form>
    </Card>
  )
}
