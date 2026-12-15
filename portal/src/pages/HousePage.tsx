// CK-01: /q/{QrToken} – không cần đăng nhập, chỉ hiển thị số nhà, tên đường, khu phố, xã/phường, tỉnh, vị trí và nút chỉ đường.
import React from 'react'
import { Link, useParams } from 'react-router-dom'
import { App, Button, Card, Col, Descriptions, Result, Row, Skeleton, Space } from 'antd'
import { AimOutlined, CopyOutlined, ExclamationCircleOutlined, ShareAltOutlined } from '@ant-design/icons'
import { api, directionsUrl, errMsg, type PublicHouse } from '../api'
import { MapView } from '../MapView'
import { useConfig, useNoIndex, useTitle } from '../config'

export default function HousePage() {
  useNoIndex()
  const { token } = useParams()
  const { message } = App.useApp()
  const cfg = useConfig()
  const [h, setH] = React.useState<PublicHouse | null>(null)
  const [err, setErr] = React.useState<string | null>(null)
  useTitle(h ? `Số ${h.number} ${h.street ?? ''}` : 'Địa chỉ')
  React.useEffect(() => {
    api.get<PublicHouse>(`/public/q/${encodeURIComponent(token ?? '')}`).then((r) => setH(r.data)).catch((e) => setErr(errMsg(e)))
  }, [token])

  if (err) return <Result status="404" title="Không tìm thấy địa chỉ" subTitle={err} extra={<Link to="/"><Button type="primary">Tra cứu địa chỉ khác</Button></Link>} />
  if (!h) return <Card><Skeleton active /></Card>
  const share = async () => {
    const data = { title: `Số ${h.number} ${h.street ?? ''}`, text: h.address, url: window.location.href }
    if (navigator.share) await navigator.share(data).catch(() => undefined)
    else { await navigator.clipboard.writeText(window.location.href); message.success('Đã sao chép đường dẫn') }
  }
  return (
    <Row gutter={16}>
      <Col xs={24} md={10} style={{ marginBottom: 16 }}>
        <Card>
          <div style={{ textAlign: 'center', marginBottom: 16 }}>
            <div className="pt-plate">
              <div className="n">{h.number}</div>
              <div className="s">{h.street}</div>
            </div>
          </div>
          <Descriptions column={1} size="small" items={[
            { key: 'n', label: 'Số nhà', children: <b>{h.number}</b> },
            { key: 's', label: 'Tuyến đường', children: h.street ?? '—' },
            { key: 'h', label: 'Khu phố', children: h.hamlet ?? '—' },
            { key: 'c', label: 'Xã/phường', children: h.commune },
            { key: 'p', label: 'Tỉnh', children: h.province },
            { key: 'a', label: 'Địa chỉ đầy đủ', children: <b>{h.address}</b> },
          ]} />
          <Space direction="vertical" style={{ width: '100%', marginTop: 12 }}>
            {h.lat != null && (
              <Button type="primary" size="large" block icon={<AimOutlined />} href={directionsUrl(h.lat, h.lng!)} target="_blank" rel="noreferrer">Chỉ đường đến nhà này</Button>
            )}
            <Space.Compact block>
              <Button block icon={<CopyOutlined />} onClick={async () => { await navigator.clipboard.writeText(h.address); message.success('Đã sao chép địa chỉ') }}>Sao chép địa chỉ</Button>
              <Button block icon={<ShareAltOutlined />} onClick={share}>Chia sẻ</Button>
            </Space.Compact>
            <Link to={`/gui-phan-anh?qr=${encodeURIComponent(h.token)}`}><Button block type="link" icon={<ExclamationCircleOutlined />}>Thông tin chưa đúng? Báo cho {cfg?.unitName ?? 'chính quyền'}</Button></Link>
          </Space>
        </Card>
      </Col>
      <Col xs={24} md={14}>
        {h.lat != null ? <MapView height={460} zoom={16} points={[{ lng: h.lng!, lat: h.lat, label: h.address }]} />
          : <Card>Chưa có vị trí trên bản đồ.</Card>}
      </Col>
    </Row>
  )
}
