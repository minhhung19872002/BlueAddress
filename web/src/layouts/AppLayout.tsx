import React from 'react'
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { App, Avatar, Button, Drawer, Dropdown, Grid, Layout, Menu, Space, Switch, Tooltip, Typography, theme } from 'antd'
import {
  ApartmentOutlined, AuditOutlined, BarChartOutlined, BellOutlined, BulbOutlined, CloudServerOutlined, DashboardOutlined,
  DatabaseOutlined, EnvironmentOutlined, FileDoneOutlined, FileSearchOutlined, HomeOutlined, ImportOutlined, KeyOutlined,
  LogoutOutlined, MenuFoldOutlined, MenuUnfoldOutlined, MessageOutlined, NodeIndexOutlined, NumberOutlined, ProfileOutlined,
  SafetyCertificateOutlined, SettingOutlined, TagsOutlined, TeamOutlined, ToolOutlined, UserOutlined, WarningOutlined,
  ApiOutlined, CarryOutOutlined, CheckSquareOutlined, BranchesOutlined, SaveOutlined, UnorderedListOutlined, UndoOutlined,
} from '@ant-design/icons'
import { api, errMsg } from '../api/client'
import { useAuth, useUi } from '../stores/auth'
import { usePublicConfig } from '../lib/meta'
import NotificationBell from '../components/NotificationBell'

const { Header, Sider, Content } = Layout

interface Item {
  key: string
  label: string
  icon?: React.ReactNode
  perms?: string[]
  children?: Item[]
}

const MENU: Item[] = [
  { key: '/', label: 'Bảng điều khiển', icon: <DashboardOutlined />, perms: ['dashboard.view'] },
  { key: '/map', label: 'Bản đồ số', icon: <EnvironmentOutlined />, perms: ['house.view'] },
  {
    key: 'hs', label: 'Hồ sơ số nhà', icon: <HomeOutlined />, perms: ['house.view'],
    children: [
      { key: '/houses', label: 'Danh sách hồ sơ', icon: <UnorderedListOutlined />, perms: ['house.view'] },
      { key: '/houses/new', label: 'Lập hồ sơ mới', icon: <HomeOutlined />, perms: ['house.create'] },
      { key: '/warnings', label: 'Cảnh báo trùng/sai quy tắc', icon: <WarningOutlined />, perms: ['house.view'] },
      { key: '/import', label: 'Nhập dữ liệu Excel/GeoJSON', icon: <ImportOutlined />, perms: ['catalog.import'] },
    ],
  },
  { key: '/plans', label: 'Phương án đánh số', icon: <NumberOutlined />, perms: ['plan.view'] },
  { key: '/plates', label: 'Biển số nhà', icon: <TagsOutlined />, perms: ['plate.view'] },
  {
    key: 'field', label: 'Khảo sát & thi công', icon: <CarryOutOutlined />,
    perms: ['survey.campaign.manage', 'install.campaign.manage', 'survey.accept', 'install.accept', 'survey.task.execute', 'install.task.execute'],
    children: [
      { key: '/campaigns', label: 'Đợt triển khai', icon: <BranchesOutlined />, perms: ['survey.campaign.manage', 'install.campaign.manage', 'survey.accept', 'install.accept'] },
      { key: '/tasks', label: 'Nhiệm vụ', icon: <ProfileOutlined />, perms: ['survey.campaign.manage', 'install.campaign.manage', 'survey.task.execute', 'install.task.execute', 'survey.accept', 'install.accept'] },
      { key: '/acceptance', label: 'Nghiệm thu', icon: <CheckSquareOutlined />, perms: ['survey.accept', 'install.accept'] },
      { key: '/survey-stats', label: 'Thống kê khảo sát, gắn biển', icon: <BarChartOutlined />, perms: ['survey.campaign.manage', 'install.campaign.manage', 'survey.accept', 'install.accept', 'report.view', 'survey.task.execute', 'install.task.execute'] },
    ],
  },
  { key: '/dossiers', label: 'Hồ sơ hành chính', icon: <FileDoneOutlined />, perms: ['dossier.receive', 'dossier.process', 'dossier.approve', 'dossier.sign'] },
  { key: '/feedback', label: 'Phản ánh người dân', icon: <MessageOutlined />, perms: ['feedback.handle'] },
  { key: '/reports', label: 'Báo cáo', icon: <BarChartOutlined />, perms: ['report.view'] },
  {
    key: 'dm', label: 'Danh mục', icon: <DatabaseOutlined />, perms: ['catalog.streets.view', 'catalog.adminunits.manage', 'catalog.lists.manage'],
    children: [
      { key: '/admin-units', label: 'Đơn vị hành chính', icon: <ApartmentOutlined />, perms: ['catalog.adminunits.manage', 'catalog.streets.view'] },
      { key: '/streets', label: 'Đường, hẻm', icon: <NodeIndexOutlined />, perms: ['catalog.streets.view'] },
      { key: '/street-reconcile', label: 'Đối soát tên đường', icon: <FileSearchOutlined />, perms: ['catalog.streets.manage'] },
      { key: '/street-signs', label: 'Biển tên đường', icon: <TagsOutlined />, perms: ['catalog.streets.view'] },
      { key: '/catalogs', label: 'Danh mục dùng chung', icon: <DatabaseOutlined />, perms: ['catalog.lists.manage'] },
    ],
  },
  {
    key: 'qt', label: 'Quản trị hệ thống', icon: <SettingOutlined />,
    perms: ['system.users.view', 'system.roles.manage', 'system.audit.view', 'system.settings.manage', 'system.monitor.view', 'system.backup.manage'],
    children: [
      { key: '/admin/users', label: 'Người dùng', icon: <TeamOutlined />, perms: ['system.users.view'] },
      { key: '/admin/departments', label: 'Phòng ban', icon: <ApartmentOutlined />, perms: ['system.departments.manage', 'system.users.view'] },
      { key: '/admin/roles', label: 'Vai trò & phân quyền', icon: <SafetyCertificateOutlined />, perms: ['system.roles.manage'] },
      { key: '/admin/audit', label: 'Nhật ký hệ thống', icon: <AuditOutlined />, perms: ['system.audit.view'] },
      { key: '/admin/settings', label: 'Cấu hình hệ thống', icon: <ToolOutlined />, perms: ['system.settings.manage'] },
      { key: '/admin/monitor', label: 'Giám sát hệ thống', icon: <CloudServerOutlined />, perms: ['system.monitor.view'] },
      { key: '/admin/backups', label: 'Sao lưu, phục hồi', icon: <SaveOutlined />, perms: ['system.backup.manage'] },
      { key: '/admin/api-clients', label: 'API tích hợp LGSP', icon: <ApiOutlined />, perms: ['system.api_clients.manage'] },
    ],
  },
]

function filterMenu(items: Item[], can: (...p: string[]) => boolean): Item[] {
  return items
    .filter((i) => !i.perms || can(...i.perms))
    .map((i) => (i.children ? { ...i, children: filterMenu(i.children, can) } : i))
    .filter((i) => !i.children || i.children.length > 0)
}

export default function AppLayout() {
  const { me, can, clear } = useAuth()
  const { dark, toggleDark, collapsed, setCollapsed } = useUi()
  const nav = useNavigate()
  const loc = useLocation()
  const cfg = usePublicConfig()
  const screens = Grid.useBreakpoint()
  const mobile = !screens.md
  const [drawer, setDrawer] = React.useState(false)
  const { token } = theme.useToken()

  const items = React.useMemo(() => filterMenu(MENU, can), [me]) // eslint-disable-line react-hooks/exhaustive-deps
  const toAnt = (list: Item[]): any[] =>
    list.map((i) => ({ key: i.key, icon: i.icon, label: i.children ? i.label : <Link to={i.key}>{i.label}</Link>, children: i.children ? toAnt(i.children) : undefined }))

  const selected = React.useMemo(() => {
    const flat: string[] = []
    const walk = (l: Item[]) => l.forEach((i) => (i.children ? walk(i.children) : flat.push(i.key)))
    walk(items)
    const match = flat.filter((k) => (k === '/' ? loc.pathname === '/' : loc.pathname === k || loc.pathname.startsWith(k + '/'))).sort((a, b) => b.length - a.length)
    return match.slice(0, 1)
  }, [loc.pathname, items])

  const logout = async (all = false) => {
    try {
      if (all) await api.post('/auth/logout-all')
      await api.post('/auth/logout', {}, { withCredentials: true })
    } catch {
      /* ignore */
    }
    clear()
    nav('/login')
  }

  const menu = (
    <Menu
      mode="inline"
      theme={dark ? 'dark' : 'light'}
      selectedKeys={selected}
      defaultOpenKeys={['hs', 'field', 'dm', 'qt']}
      items={toAnt(items)}
      onClick={() => setDrawer(false)}
      style={{ borderInlineEnd: 0 }}
    />
  )

  const brand = (
    <Link to="/" style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '14px 16px', color: 'inherit' }}>
      <img src={cfg.data?.logoUrl || '/favicon.svg'} alt="logo" style={{ width: 30, height: 30, objectFit: 'contain' }} />
      {(!collapsed || mobile) && (
        <div style={{ lineHeight: 1.1 }}>
          <div style={{ fontWeight: 700, color: token.colorPrimary }}>BlueAddress</div>
          <div style={{ fontSize: 11, opacity: 0.7 }}>Quản lý số nhà</div>
        </div>
      )}
    </Link>
  )

  return (
    <Layout style={{ minHeight: '100vh' }}>
      {mobile ? (
        <Drawer open={drawer} onClose={() => setDrawer(false)} placement="left" width={270} styles={{ body: { padding: 0 } }} title={brand}>
          {menu}
        </Drawer>
      ) : (
        <Sider
          collapsible
          collapsed={collapsed}
          onCollapse={setCollapsed}
          width={250}
          theme={dark ? 'dark' : 'light'}
          trigger={null}
          style={{ borderRight: `1px solid ${token.colorBorderSecondary}`, overflow: 'auto', height: '100vh', position: 'sticky', top: 0 }}
        >
          {brand}
          {menu}
        </Sider>
      )}
      <Layout>
        <Header
          style={{
            background: token.colorBgContainer, padding: '0 12px', display: 'flex', alignItems: 'center', gap: 8,
            borderBottom: `1px solid ${token.colorBorderSecondary}`, position: 'sticky', top: 0, zIndex: 10, height: 56,
          }}
        >
          <Button
            type="text"
            icon={mobile ? <MenuUnfoldOutlined /> : collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
            onClick={() => (mobile ? setDrawer(true) : setCollapsed(!collapsed))}
            aria-label="Thu gọn menu"
          />
          <Typography.Text strong ellipsis style={{ flex: 1, fontSize: mobile ? 13 : 15 }}>
            {cfg.data?.unitName ?? 'BlueAddress'}
          </Typography.Text>
          <Space size={mobile ? 4 : 12}>
            {cfg.data?.demoMode && can('system.settings.manage') && <DemoResetButton compact={mobile} />}
            <Tooltip title={dark ? 'Chế độ sáng' : 'Chế độ tối'}>
              <Switch checked={dark} onChange={toggleDark} checkedChildren={<BulbOutlined />} unCheckedChildren={<BulbOutlined />} aria-label="Chế độ tối" />
            </Tooltip>
            <NotificationBell />
            <Dropdown
              menu={{
                items: [
                  { key: 'p', icon: <UserOutlined />, label: 'Tài khoản cá nhân', onClick: () => nav('/profile') },
                  { key: 'k', icon: <KeyOutlined />, label: 'Đổi mật khẩu', onClick: () => nav('/profile?tab=password') },
                  { type: 'divider' },
                  { key: 'o', icon: <LogoutOutlined />, label: 'Đăng xuất', onClick: () => logout(false) },
                  { key: 'oa', icon: <LogoutOutlined />, danger: true, label: 'Đăng xuất khỏi tất cả thiết bị', onClick: () => logout(true) },
                ],
              }}
            >
              <Space style={{ cursor: 'pointer' }} data-testid="user-menu">
                <Avatar src={me?.avatarUrl} icon={<UserOutlined />} style={{ background: token.colorPrimary }} />
                {!mobile && (
                  <div style={{ lineHeight: 1.15 }}>
                    <div style={{ fontWeight: 600 }}>{me?.fullName}</div>
                    <div style={{ fontSize: 11, opacity: 0.65 }}>{me?.roles.join(', ')}</div>
                  </div>
                )}
              </Space>
            </Dropdown>
          </Space>
        </Header>
        <Content style={{ padding: mobile ? 8 : 16, minWidth: 0 }}>
          <Outlet />
        </Content>
        <BellOutlined style={{ display: 'none' }} />
      </Layout>
    </Layout>
  )
}

/** §15 Chế độ trình diễn: khôi phục dữ liệu seed (< 30 giây). Chỉ hiện khi máy chủ chạy ASPNETCORE_ENVIRONMENT=Demo. */
function DemoResetButton({ compact }: { compact?: boolean }) {
  const { modal, message } = App.useApp()
  const [busy, setBusy] = React.useState(false)
  const reset = () =>
    modal.confirm({
      title: 'Đặt lại dữ liệu demo?',
      content: 'Mọi thay đổi từ lúc khởi tạo sẽ mất; dữ liệu trở về trạng thái seed ban đầu.',
      okText: 'Đặt lại', okButtonProps: { danger: true }, cancelText: 'Hủy',
      onOk: async () => {
        setBusy(true)
        try {
          const r = (await api.post<{ message: string }>('/demo/reset')).data
          message.success(r.message)
          setTimeout(() => window.location.assign('/'), 800)
        } catch (e) {
          message.error(errMsg(e))
        } finally {
          setBusy(false)
        }
      },
    })
  return (
    <Tooltip title="Đặt lại dữ liệu demo">
      <Button danger size="small" icon={<UndoOutlined />} loading={busy} onClick={reset} data-testid="demo-reset">{compact ? null : 'Đặt lại demo'}</Button>
    </Tooltip>
  )
}
