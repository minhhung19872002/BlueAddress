import React from 'react'
import { App, Button, Card, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, Upload, TreeSelect } from 'antd'
import { PlusOutlined, LockOutlined, UnlockOutlined, KeyOutlined, FileExcelOutlined, UploadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { api, clean, download, errMsg, type Paged } from '../../api/client'
import { fmtDateTime } from '../../lib/format'
import { PageHeader } from '../../components/common'
import { useAdminUnits, useEnums } from '../../lib/meta'
import { useAuth } from '../../stores/auth'

interface UserRow {
  id: string
  username: string
  fullName: string
  email?: string
  phone?: string
  accountLevel: string
  adminUnitId?: string
  adminUnit?: string
  departmentId?: string
  department?: string
  isLocked: boolean
  lockReason?: string
  lastLoginAt?: string
  lockoutEnd?: string
  roles: { roleId: string; name: string; code: string }[]
}

/** QT-03 Quản lý người dùng. */
export default function UsersPage() {
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const manage = can('system.users.manage')
  const { options, label } = useEnums()
  const units = useAdminUnits()
  const [filters, setFilters] = React.useState<Record<string, unknown>>({ page: 1, pageSize: 20 })
  const q = useQuery({ queryKey: ['users', filters], queryFn: async () => (await api.get<Paged<UserRow>>('/users', { params: clean(filters) })).data })
  const roles = useQuery({ queryKey: ['roles'], queryFn: async () => (await api.get('/roles')).data })
  const deps = useQuery({ queryKey: ['departments'], queryFn: async () => (await api.get('/departments')).data })
  const [edit, setEdit] = React.useState<Partial<UserRow> | null>(null)
  const [form] = Form.useForm()

  const unitTree = React.useMemo(() => {
    const list = units.data ?? []
    const build = (pid?: string): any[] => list.filter((u) => (u.parentId ?? undefined) === pid).map((u) => ({ value: u.id, title: u.name, children: build(u.id) }))
    return build(undefined)
  }, [units.data])

  const openEdit = (u?: UserRow) => {
    setEdit(u ?? {})
    form.setFieldsValue(u ? { ...u, roleIds: u.roles.map((r) => r.roleId) } : { accountLevel: 'Commune', roleIds: [] })
  }
  const save = async () => {
    const v = await form.validateFields()
    try {
      if (edit?.id) await api.put(`/users/${edit.id}`, v)
      else await api.post('/users', v)
      message.success('Đã lưu người dùng')
      setEdit(null)
      q.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }
  const toggleLock = (u: UserRow) => {
    if (u.isLocked) return api.post(`/users/${u.id}/lock`, { locked: false }).then(() => q.refetch())
    let reason = ''
    Modal.confirm({
      title: `Khóa tài khoản ${u.username}?`,
      content: <Input placeholder="Lý do khóa" onChange={(e) => (reason = e.target.value)} />,
      okText: 'Khóa',
      cancelText: 'Hủy',
      onOk: async () => {
        try {
          await api.post(`/users/${u.id}/lock`, { locked: true, reason })
          q.refetch()
        } catch (e) {
          message.error(errMsg(e))
          throw e
        }
      },
    })
  }
  const resetPw = (u: UserRow) => {
    let pw = ''
    Modal.confirm({
      title: `Đặt lại mật khẩu cho ${u.username}`,
      content: <Input.Password placeholder="Mật khẩu mới (≥8 ký tự, hoa, thường, số)" onChange={(e) => (pw = e.target.value)} />,
      okText: 'Đặt lại',
      cancelText: 'Hủy',
      onOk: async () => {
        try {
          await api.post(`/users/${u.id}/reset-password`, { newPassword: pw })
          message.success('Đã đặt lại mật khẩu. Người dùng phải đổi mật khẩu khi đăng nhập.')
        } catch (e) {
          message.error(errMsg(e))
          throw e
        }
      },
    })
  }

  return (
    <>
      <PageHeader
        title="Quản lý người dùng"
        extra={
          <>
            <Button icon={<FileExcelOutlined />} onClick={() => download('/users/export', clean(filters), 'nguoi-dung.xlsx')}>
              Xuất Excel
            </Button>
            {manage && (
              <Upload
                accept=".xlsx"
                showUploadList={false}
                customRequest={async ({ file }) => {
                  const fd = new FormData()
                  fd.append('file', file as Blob)
                  try {
                    const r = await api.post('/users/import', fd)
                    message.success(`Đã nhập ${r.data.created} người dùng (mật khẩu mặc định ${r.data.defaultPassword})`)
                    if (r.data.errors.length) Modal.warning({ title: 'Một số dòng lỗi', content: r.data.errors.join('\n') })
                    q.refetch()
                  } catch (e) {
                    message.error(errMsg(e))
                  }
                }}
              >
                <Button icon={<UploadOutlined />}>Nhập từ Excel</Button>
              </Upload>
            )}
            {manage && (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>
                Thêm người dùng
              </Button>
            )}
          </>
        }
      />
      <Card>
        <Space wrap style={{ marginBottom: 12 }}>
          <Input.Search placeholder="Tìm tên, tài khoản, email" allowClear onSearch={(v) => setFilters((f) => ({ ...f, q: v, page: 1 }))} style={{ width: 240 }} />
          <Select allowClear placeholder="Cấp tài khoản" style={{ width: 170 }} options={options('AccountLevel')} onChange={(v) => setFilters((f) => ({ ...f, level: v, page: 1 }))} />
          <TreeSelect allowClear placeholder="Đơn vị" style={{ width: 200 }} treeData={unitTree} treeDefaultExpandAll onChange={(v) => setFilters((f) => ({ ...f, adminUnitId: v, page: 1 }))} />
          <Select allowClear placeholder="Phòng ban" style={{ width: 200 }} options={(deps.data ?? []).map((d: { id: string; name: string }) => ({ value: d.id, label: d.name }))} onChange={(v) => setFilters((f) => ({ ...f, departmentId: v, page: 1 }))} />
          <Select allowClear placeholder="Vai trò" style={{ width: 180 }} options={(roles.data ?? []).map((r: { id: string; name: string }) => ({ value: r.id, label: r.name }))} onChange={(v) => setFilters((f) => ({ ...f, roleId: v, page: 1 }))} />
          <Select allowClear placeholder="Trạng thái" style={{ width: 140 }} options={[{ value: false, label: 'Hoạt động' }, { value: true, label: 'Đã khóa' }]} onChange={(v) => setFilters((f) => ({ ...f, locked: v, page: 1 }))} />
        </Space>
        <Table<UserRow>
          rowKey="id"
          size="middle"
          loading={q.isLoading}
          dataSource={q.data?.items}
          scroll={{ x: 1000 }}
          onChange={(p, _f, s: any) => setFilters((f) => ({ ...f, page: p.current, pageSize: p.pageSize, sort: s.field, order: s.order }))}
          pagination={{ current: q.data?.page, pageSize: q.data?.pageSize, total: q.data?.total, showSizeChanger: true, showTotal: (t) => `${t} người dùng` }}
          columns={[
            { title: 'Tên đăng nhập', dataIndex: 'username', sorter: true },
            { title: 'Họ tên', dataIndex: 'fullName', sorter: true },
            { title: 'Cấp', dataIndex: 'accountLevel', render: (v) => label('AccountLevel', v) },
            { title: 'Đơn vị', dataIndex: 'adminUnit' },
            { title: 'Phòng ban', dataIndex: 'department' },
            { title: 'Vai trò', dataIndex: 'roles', render: (r: UserRow['roles']) => r.map((x) => <Tag key={x.roleId}>{x.name}</Tag>) },
            { title: 'Trạng thái', dataIndex: 'isLocked', render: (v, r) => (v ? <Tag color="red" title={r.lockReason}>Đã khóa</Tag> : <Tag color="green">Hoạt động</Tag>) },
            { title: 'Đăng nhập gần nhất', dataIndex: 'lastLoginAt', render: fmtDateTime, sorter: true },
            {
              title: 'Thao tác',
              fixed: 'right',
              render: (_, u) =>
                manage && (
                  <Space size={4}>
                    <Button size="small" onClick={() => openEdit(u)}>
                      Sửa
                    </Button>
                    <Button size="small" icon={u.isLocked ? <UnlockOutlined /> : <LockOutlined />} onClick={() => toggleLock(u)} title={u.isLocked ? 'Mở khóa' : 'Khóa'} />
                    <Button size="small" icon={<KeyOutlined />} onClick={() => resetPw(u)} title="Đặt lại mật khẩu" />
                    <Popconfirm title="Xóa người dùng này?" onConfirm={async () => { try { await api.delete(`/users/${u.id}`); q.refetch() } catch (e) { message.error(errMsg(e)) } }}>
                      <Button size="small" danger>
                        Xóa
                      </Button>
                    </Popconfirm>
                  </Space>
                ),
            },
          ]}
        />
      </Card>
      <Modal open={!!edit} title={edit?.id ? 'Sửa người dùng' : 'Thêm người dùng'} onOk={save} onCancel={() => setEdit(null)} okText="Lưu" cancelText="Hủy" width={640} destroyOnClose>
        <Form form={form} layout="vertical">
          <Space.Compact block>
            <Form.Item name="username" label="Tên đăng nhập" rules={[{ required: true, message: 'Bắt buộc' }]} style={{ flex: 1, marginRight: 8 }}>
              <Input disabled={!!edit?.id} />
            </Form.Item>
            <Form.Item name="fullName" label="Họ tên" rules={[{ required: true, message: 'Bắt buộc' }]} style={{ flex: 1 }}>
              <Input />
            </Form.Item>
          </Space.Compact>
          <Space.Compact block>
            <Form.Item name="email" label="Email" style={{ flex: 1, marginRight: 8 }} rules={[{ type: 'email', message: 'Email không hợp lệ' }]}>
              <Input />
            </Form.Item>
            <Form.Item name="phone" label="Điện thoại" style={{ flex: 1 }}>
              <Input />
            </Form.Item>
          </Space.Compact>
          <Form.Item name="accountLevel" label="Cấp tài khoản" rules={[{ required: true }]}>
            <Select options={options('AccountLevel')} />
          </Form.Item>
          <Form.Item noStyle shouldUpdate>
            {() =>
              form.getFieldValue('accountLevel') !== 'System' && (
                <Form.Item name="adminUnitId" label="Đơn vị hành chính (phạm vi dữ liệu)" rules={[{ required: true, message: 'Chọn đơn vị' }]}>
                  <TreeSelect treeData={unitTree} treeDefaultExpandAll />
                </Form.Item>
              )
            }
          </Form.Item>
          <Form.Item name="departmentId" label="Phòng ban">
            <Select allowClear options={(deps.data ?? []).map((d: { id: string; name: string }) => ({ value: d.id, label: d.name }))} />
          </Form.Item>
          <Form.Item name="roleIds" label="Vai trò">
            <Select mode="multiple" options={(roles.data ?? []).map((r: { id: string; name: string }) => ({ value: r.id, label: r.name }))} />
          </Form.Item>
          {!edit?.id && (
            <Form.Item name="password" label="Mật khẩu ban đầu" extra="Để trống sẽ dùng Matkhau@123. Người dùng phải đổi khi đăng nhập lần đầu.">
              <Input.Password />
            </Form.Item>
          )}
        </Form>
      </Modal>
    </>
  )
}
