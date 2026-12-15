import React from 'react'
import { useNavigate } from 'react-router-dom'
import { Button, Card, DatePicker, Form, Input, List, Modal, Select, Space, Table, Tabs, Tag, App } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { api, errMsg } from '../api/client'
import { fmtDateTime } from '../lib/format'
import { PageHeader } from '../components/common'
import { useAuth } from '../stores/auth'

/** TB-01 danh sách thông báo; TB-02 nhắc việc thủ công. */
export default function NotificationsPage() {
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const [page, setPage] = React.useState(1)
  const q = useQuery({ queryKey: ['notifications', 'list', page], queryFn: async () => (await api.get('/notifications', { params: { page, pageSize: 20 } })).data })
  const rem = useQuery({ queryKey: ['reminders'], queryFn: async () => (await api.get('/reminders')).data })
  const users = useQuery({ queryKey: ['users', 'all'], queryFn: async () => (await api.get('/users', { params: { pageSize: 500 } })).data.items, enabled: can('system.users.view', 'survey.task.assign', 'dossier.assign') })
  const [open, setOpen] = React.useState(false)
  const [form] = Form.useForm()

  const create = async () => {
    const v = await form.validateFields()
    try {
      await api.post('/reminders', { ...v, dueAt: v.dueAt.toISOString() })
      message.success('Đã tạo nhắc việc')
      setOpen(false)
      form.resetFields()
      rem.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <>
      <PageHeader
        title="Thông báo & nhắc việc"
        extra={
          <>
            <Button onClick={async () => { await api.post('/notifications/read-all'); qc.invalidateQueries({ queryKey: ['notifications'] }) }}>Đánh dấu tất cả đã đọc</Button>
            <Button type="primary" onClick={() => setOpen(true)}>
              Tạo nhắc việc
            </Button>
          </>
        }
      />
      <Tabs
        items={[
          {
            key: 'n',
            label: 'Thông báo',
            children: (
              <Card>
                <List
                  loading={q.isLoading}
                  dataSource={q.data?.items ?? []}
                  pagination={{ current: page, total: q.data?.total, pageSize: 20, onChange: setPage }}
                  renderItem={(n: { id: string; title: string; body?: string; link?: string; isRead: boolean; createdAt: string; type: string }) => (
                    <List.Item
                      style={{ cursor: n.link ? 'pointer' : undefined }}
                      onClick={async () => {
                        if (!n.isRead) await api.post(`/notifications/${n.id}/read`)
                        qc.invalidateQueries({ queryKey: ['notifications'] })
                        if (n.link) nav(n.link)
                      }}
                      extra={<span style={{ fontSize: 12, opacity: 0.7 }}>{fmtDateTime(n.createdAt)}</span>}
                    >
                      <List.Item.Meta title={<Space>{!n.isRead && <Tag color="blue">Mới</Tag>}{n.title}</Space>} description={n.body} />
                    </List.Item>
                  )}
                />
              </Card>
            ),
          },
          {
            key: 'r',
            label: 'Nhắc việc',
            children: (
              <Card>
                <Table
                  rowKey="id"
                  size="small"
                  dataSource={rem.data ?? []}
                  columns={[
                    { title: 'Nội dung', dataIndex: 'content' },
                    { title: 'Người nhận', dataIndex: 'userName' },
                    { title: 'Hạn', dataIndex: 'dueAt', render: fmtDateTime },
                    { title: 'Trạng thái', render: (_: unknown, r: any) => (r.isDone ? <Tag color="green">Đã xong</Tag> : dayjs(r.dueAt).isBefore(dayjs()) ? <Tag color="red">Quá hạn</Tag> : <Tag color="gold">Chưa xong</Tag>) },
                    {
                      title: '',
                      render: (_: unknown, r: any) =>
                        !r.isDone && (
                          <Button size="small" onClick={async () => { await api.post(`/reminders/${r.id}/done`); rem.refetch() }}>
                            Hoàn thành
                          </Button>
                        ),
                    },
                  ]}
                />
              </Card>
            ),
          },
        ]}
      />
      <Modal open={open} title="Tạo nhắc việc" onOk={create} onCancel={() => setOpen(false)} okText="Tạo" cancelText="Hủy">
        <Form form={form} layout="vertical">
          <Form.Item name="userId" label="Người nhận" rules={[{ required: true, message: 'Chọn người nhận' }]}>
            <Select showSearch optionFilterProp="label" options={(users.data ?? []).map((u: { id: string; fullName: string; username: string }) => ({ value: u.id, label: `${u.fullName} (${u.username})` }))} />
          </Form.Item>
          <Form.Item name="content" label="Nội dung" rules={[{ required: true, message: 'Nhập nội dung' }]}>
            <Input.TextArea rows={3} />
          </Form.Item>
          <Form.Item name="dueAt" label="Hạn" rules={[{ required: true, message: 'Chọn hạn' }]}>
            <DatePicker showTime format="DD/MM/YYYY HH:mm" style={{ width: '100%' }} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
