import React from 'react'
import { useAuth } from '../stores/auth'
import { Card, Typography } from 'antd'

const Dashboard = React.lazy(() => import('./DashboardPage'))

/** Home: dashboard for users with dashboard.view, otherwise a welcome card. */
export default function HomePage() {
  const { me, can } = useAuth()
  if (can('dashboard.view')) return <Dashboard />
  return (
    <Card>
      <Typography.Title level={4}>Xin chào, {me?.fullName}</Typography.Title>
      <Typography.Paragraph>
        Vai trò: {me?.roles.join(', ')} — Phạm vi dữ liệu: {me?.scope.description}
      </Typography.Paragraph>
      <Typography.Paragraph type="secondary">Chọn chức năng ở menu bên trái để bắt đầu làm việc.</Typography.Paragraph>
    </Card>
  )
}
