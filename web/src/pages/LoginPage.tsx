import React from 'react'
import { useNavigate, useLocation } from 'react-router-dom'
import { Alert, Button, Card, Form, Input, Typography, Switch, Space } from 'antd'
import { LockOutlined, UserOutlined, BulbOutlined } from '@ant-design/icons'
import axios from 'axios'
import { api, errMsg } from '../api/client'
import { useAuth, useUi } from '../stores/auth'
import { usePublicConfig } from '../lib/meta'

/** QT-01 Đăng nhập. */
export default function LoginPage() {
  const nav = useNavigate()
  const loc = useLocation() as { state?: { from?: string } }
  const { setToken, setMe } = useAuth()
  const { dark, toggleDark } = useUi()
  const cfg = usePublicConfig()
  const [err, setErr] = React.useState<string>()
  const [loading, setLoading] = React.useState(false)

  const submit = async (v: { username: string; password: string }) => {
    setErr(undefined)
    setLoading(true)
    try {
      const r = await axios.post('/api/v1/auth/login', v, { headers: { 'X-BA-Client': 'web' }, withCredentials: true })
      setToken(r.data.accessToken, r.data.mustChangePassword)
      const me = await api.get('/me')
      setMe(me.data)
      nav(r.data.mustChangePassword ? '/profile?tab=password&first=1' : loc.state?.from ?? '/', { replace: true })
    } catch (e) {
      setErr(errMsg(e))
    } finally {
      setLoading(false)
    }
  }

  return (
    <div
      style={{
        minHeight: '100vh', display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 16,
        background: dark ? 'linear-gradient(135deg,#0d1b2a,#1b263b)' : 'linear-gradient(135deg,#e6f0fb,#f7fbff 60%,#e8f5ee)',
      }}
    >
      <Card style={{ width: 400, maxWidth: '100%' }} styles={{ body: { padding: 28 } }}>
        <Space style={{ width: '100%', justifyContent: 'flex-end' }}>
          <Switch size="small" checked={dark} onChange={toggleDark} checkedChildren={<BulbOutlined />} unCheckedChildren={<BulbOutlined />} />
        </Space>
        <div style={{ textAlign: 'center', marginBottom: 20 }}>
          <img src={cfg.data?.logoUrl || '/favicon.svg'} alt="logo" style={{ width: 64, height: 64, objectFit: 'contain' }} />
          <Typography.Title level={3} style={{ margin: '8px 0 0' }}>
            BlueAddress
          </Typography.Title>
          <Typography.Text type="secondary">Hệ thống quản lý số nhà và địa chỉ số</Typography.Text>
          <div style={{ marginTop: 4 }}>
            <Typography.Text strong>{cfg.data?.unitName}</Typography.Text>
          </div>
        </div>
        {err && <Alert type="error" showIcon message={err} style={{ marginBottom: 16 }} data-testid="login-error" />}
        <Form layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item name="username" label="Tên đăng nhập" rules={[{ required: true, message: 'Nhập tên đăng nhập' }]}>
            <Input prefix={<UserOutlined />} size="large" autoComplete="username" autoFocus />
          </Form.Item>
          <Form.Item name="password" label="Mật khẩu" rules={[{ required: true, message: 'Nhập mật khẩu' }]}>
            <Input.Password prefix={<LockOutlined />} size="large" autoComplete="current-password" />
          </Form.Item>
          <Button type="primary" htmlType="submit" size="large" block loading={loading}>
            Đăng nhập
          </Button>
        </Form>
        <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginTop: 16, textAlign: 'center' }}>
          Công ty TNHH Kỹ thuật Công nghệ Bluestar
        </Typography.Paragraph>
      </Card>
    </div>
  )
}
