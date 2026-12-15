// Tra cứu theo địa chỉ: gõ số nhà + tên đường → vị trí và chỉ đường.
import React from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { Alert, Card, Col, Empty, Input, List, Row, Space, Typography } from 'antd'
import { AimOutlined, EnvironmentOutlined, FileSearchOutlined, MessageOutlined, QrcodeOutlined } from '@ant-design/icons'
import { api, directionsUrl, errMsg, type PublicHouse } from '../api'
import { MapView } from '../MapView'
import { useTitle } from '../config'

export default function HomePage() {
  useTitle('Tra cứu địa chỉ')
  const [sp, setSp] = useSearchParams()
  const nav = useNavigate()
  const q = sp.get('q') ?? ''
  const [items, setItems] = React.useState<PublicHouse[] | null>(null)
  const [loading, setLoading] = React.useState(false)
  const [err, setErr] = React.useState<string | null>(null)

  React.useEffect(() => {
    if (q.trim().length < 2) { setItems(null); return }
    setLoading(true)
    setErr(null)
    api.get<PublicHouse[]>('/public/search', { params: { q } }).then((r) => setItems(r.data)).catch((e) => setErr(errMsg(e))).finally(() => setLoading(false))
  }, [q])

  const withLoc = (items ?? []).filter((h) => h.lat != null && h.lng != null)
  return (
    <>
      <Card style={{ marginBottom: 16 }} styles={{ body: { padding: 24 } }}>
        <Typography.Title level={3} style={{ marginTop: 0 }}>Tìm số nhà, địa chỉ</Typography.Title>
        <Input.Search size="large" enterButton="Tìm" allowClear defaultValue={q} placeholder="Ví dụ: 15 Hùng Vương, 27A Nguyễn Trãi" loading={loading}
          onSearch={(v) => setSp(v.trim() ? { q: v.trim() } : {})} />
        <Space wrap style={{ marginTop: 12 }} size="large">
          <Typography.Text type="secondary"><QrcodeOutlined /> Quét mã QR trên biển số nhà để xem nhanh địa chỉ</Typography.Text>
          <Link to="/gui-phan-anh"><MessageOutlined /> Đề nghị cấp số / báo sai thông tin</Link>
          <Link to="/tra-cuu-ket-qua"><FileSearchOutlined /> Tra cứu kết quả xử lý</Link>
        </Space>
      </Card>
      {err && <Alert type="error" showIcon message={err} style={{ marginBottom: 16 }} />}
      {items && (items.length === 0 ? (
        <Card><Empty description={<span>Không tìm thấy địa chỉ “{q}”. Hãy kiểm tra lại số nhà và tên đường, hoặc <Link to="/gui-phan-anh">gửi đề nghị</Link>.</span>} /></Card>
      ) : (
        <Row gutter={16}>
          <Col xs={24} md={11}>
            <Card title={`${items.length} kết quả`} styles={{ body: { padding: 0 } }} style={{ marginBottom: 16 }}>
              <List dataSource={items} renderItem={(h) => (
                <List.Item style={{ padding: '12px 16px', cursor: 'pointer' }} onClick={() => nav(`/q/${h.token}`)}
                  actions={h.lat != null ? [<a key="d" href={directionsUrl(h.lat, h.lng!)} target="_blank" rel="noreferrer" onClick={(e) => e.stopPropagation()}><AimOutlined /> Chỉ đường</a>] : []}>
                  <List.Item.Meta avatar={<EnvironmentOutlined style={{ fontSize: 22, color: '#c62828', marginTop: 4 }} />}
                    title={<span>Số {h.number} {h.street}</span>} description={h.address} />
                </List.Item>
              )} />
            </Card>
          </Col>
          <Col xs={24} md={13}>
            {withLoc.length > 0 && <MapView height={420} points={withLoc.map((h) => ({ lng: h.lng!, lat: h.lat!, label: `Số ${h.number} ${h.street ?? ''}`, onClick: () => nav(`/q/${h.token}`) }))} />}
          </Col>
        </Row>
      ))}
      {!items && !loading && (
        <Row gutter={16}>
          {[
            { icon: <QrcodeOutlined />, t: 'Quét mã QR', d: 'Mỗi biển số nhà có mã QR dẫn tới địa chỉ chuẩn và vị trí trên bản đồ.' },
            { icon: <MessageOutlined />, t: 'Gửi phản ánh, đề nghị', d: 'Báo sai số nhà, sai vị trí, biển hư hỏng hoặc đề nghị cấp số; nhận mã để tra cứu kết quả.' },
            { icon: <FileSearchOutlined />, t: 'Tra cứu kết quả', d: 'Nhập mã phản ánh hoặc mã hồ sơ hành chính để xem tình trạng xử lý.' },
          ].map((x) => (
            <Col xs={24} md={8} key={x.t} style={{ marginBottom: 16 }}>
              <Card><div style={{ fontSize: 28, color: '#0b5cab' }}>{x.icon}</div><Typography.Title level={5}>{x.t}</Typography.Title><Typography.Text type="secondary">{x.d}</Typography.Text></Card>
            </Col>
          ))}
        </Row>
      )}
    </>
  )
}
