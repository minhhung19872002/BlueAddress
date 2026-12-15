import { Alert, App, Button, Card, Checkbox, Form, Input, Modal, Popconfirm, Select, Space, Switch, Table, Tabs, Tag, Typography } from 'antd'
import { DeleteOutlined, EditOutlined, KeyOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import React from 'react'
import { api, errMsg, type Paged } from '../../api/client'
import { PageHeader } from '../../components/common'
import { fmtDateTime } from '../../lib/format'

interface Client { id: string; clientId: string; name: string; scopes: string[]; isActive: boolean; createdAt: string; lastUsedAt?: string; calls24h: number }
interface Scope { code: string; name: string }
interface Secret { id: string; clientId: string; clientSecret: string; apiKey: string }
interface Call { at: string; clientId?: string; method: string; path: string; status: number; durationMs: number; ip?: string }

/** §18 API tích hợp LGSP: cấp khóa (API key / OAuth2 client credentials), phạm vi, nhật ký gọi. */
export default function ApiClientsPage() {
  const { message } = App.useApp()
  const clients = useQuery({ queryKey: ['api-clients'], queryFn: async () => (await api.get<Client[]>('/api-clients')).data })
  const scopes = useQuery({ queryKey: ['api-scopes'], queryFn: async () => (await api.get<Scope[]>('/api-clients/scopes')).data })
  const [filter, setFilter] = React.useState<string>()
  const [page, setPage] = React.useState(1)
  const calls = useQuery({
    queryKey: ['api-calls', filter, page],
    queryFn: async () => (await api.get<Paged<Call>>('/api-clients/calls', { params: { clientId: filter, page, pageSize: 20 } })).data,
  })
  const [edit, setEdit] = React.useState<Partial<Client> | null>(null)
  const [secret, setSecret] = React.useState<Secret | null>(null)
  const [form] = Form.useForm()
  const scopeName = (c: string) => scopes.data?.find((s) => s.code === c)?.name ?? c

  const save = async () => {
    const v = await form.validateFields()
    try {
      if (edit?.id) {
        await api.put(`/api-clients/${edit.id}`, v)
        message.success('Đã lưu')
      } else {
        setSecret((await api.post<Secret>('/api-clients', v)).data)
      }
      setEdit(null)
      clients.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }
  const rotate = async (c: Client) => {
    try {
      setSecret((await api.post<Secret>(`/api-clients/${c.id}/rotate-secret`)).data)
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <>
      <PageHeader
        title="API tích hợp LGSP"
        sub="Cấp khóa cho hệ thống kết nối (LGSP tỉnh, CSDL quốc gia về dân cư); gọi /api/integration/v1 bằng tiêu đề X-Api-Key hoặc OAuth2 client credentials"
        extra={<Button type="primary" icon={<PlusOutlined />} onClick={() => { setEdit({}); form.setFieldsValue({ name: '', scopes: ['addresses.read'], isActive: true }) }}>Cấp khóa mới</Button>}
      />
      <Tabs
        items={[
          {
            key: 'clients', label: 'Khóa API',
            children: (
              <Card>
                <Table<Client>
                  rowKey="id" loading={clients.isLoading} dataSource={clients.data ?? []} pagination={false}
                  columns={[
                    { title: 'Hệ thống kết nối', dataIndex: 'name', render: (v, r) => <Space direction="vertical" size={0}><b>{v}</b><Typography.Text code copyable>{r.clientId}</Typography.Text></Space> },
                    { title: 'Phạm vi', dataIndex: 'scopes', render: (v: string[]) => v.map((s) => <Tag key={s} title={scopeName(s)}>{s}</Tag>) },
                    { title: 'Trạng thái', dataIndex: 'isActive', width: 120, render: (v) => (v ? <Tag color="success">Đang dùng</Tag> : <Tag>Đã khóa</Tag>) },
                    { title: 'Gọi 24 giờ', dataIndex: 'calls24h', width: 100, align: 'right' },
                    { title: 'Dùng lần cuối', dataIndex: 'lastUsedAt', width: 150, render: fmtDateTime },
                    {
                      title: '', key: 'a', width: 200, align: 'right',
                      render: (_, r) => (
                        <Space>
                          <Button size="small" icon={<EditOutlined />} onClick={() => { setEdit(r); form.setFieldsValue({ name: r.name, scopes: r.scopes, isActive: r.isActive }) }} />
                          <Popconfirm title="Cấp bí mật mới? Bí mật cũ hết hiệu lực ngay." onConfirm={() => rotate(r)}>
                            <Button size="small" icon={<KeyOutlined />}>Đổi bí mật</Button>
                          </Popconfirm>
                          <Popconfirm title="Xóa khóa này?" onConfirm={async () => { await api.delete(`/api-clients/${r.id}`); clients.refetch() }}>
                            <Button size="small" danger type="text" icon={<DeleteOutlined />} />
                          </Popconfirm>
                        </Space>
                      ),
                    },
                  ]}
                />
              </Card>
            ),
          },
          {
            key: 'calls', label: 'Nhật ký gọi API',
            children: (
              <Card>
                <Select allowClear placeholder="Lọc theo hệ thống" style={{ width: 280, marginBottom: 12 }} value={filter}
                  onChange={(v) => { setFilter(v); setPage(1) }} options={(clients.data ?? []).map((c) => ({ value: c.id, label: c.name }))} />
                <Table<Call>
                  rowKey={(r) => r.at + r.path} size="small" loading={calls.isLoading} dataSource={calls.data?.items ?? []}
                  pagination={{ current: page, pageSize: 20, total: calls.data?.total, onChange: setPage, showSizeChanger: false }}
                  columns={[
                    { title: 'Thời điểm', dataIndex: 'at', width: 150, render: fmtDateTime },
                    { title: 'Hệ thống', dataIndex: 'clientId', width: 150, render: (v) => v ?? <Typography.Text type="secondary">(chưa xác thực)</Typography.Text> },
                    { title: 'Yêu cầu', dataIndex: 'path', render: (v, r) => <Typography.Text code>{r.method} {v}</Typography.Text> },
                    { title: 'Kết quả', dataIndex: 'status', width: 90, render: (v: number) => <Tag color={v < 300 ? 'success' : v < 500 ? 'warning' : 'error'}>{v}</Tag> },
                    { title: 'Thời gian', dataIndex: 'durationMs', width: 90, align: 'right', render: (v) => `${v} ms` },
                    { title: 'IP', dataIndex: 'ip', width: 130 },
                  ]}
                />
              </Card>
            ),
          },
          {
            key: 'doc', label: 'Hướng dẫn kết nối',
            children: (
              <Card>
                <Typography.Paragraph>Tài liệu đầy đủ: <Typography.Text code>docs/API.md</Typography.Text>, Swagger tại <a href="/api/docs" target="_blank" rel="noreferrer">/api/docs</a>.</Typography.Paragraph>
                <Typography.Paragraph>
                  <pre style={{ whiteSpace: 'pre-wrap' }}>{`# Cách 1: API key
curl -H "X-Api-Key: <clientId>.<clientSecret>" ${location.origin}/api/integration/v1/addresses?communeCode=TANAN&pageSize=100

# Cách 2: OAuth2 client credentials (token 60 phút)
curl -X POST ${location.origin}/api/integration/v1/oauth/token \\
  -d grant_type=client_credentials -d client_id=<clientId> -d client_secret=<clientSecret>
curl -H "Authorization: Bearer <access_token>" ${location.origin}/api/integration/v1/changes?since=2026-01-01T00:00:00Z`}</pre>
                </Typography.Paragraph>
                <Typography.Paragraph type="secondary">
                  Dịch vụ: GET addresses, GET addresses/{'{houseCode}'}, POST address-lookup, GET streets, GET admin-units, GET changes?since=. Dữ liệu trả về không chứa thông tin cá nhân (họ tên, CCCD, SĐT).
                </Typography.Paragraph>
              </Card>
            ),
          },
        ]}
      />

      <Modal open={!!edit} title={edit?.id ? 'Sửa khóa API' : 'Cấp khóa API mới'} okText="Lưu" cancelText="Hủy" onOk={save} onCancel={() => setEdit(null)} destroyOnHidden>
        <Form form={form} layout="vertical">
          <Form.Item name="name" label="Tên hệ thống kết nối" rules={[{ required: true, message: 'Nhập tên' }]}>
            <Input placeholder="VD: LGSP tỉnh Tây Ninh" maxLength={200} />
          </Form.Item>
          <Form.Item name="scopes" label="Phạm vi được phép" rules={[{ required: true, message: 'Chọn ít nhất một phạm vi' }]}>
            <Checkbox.Group style={{ display: 'flex', flexDirection: 'column', gap: 6 }}
              options={(scopes.data ?? []).map((s) => ({ value: s.code, label: <span><Typography.Text code>{s.code}</Typography.Text> {s.name}</span> }))} />
          </Form.Item>
          <Form.Item name="isActive" label="Đang sử dụng" valuePropName="checked"><Switch /></Form.Item>
        </Form>
      </Modal>

      <Modal open={!!secret} title="Thông tin xác thực" footer={<Button type="primary" onClick={() => setSecret(null)}>Tôi đã lưu lại</Button>} closable={false} maskClosable={false}>
        <Alert type="warning" showIcon style={{ marginBottom: 12 }} message="Bí mật chỉ hiển thị một lần" description="Hệ thống chỉ lưu bản băm. Hãy chuyển cho đơn vị kết nối qua kênh an toàn." />
        <Typography.Paragraph>Client ID: <Typography.Text code copyable>{secret?.clientId}</Typography.Text></Typography.Paragraph>
        <Typography.Paragraph>Client secret: <Typography.Text code copyable>{secret?.clientSecret}</Typography.Text></Typography.Paragraph>
        <Typography.Paragraph>API key (X-Api-Key): <Typography.Text code copyable style={{ wordBreak: 'break-all' }}>{secret?.apiKey}</Typography.Text></Typography.Paragraph>
      </Modal>
    </>
  )
}
