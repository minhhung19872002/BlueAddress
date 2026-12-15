import React from 'react'
import { App, Button, Card, Form, Input, InputNumber, Select, Space, Switch, Tabs, Upload, Image } from 'antd'
import { UploadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useEnums } from '../../lib/meta'

/** QT-08 cấu hình hệ thống, nhận diện; QT-09 cấu hình bản đồ. Thay đổi có hiệu lực ngay, không cần build lại. */
export default function SettingsPage() {
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { options } = useEnums()
  const q = useQuery({ queryKey: ['settings'], queryFn: async () => (await api.get('/settings')).data })
  const [form] = Form.useForm()
  React.useEffect(() => {
    if (q.data) form.setFieldsValue({ ...q.data, officeLng: q.data.officeLocation?.[0], officeLat: q.data.officeLocation?.[1], labelW: q.data.qrLabelSizeMm?.[0], labelH: q.data.qrLabelSizeMm?.[1] })
  }, [q.data, form])

  const save = async () => {
    const v = await form.validateFields()
    const { officeLng, officeLat, labelW, labelH, ...rest } = v
    try {
      await api.put('/settings', { ...rest, officeLocation: [officeLng, officeLat], qrLabelSizeMm: [labelW, labelH] })
      message.success('Đã lưu cấu hình — có hiệu lực ngay')
      qc.invalidateQueries({ queryKey: ['config'] })
      q.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const basemaps = [
    { value: 'osm', label: 'OpenStreetMap (mặc định, không cần khóa)' },
    { value: 'esri-street', label: 'Esri World Street Map (không cần khóa, dự phòng mặc định)' },
    { value: 'carto', label: 'Carto Voyager (cần khóa khi dùng chính thức)' },
    { value: 'vietmap', label: 'VietMap (cần khóa — nhập ở "Khóa bản đồ web")' },
  ]
  const sats = [
    { value: 'esri', label: 'Esri World Imagery (mặc định)' },
  ]

  return (
    <>
      <PageHeader title="Cấu hình hệ thống" extra={<Button type="primary" onClick={save}>Lưu cấu hình</Button>} />
      <Card loading={q.isLoading}>
        <Form form={form} layout="vertical" style={{ maxWidth: 820 }}>
          <Tabs
            items={[
              {
                key: 'unit', label: 'Đơn vị & nhận diện', forceRender: true,
                children: (
                  <>
                    <Form.Item name="unitName" label="Tên đơn vị" rules={[{ required: true }]}><Input /></Form.Item>
                    <Form.Item name="provinceName" label="Tỉnh/Thành phố"><Input /></Form.Item>
                    <Form.Item name="appTitle" label="Tên hệ thống"><Input /></Form.Item>
                    <Form.Item name="portalUrl" label="Địa chỉ cổng tra cứu công khai (dùng cho mã QR)"><Input /></Form.Item>
                    <Form.Item label="Logo đơn vị (hiển thị trên Web, Mobile, cổng tra cứu)">
                      <Space align="center">
                        {q.data?.logoUrl && <Image src={q.data.logoUrl} width={64} />}
                        <Upload accept="image/*" showUploadList={false} customRequest={async ({ file }) => {
                          const fd = new FormData(); fd.append('file', file as Blob)
                          try { await api.post('/settings/logo', fd); message.success('Đã cập nhật logo'); q.refetch(); qc.invalidateQueries({ queryKey: ['config'] }) } catch (e) { message.error(errMsg(e)) }
                        }}>
                          <Button icon={<UploadOutlined />}>Tải lên logo</Button>
                        </Upload>
                      </Space>
                    </Form.Item>
                  </>
                ),
              },
              {
                key: 'map', label: 'Bản đồ (QT-09)', forceRender: true,
                children: (
                  <>
                    <Form.Item name="webMapKey" label="Khóa dịch vụ bản đồ nền — Web"><Input.Password visibilityToggle /></Form.Item>
                    <Form.Item name="mobileMapKey" label="Khóa dịch vụ bản đồ nền — Mobile"><Input.Password visibilityToggle /></Form.Item>
                    <Form.Item name="streetBasemap" label="Nền giao thông"><Select options={basemaps} /></Form.Item>
                    <Form.Item name="satelliteBasemap" label="Nền vệ tinh"><Select options={sats} /></Form.Item>
                    <Form.Item name="fallbackBasemap" label="Nền dự phòng (tự chuyển khi > 30% tile lỗi trong 10 giây)"><Select options={basemaps} /></Form.Item>
                    <Form.Item name="poiEnabled" label="Hiển thị lớp điểm quan tâm (POI)" valuePropName="checked"><Switch /></Form.Item>
                    <Form.Item name="routingProvider" label="Nhà cung cấp chỉ đường"><Select options={[{ value: 'osrm', label: 'OSRM tự triển khai' }, { value: 'vietmap', label: 'VietMap' }, { value: 'google', label: 'Google' }]} /></Form.Item>
                    <Space>
                      <Form.Item name="officeName" label="Điểm xuất phát mặc định"><Input style={{ width: 240 }} /></Form.Item>
                      <Form.Item name="officeLng" label="Kinh độ"><InputNumber step={0.0001} style={{ width: 140 }} /></Form.Item>
                      <Form.Item name="officeLat" label="Vĩ độ"><InputNumber step={0.0001} style={{ width: 140 }} /></Form.Item>
                    </Space>
                  </>
                ),
              },
              {
                key: 'rules', label: 'Quy tắc đánh số', forceRender: true,
                children: (
                  <>
                    <Form.Item name="defaultOddSide" label="Bên số lẻ mặc định (theo hướng đánh số, TT 08/2024)"><Select options={options('Side')} /></Form.Item>
                    <Form.Item name="subSuffixStyle" label="Kiểu số phụ"><Select options={[{ value: 'Letter', label: 'Chữ cái: 15A, 15B…' }, { value: 'Slash', label: 'Gạch chéo: 15/1, 15/2…' }]} /></Form.Item>
                    <Form.Item name="numberLockHours" label="Thời hạn cho phép sửa số nhà (giờ, HS-03)"><InputNumber min={1} /></Form.Item>
                    <Form.Item name="nearbyRadiusM" label="Bán kính tra cứu lân cận (m)"><InputNumber min={10} /></Form.Item>
                    <Form.Item name="gpsAccuracyThresholdM" label="Ngưỡng độ chính xác GPS (m)"><InputNumber min={1} /></Form.Item>
                    <Form.Item name="farFromStreetM" label="Ngưỡng cảnh báo nhà xa tuyến (m)"><InputNumber min={10} /></Form.Item>
                    <Form.Item name="requiredPhotoTypes" label="Loại ảnh bắt buộc"><Select mode="multiple" options={options('PhotoType')} /></Form.Item>
                  </>
                ),
              },
              {
                key: 'sec', label: 'Bảo mật', forceRender: true,
                children: (
                  <>
                    <Form.Item name="maxFailedLogins" label="Số lần đăng nhập sai tối đa"><InputNumber min={3} /></Form.Item>
                    <Form.Item name="lockoutMinutes" label="Thời gian khóa tạm (phút)"><InputNumber min={1} /></Form.Item>
                  </>
                ),
              },
              {
                key: 'dossier', label: 'Hồ sơ hành chính & mẫu in', forceRender: true,
                children: (
                  <>
                    <Form.Item name="dossierDueDays" label="Thời hạn giải quyết hồ sơ (ngày)"><InputNumber min={1} /></Form.Item>
                    <Form.Item label="Thời hạn từng bước (giờ)">
                      <Space wrap>
                        {['Receive', 'Assign', 'Appraise', 'Survey', 'ApproveNumber', 'IssuePlate', 'Return'].map((s) => (
                          <Form.Item key={s} name={['dossierStepHours', s]} label={({ Receive: 'Tiếp nhận', Assign: 'Phân công', Appraise: 'Thẩm định', Survey: 'Khảo sát', ApproveNumber: 'Duyệt/Cấp số', IssuePlate: 'Cấp biển', Return: 'Trả kết quả' } as Record<string, string>)[s]} style={{ marginBottom: 0 }}>
                            <InputNumber min={1} style={{ width: 110 }} />
                          </Form.Item>
                        ))}
                      </Space>
                    </Form.Item>
                    <Form.Item name="certTitle" label="Tiêu đề giấy chứng nhận"><Input /></Form.Item>
                    <Form.Item name="certIssuer" label="Cơ quan cấp"><Input /></Form.Item>
                    <Form.Item name="certSignerTitle" label="Chức danh người ký"><Input.TextArea rows={2} /></Form.Item>
                    <Form.Item name="certSignerName" label="Họ tên người ký"><Input /></Form.Item>
                    <Space>
                      <Form.Item name="labelW" label="Khổ tem QR — rộng (mm)"><InputNumber min={20} /></Form.Item>
                      <Form.Item name="labelH" label="Cao (mm)"><InputNumber min={15} /></Form.Item>
                    </Space>
                  </>
                ),
              },
            ]}
          />
        </Form>
      </Card>
    </>
  )
}
