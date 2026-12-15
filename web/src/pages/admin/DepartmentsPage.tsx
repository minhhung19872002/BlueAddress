import React from 'react'
import { App, Button, Card, Form, Input, Modal, Popconfirm, Space, Table, TreeSelect } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useAdminUnits } from '../../lib/meta'
import { useAuth } from '../../stores/auth'

interface Dep {
  id: string
  name: string
  adminUnitId?: string
  parentId?: string
  users: number
  children?: Dep[]
}

/** QT-04 Quản lý phòng ban (dạng cây cấp xã và cấp ấp). */
export default function DepartmentsPage() {
  const { message } = App.useApp()
  const manage = useAuth((s) => s.can('system.departments.manage'))
  const q = useQuery({ queryKey: ['departments'], queryFn: async () => (await api.get<Dep[]>('/departments')).data })
  const units = useAdminUnits()
  const [edit, setEdit] = React.useState<Partial<Dep> | null>(null)
  const [form] = Form.useForm()

  const tree = React.useMemo(() => {
    const list = q.data ?? []
    const build = (pid?: string): Dep[] =>
      list.filter((d) => (d.parentId ?? undefined) === pid).map((d) => {
        const ch = build(d.id)
        return { ...d, children: ch.length ? ch : undefined }
      })
    return build(undefined)
  }, [q.data])
  const unitName = (id?: string) => units.data?.find((u) => u.id === id)?.name
  const save = async () => {
    const v = await form.validateFields()
    try {
      if (edit?.id) await api.put(`/departments/${edit.id}`, v)
      else await api.post('/departments', v)
      setEdit(null)
      q.refetch()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <>
      <PageHeader title="Quản lý phòng ban" extra={manage && <Button type="primary" icon={<PlusOutlined />} onClick={() => { setEdit({}); form.resetFields() }}>Thêm phòng ban</Button>} />
      <Card>
        <Table<Dep>
          rowKey="id"
          loading={q.isLoading}
          dataSource={tree}
          pagination={false}
          expandable={{ defaultExpandAllRows: true }}
          columns={[
            { title: 'Tên phòng ban', dataIndex: 'name' },
            { title: 'Đơn vị hành chính', dataIndex: 'adminUnitId', render: unitName },
            { title: 'Số người dùng', dataIndex: 'users', width: 140 },
            {
              title: 'Thao tác',
              width: 160,
              render: (_, d) =>
                manage && (
                  <Space>
                    <Button size="small" onClick={() => { setEdit(d); form.setFieldsValue(d) }}>Sửa</Button>
                    <Popconfirm title="Xóa phòng ban?" onConfirm={async () => { try { await api.delete(`/departments/${d.id}`); q.refetch() } catch (e) { message.error(errMsg(e)) } }}>
                      <Button size="small" danger>Xóa</Button>
                    </Popconfirm>
                  </Space>
                ),
            },
          ]}
        />
      </Card>
      <Modal open={!!edit} title={edit?.id ? 'Sửa phòng ban' : 'Thêm phòng ban'} onOk={save} onCancel={() => setEdit(null)} okText="Lưu" cancelText="Hủy">
        <Form form={form} layout="vertical">
          <Form.Item name="name" label="Tên phòng ban" rules={[{ required: true, message: 'Bắt buộc' }]}>
            <Input />
          </Form.Item>
          <Form.Item name="parentId" label="Phòng ban cha">
            <TreeSelect allowClear treeDefaultExpandAll treeData={tree.map(function m(d: Dep): any { return { value: d.id, title: d.name, children: d.children?.map(m) } })} />
          </Form.Item>
          <Form.Item name="adminUnitId" label="Đơn vị hành chính">
            <TreeSelect allowClear treeDefaultExpandAll treeData={(units.data ?? []).filter((u) => u.level !== 'Province').map((u) => ({ value: u.id, title: u.name, pId: u.parentId }))} treeDataSimpleMode />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
