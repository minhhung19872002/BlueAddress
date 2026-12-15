import React from 'react'
import { useNavigate } from 'react-router-dom'
import { Badge, Button, Empty, List, Popover, Space, Typography, App } from 'antd'
import { BellOutlined, CheckOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import * as signalR from '@microsoft/signalr'
import { api } from '../api/client'
import { useAuth } from '../stores/auth'
import { fmtDateTime } from '../lib/format'

interface Noti {
  id: string
  title: string
  body?: string
  link?: string
  isRead: boolean
  createdAt: string
  type: string
}

/** TB-01: bell with unread count, list, mark read, realtime via SignalR. */
export default function NotificationBell() {
  const qc = useQueryClient()
  const nav = useNavigate()
  const { notification } = App.useApp()
  const token = useAuth((s) => s.token)
  const [open, setOpen] = React.useState(false)
  const q = useQuery({
    queryKey: ['notifications', 'bell'],
    queryFn: async () => (await api.get<{ unread: number; items: Noti[] }>('/notifications/summary')).data,
    refetchInterval: 60_000,
  })

  React.useEffect(() => {
    if (!token) return
    const conn = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/notifications', { accessTokenFactory: () => useAuth.getState().token ?? '' })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build()
    conn.on('notification', (n: Noti) => {
      qc.invalidateQueries({ queryKey: ['notifications'] })
      notification.info({ message: n.title, description: n.body, placement: 'bottomRight' })
    })
    conn.on('changed', (e: { topic: string }) => {
      // BC-01: dashboard and lists refresh right after approvals.
      qc.invalidateQueries({ queryKey: ['dashboard'] })
      if (e.topic === 'houses') qc.invalidateQueries({ queryKey: ['houses'] })
      qc.invalidateQueries({ queryKey: ['reports'] })
    })
    conn.start().catch(() => undefined)
    return () => {
      conn.stop().catch(() => undefined)
    }
  }, [token]) // eslint-disable-line react-hooks/exhaustive-deps

  const markAll = async () => {
    await api.post('/notifications/read-all')
    qc.invalidateQueries({ queryKey: ['notifications'] })
  }
  const openItem = async (n: Noti) => {
    if (!n.isRead) await api.post(`/notifications/${n.id}/read`)
    qc.invalidateQueries({ queryKey: ['notifications'] })
    setOpen(false)
    if (n.link) nav(n.link)
  }

  const content = (
    <div style={{ width: 360, maxWidth: '85vw' }}>
      <Space style={{ width: '100%', justifyContent: 'space-between', marginBottom: 8 }}>
        <Typography.Text strong>Thông báo</Typography.Text>
        <Space>
          <Button size="small" icon={<CheckOutlined />} onClick={markAll}>
            Đánh dấu tất cả đã đọc
          </Button>
          <Button size="small" type="link" onClick={() => { setOpen(false); nav('/notifications') }}>
            Xem tất cả
          </Button>
        </Space>
      </Space>
      {q.data?.items.length ? (
        <List
          size="small"
          style={{ maxHeight: 420, overflow: 'auto' }}
          dataSource={q.data.items}
          renderItem={(n) => (
            <List.Item onClick={() => openItem(n)} style={{ cursor: 'pointer', opacity: n.isRead ? 0.6 : 1 }}>
              <List.Item.Meta
                title={<span style={{ fontWeight: n.isRead ? 400 : 600 }}>{n.title}</span>}
                description={
                  <>
                    <div>{n.body}</div>
                    <Typography.Text type="secondary" style={{ fontSize: 11 }}>
                      {fmtDateTime(n.createdAt)}
                    </Typography.Text>
                  </>
                }
              />
            </List.Item>
          )}
        />
      ) : (
        <Empty description="Không có thông báo" />
      )}
    </div>
  )

  return (
    <Popover content={content} trigger="click" open={open} onOpenChange={setOpen} placement="bottomRight">
      <Badge count={q.data?.unread ?? 0} size="small" overflowCount={99}>
        <Button type="text" icon={<BellOutlined style={{ fontSize: 18 }} />} aria-label="Thông báo" data-testid="bell" />
      </Badge>
    </Popover>
  )
}
