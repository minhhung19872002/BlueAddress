import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, ColorPicker, Form, Input, InputNumber, Modal, Popconfirm, Select, Space, Switch, Table, Tabs, Tag } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { api, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { useEnums } from '../../lib/meta'

interface Item {
  id: string
  code: string
  name: string
  sortOrder: number
  isActive?: boolean
  colorHex?: string
  group?: string
  isFinal?: boolean
}

/** DM-04 Danh mục dùng chung, DM-05 trạng thái hồ sơ (màu dùng chung bảng – bản đồ – báo cáo). */
export default function CatalogsPage() {
  return (
    <div>
      <PageHeader title="Danh mục dùng chung" sub="Loại công trình, hiện trạng sử dụng, trạng thái hồ sơ (DM-04, DM-05)" />
      <Tabs
        items={[
          { key: 'bt', label: 'Loại công trình', children: <CatalogTable kind="building-types" /> },
          { key: 'us', label: 'Hiện trạng sử dụng', children: <CatalogTable kind="usage-statuses" /> },
          { key: 'rs', label: 'Trạng thái hồ sơ', children: <CatalogTable kind="record-statuses" /> },
        ]}
      />
    </div>
  )
}

function CatalogTable({ kind }: { kind: 'building-types' | 'usage-statuses' | 'record-statuses' }) {
  const qc = useQueryClient()
  const { message } = App.useApp()
  const { options, label } = useEnums()
  const isStatus = kind === 'record-statuses'
  const q = useQuery({ queryKey: kind === 'record-statuses' ? ['record-statuses'] : ['catalog', kind], queryFn: async () => (await api.get<Item[]>(`/catalogs/${kind}`)).data })
  const [editing, setEditing] = React.useState<Item | 'new' | null>(null)
  const [form] = Form.useForm()
  const refresh = () => qc.invalidateQueries({ queryKey: kind === 'record-statuses' ? ['record-statuses'] : ['catalog', kind] })

  React.useEffect(() => {
    if (editing) form.setFieldsValue(editing === 'new' ? { sortOrder: 0, isActive: true, colorHex: '#1677ff', group: 'HouseNumber' } : editing)
  }, [editing, form])

  const save = async () => {
    const v = await form.validateFields()
    const body = { ...v, colorHex: typeof v.colorHex === 'string' ? v.colorHex : v.colorHex?.toHexString?.() }
    try {
      if (editing === 'new') await api.post(`/catalogs/${kind}`, body)
      else await api.put(`/catalogs/${kind}/${(editing as Item).id}`, body)
      setEditing(null)
      refresh()
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  return (
    <>
      <Button type="primary" icon={<PlusOutlined />} style={{ marginBottom: 8 }} onClick={() => setEditing('new')}>
        Thêm
      </Button>
      <Table<Item>
        rowKey="id"
        size="small"
        loading={q.isLoading}
        dataSource={q.data}
        pagination={false}
        columns={[
          { title: 'Mã', dataIndex: 'code', width: 160 },
          { title: 'Tên', dataIndex: 'name', render: (v, r) => (isStatus ? <Tag color={r.colorHex}>{v}</Tag> : v) },
          ...(isStatus
            ? [
                { title: 'Nhóm', dataIndex: 'group', width: 160, render: (v: string) => label('StatusGroup', v) || v },
                { title: 'Trạng thái cuối', dataIndex: 'isFinal', width: 120, render: (v: boolean) => (v ? 'Có' : '') },
              ]
            : [{ title: 'Đang dùng', dataIndex: 'isActive', width: 100, render: (v: boolean) => (v ? <Tag color="green">Có</Tag> : <Tag>Ngừng</Tag>) }]),
          { title: 'Thứ tự', dataIndex: 'sortOrder', width: 80 },
          {
            title: '',
            width: 140,
            render: (_, r) => (
              <Space>
                <Button size="small" onClick={() => setEditing(r)}>
                  Sửa
                </Button>
                <Popconfirm
                  title="Xóa mục này?"
                  okText="Xóa"
                  cancelText="Hủy"
                  onConfirm={async () => {
                    try {
                      await api.delete(`/catalogs/${kind}/${r.id}`)
                      refresh()
                    } catch (e) {
                      message.error(errMsg(e))
                    }
                  }}
                >
                  <Button size="small" danger>
                    Xóa
                  </Button>
                </Popconfirm>
              </Space>
            ),
          },
        ]}
      />
      <Modal open={!!editing} title={editing === 'new' ? 'Thêm mục' : 'Sửa mục'} onCancel={() => setEditing(null)} onOk={save} okText="Lưu" cancelText="Hủy" destroyOnClose>
        <Form form={form} layout="vertical">
          <Form.Item name="code" label="Mã" rules={[{ required: true }]}>
            <Input />
          </Form.Item>
          <Form.Item name="name" label="Tên" rules={[{ required: true }]}>
            <Input />
          </Form.Item>
          {isStatus ? (
            <>
              <Form.Item name="colorHex" label="Màu (dùng chung bảng, bản đồ, báo cáo)">
                <ColorPicker showText />
              </Form.Item>
              <Form.Item name="group" label="Nhóm">
                <Select options={options('StatusGroup')} />
              </Form.Item>
              <Form.Item name="isFinal" label="Trạng thái cuối" valuePropName="checked">
                <Switch />
              </Form.Item>
            </>
          ) : (
            <Form.Item name="isActive" label="Đang dùng" valuePropName="checked">
              <Switch />
            </Form.Item>
          )}
          <Form.Item name="sortOrder" label="Thứ tự">
            <InputNumber />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
