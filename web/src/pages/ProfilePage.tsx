import React from 'react'
import { useSearchParams, useNavigate } from 'react-router-dom'
import { Alert, App, Button, Card, Descriptions, Form, Input, Popconfirm, Table, Tabs, Tag } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { api, errMsg } from '../api/client'
import { useAuth } from '../stores/auth'
import { fmtDateTime } from '../lib/format'
import { PageHeader } from '../components/common'

/** QT-02 Tài khoản cá nhân. */
export default function ProfilePage() {
  const { me, setMe } = useAuth()
  const [sp] = useSearchParams()
  const nav = useNavigate()
  const { message } = App.useApp()
  const first = sp.get('first') === '1'
  const sessions = useQuery({ queryKey: ['me', 'sessions'], queryFn: async () => (await api.get('/me/sessions')).data })

  const saveProfile = async (v: { fullName: string; email?: string; phone?: string; avatarUrl?: string }) => {
    try {
      await api.put('/me', v)
      setMe((await api.get('/me')).data)
      message.success('Đã cập nhật thông tin')
    } catch (e) {
      message.error(errMsg(e))
    }
  }
  const changePw = async (v: { oldPassword: string; newPassword: string }) => {
    try {
      await api.post('/auth/change-password', v)
      message.success('Đã đổi mật khẩu')
      setMe((await api.get('/me')).data)
      if (first) nav('/')
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  if (!me) return null
  return (
    <>
      <PageHeader title="Tài khoản cá nhân" />
      {(first || me.mustChangePassword) && <Alert type="warning" showIcon message="Bạn phải đổi mật khẩu trước khi tiếp tục sử dụng hệ thống." style={{ marginBottom: 12 }} />}
      <Tabs
        defaultActiveKey={sp.get('tab') ?? 'info'}
        items={[
          {
            key: 'info',
            label: 'Thông tin',
            children: (
              <Card>
                <Descriptions column={{ xs: 1, md: 2 }} bordered size="small" style={{ marginBottom: 16 }}>
                  <Descriptions.Item label="Tên đăng nhập">{me.username}</Descriptions.Item>
                  <Descriptions.Item label="Cấp tài khoản">{me.accountLevelLabel}</Descriptions.Item>
                  <Descriptions.Item label="Phòng ban">{me.department}</Descriptions.Item>
                  <Descriptions.Item label="Phạm vi dữ liệu">{me.scope.description}</Descriptions.Item>
                  <Descriptions.Item label="Vai trò" span={2}>
                    {me.roles.map((r) => (
                      <Tag key={r} color="blue">
                        {r}
                      </Tag>
                    ))}
                  </Descriptions.Item>
                  <Descriptions.Item label="Quyền" span={2}>
                    <div style={{ maxHeight: 120, overflow: 'auto' }}>
                      {me.permissions.map((p) => (
                        <Tag key={p} style={{ marginBottom: 4 }}>
                          {p}
                        </Tag>
                      ))}
                    </div>
                  </Descriptions.Item>
                </Descriptions>
                <Form layout="vertical" initialValues={me} onFinish={saveProfile} style={{ maxWidth: 520 }}>
                  <Form.Item name="fullName" label="Họ và tên" rules={[{ required: true, message: 'Nhập họ tên' }]}>
                    <Input />
                  </Form.Item>
                  <Form.Item name="email" label="Email" rules={[{ type: 'email', message: 'Email không hợp lệ' }]}>
                    <Input />
                  </Form.Item>
                  <Form.Item name="phone" label="Điện thoại" rules={[{ pattern: /^0\d{9,10}$/, message: 'Số điện thoại không hợp lệ' }]}>
                    <Input />
                  </Form.Item>
                  <Form.Item name="avatarUrl" label="Ảnh đại diện (URL)">
                    <Input />
                  </Form.Item>
                  <Button type="primary" htmlType="submit">
                    Lưu thông tin
                  </Button>
                </Form>
              </Card>
            ),
          },
          {
            key: 'password',
            label: 'Đổi mật khẩu',
            children: (
              <Card>
                <Form layout="vertical" onFinish={changePw} style={{ maxWidth: 420 }}>
                  <Form.Item name="oldPassword" label="Mật khẩu hiện tại" rules={[{ required: true, message: 'Nhập mật khẩu hiện tại' }]}>
                    <Input.Password autoComplete="current-password" />
                  </Form.Item>
                  <Form.Item
                    name="newPassword"
                    label="Mật khẩu mới"
                    extra="Tối thiểu 8 ký tự, có chữ hoa, chữ thường và chữ số; không trùng 3 mật khẩu gần nhất."
                    rules={[{ required: true, message: 'Nhập mật khẩu mới' }, { pattern: /^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).{8,}$/, message: 'Mật khẩu chưa đủ mạnh' }]}
                  >
                    <Input.Password autoComplete="new-password" />
                  </Form.Item>
                  <Form.Item
                    name="confirm"
                    label="Nhập lại mật khẩu mới"
                    dependencies={['newPassword']}
                    rules={[{ required: true, message: 'Nhập lại mật khẩu' }, ({ getFieldValue }) => ({ validator: (_, v) => (v === getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('Mật khẩu nhập lại không khớp'))) })]}
                  >
                    <Input.Password autoComplete="new-password" />
                  </Form.Item>
                  <Button type="primary" htmlType="submit">
                    Đổi mật khẩu
                  </Button>
                </Form>
              </Card>
            ),
          },
          {
            key: 'sessions',
            label: 'Phiên đăng nhập',
            children: (
              <Card>
                <Table
                  rowKey="id"
                  size="small"
                  loading={sessions.isLoading}
                  dataSource={sessions.data ?? []}
                  pagination={false}
                  scroll={{ x: 600 }}
                  columns={[
                    { title: 'Thời điểm', dataIndex: 'createdAt', render: fmtDateTime },
                    { title: 'Hết hạn', dataIndex: 'expiresAt', render: fmtDateTime },
                    { title: 'IP', dataIndex: 'createdByIp' },
                    { title: 'Thiết bị', dataIndex: 'deviceInfo', ellipsis: true },
                    {
                      title: '',
                      render: (_: unknown, r: { id: string }) => (
                        <Popconfirm title="Thu hồi phiên này?" onConfirm={async () => { await api.delete(`/me/sessions/${r.id}`); sessions.refetch() }}>
                          <Button size="small" danger>
                            Thu hồi
                          </Button>
                        </Popconfirm>
                      ),
                    },
                  ]}
                />
              </Card>
            ),
          },
        ]}
      />
    </>
  )
}
