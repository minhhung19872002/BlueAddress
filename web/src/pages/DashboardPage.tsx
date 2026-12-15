import { Card, Typography } from 'antd'
import { useAuth } from '../stores/auth'

/** BC-01 placeholder — replaced by the full dashboard in phase 7. */
export default function DashboardPage() {
  const me = useAuth((s) => s.me)
  return (
    <Card>
      <Typography.Title level={4}>Xin chào, {me?.fullName}</Typography.Title>
      <Typography.Paragraph>Phạm vi dữ liệu: {me?.scope.description}</Typography.Paragraph>
    </Card>
  )
}
