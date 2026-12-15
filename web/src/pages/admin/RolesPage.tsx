import React from 'react'
import { App, Button, Card, Checkbox, Form, Input, Modal, Popconfirm, Space, Table, Tag, Tooltip } from 'antd'
import { FileExcelOutlined, FilePdfOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { api, download, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'

interface Role {
  id: string
  code: string
  name: string
  description?: string
  isSystem: boolean
  permissions: string[]
  users: number
}
interface Perm {
  code: string
  name: string
  group: string
}

/** QT-05 Vai trò và phân quyền — ma trận quyền (hàng = quyền nhóm theo phân hệ, cột = vai trò). */
export default function RolesPage() {
  const { message } = App.useApp()
  const roles = useQuery({ queryKey: ['roles'], queryFn: async () => (await api.get<Role[]>('/roles')).data })
  const perms = useQuery({ queryKey: ['permissions'], queryFn: async () => (await api.get<Perm[]>('/roles/permissions')).data })
  const [edit, setEdit] = React.useState<Partial<Role> | null>(null)
  const [form] = Form.useForm()

  const toggle = async (role: Role, perm: string, granted: boolean) => {
    try {
      await api.put('/roles/matrix', [{ roleId: role.id, permission: perm, granted }])
      roles.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }
  const save = async () => {
    const v = await form.validateFields()
    try {
      if (edit?.id) await api.put(`/roles/${edit.id}`, v)
      else await api.post('/roles', v)
      setEdit(null)
      roles.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const rows = React.useMemo(() => {
    const out: (Perm & { isGroup?: boolean; key: string })[] = []
    let g = ''
    for (const p of perms.data ?? []) {
      if (p.group !== g) {
        g = p.group
        out.push({ key: 'g:' + g, code: '', name: g, group: g, isGroup: true })
      }
      out.push({ ...p, key: p.code })
    }
    return out
  }, [perms.data])

  return (
    <>
      <PageHeader
        title="Vai trò và phân quyền"
        sub={`${perms.data?.length ?? 0} quyền × ${roles.data?.length ?? 0} vai trò`}
        extra={
          <>
            <Button icon={<FileExcelOutlined />} onClick={() => download('/roles/matrix/export', { format: 'xlsx' }, 'ma-tran-phan-quyen.xlsx')}>
              Xuất ma trận Excel
            </Button>
            <Button icon={<FilePdfOutlined />} onClick={() => download('/roles/matrix/export', { format: 'pdf' }, 'ma-tran-phan-quyen.pdf')}>
              Xuất ma trận PDF
            </Button>
            <Button type="primary" icon={<PlusOutlined />} onClick={() => { setEdit({}); form.resetFields() }}>
              Thêm vai trò
            </Button>
          </>
        }
      />
      <Card title="Danh sách vai trò" size="small" style={{ marginBottom: 12 }}>
        <Space wrap>
          {(roles.data ?? []).map((r) => (
            <Tag key={r.id} color={r.isSystem ? 'blue' : 'purple'} style={{ padding: '4px 8px' }}>
              <Space size={6}>
                <b>{r.name}</b>
                <span style={{ opacity: 0.7 }}>({r.users} người)</span>
                <a onClick={() => { setEdit(r); form.setFieldsValue(r) }}>Sửa</a>
                {!r.isSystem && (
                  <Popconfirm title="Xóa vai trò?" onConfirm={async () => { try { await api.delete(`/roles/${r.id}`); roles.refetch() } catch (e) { message.error(errMsg(e)) } }}>
                    <a style={{ color: '#ff4d4f' }}>Xóa</a>
                  </Popconfirm>
                )}
              </Space>
            </Tag>
          ))}
        </Space>
      </Card>
      <Card title="Ma trận phân quyền" size="small">
        <Table
          rowKey="key"
          size="small"
          loading={perms.isLoading || roles.isLoading}
          dataSource={rows}
          pagination={false}
          scroll={{ x: 300 + (roles.data?.length ?? 0) * 120, y: 'calc(100vh - 330px)' }}
          rowClassName={(r) => (r.isGroup ? 'ant-table-row-group' : '')}
          columns={[
            {
              title: 'Quyền',
              fixed: 'left',
              width: 300,
              render: (_, p) =>
                p.isGroup ? (
                  <b style={{ color: '#0b5cab' }}>{p.name}</b>
                ) : (
                  <Tooltip title={p.code}>
                    <div>{p.name}</div>
                    <code style={{ fontSize: 11, opacity: 0.6 }}>{p.code}</code>
                  </Tooltip>
                ),
            },
            ...(roles.data ?? []).map((r) => ({
              title: r.name,
              width: 120,
              align: 'center' as const,
              render: (_: unknown, p: Perm & { isGroup?: boolean }) =>
                p.isGroup ? null : (
                  <Checkbox
                    aria-label={`${r.name} - ${p.code}`}
                    checked={r.permissions.includes(p.code)}
                    disabled={r.code === 'admin'}
                    onChange={(e) => toggle(r, p.code, e.target.checked)}
                  />
                ),
            })),
          ]}
        />
      </Card>
      <Modal open={!!edit} title={edit?.id ? 'Sửa vai trò' : 'Thêm vai trò'} onOk={save} onCancel={() => setEdit(null)} okText="Lưu" cancelText="Hủy">
        <Form form={form} layout="vertical">
          <Form.Item name="code" label="Mã vai trò" rules={[{ required: true, message: 'Bắt buộc' }]}>
            <Input disabled={edit?.isSystem} />
          </Form.Item>
          <Form.Item name="name" label="Tên vai trò" rules={[{ required: true, message: 'Bắt buộc' }]}>
            <Input />
          </Form.Item>
          <Form.Item name="description" label="Mô tả">
            <Input.TextArea rows={2} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
