import React from 'react'
import { Form, InputNumber, Input, Radio, Select, Space, Switch, Tag } from 'antd'
import type { FormInstance } from 'antd'
import { useStreetsLite } from '../../lib/meta'

export const PLAN_STATUS: Record<string, { color: string; label: string }> = {
  Draft: { color: 'default', label: 'Nháp' },
  Pending: { color: 'gold', label: 'Chờ duyệt' },
  Approved: { color: 'green', label: 'Đã duyệt' },
  Rejected: { color: 'red', label: 'Bị từ chối' },
}

export function PlanStatusTag({ status }: { status: string }) {
  const s = PLAN_STATUS[status] ?? { color: 'default', label: status }
  return <Tag color={s.color}>{s.label}</Tag>
}

export interface PlanFormValues {
  code?: string
  name: string
  streetId: string
  scope: 'Whole' | 'Segment'
  fromChainageM?: number
  toChainageM?: number
  splitOddEven: boolean
  oddSide: 'Left' | 'Right'
  startNumber: number
  step?: number
  method: 'Sequential' | 'Distance'
  distanceUnitM: number
}

/** PA-01 form: street, scope (whole / segment in metres), odd/even split, odd side, start, step, method. */
export function PlanForm({ form, lockStreet }: { form: FormInstance<PlanFormValues>; lockStreet?: boolean }) {
  const streets = useStreetsLite()
  const scope = Form.useWatch('scope', form)
  const method = Form.useWatch('method', form)
  const split = Form.useWatch('splitOddEven', form)
  return (
    <Form form={form} layout="vertical" initialValues={{ scope: 'Whole', splitOddEven: true, oddSide: 'Left', startNumber: 1, method: 'Sequential', distanceUnitM: 2 }}>
      <Form.Item name="name" label="Tên phương án" rules={[{ required: true, message: 'Nhập tên phương án' }]}><Input placeholder="VD: Đánh số lại đường Hùng Vương" /></Form.Item>
      <Space wrap>
        <Form.Item name="code" label="Mã" tooltip="Để trống để hệ thống tự sinh (PA-năm-số thứ tự)"><Input style={{ width: 160 }} placeholder="Tự sinh" /></Form.Item>
        <Form.Item name="streetId" label="Tuyến đường / hẻm" rules={[{ required: true, message: 'Chọn tuyến' }]}>
          <Select disabled={lockStreet} showSearch optionFilterProp="label" style={{ width: 300 }} options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
            onChange={(v) => { const s = streets.data?.find((x) => x.id === v); if (s?.oddSide) form.setFieldValue('oddSide', s.oddSide) }} />
        </Form.Item>
      </Space>
      <Form.Item name="scope" label="Phạm vi">
        <Radio.Group options={[{ value: 'Whole', label: 'Toàn tuyến' }, { value: 'Segment', label: 'Một đoạn (theo mét từ điểm đầu tuyến)' }]} />
      </Form.Item>
      {scope === 'Segment' && (
        <Space>
          <Form.Item name="fromChainageM" label="Từ (m)" rules={[{ required: true }]}><InputNumber min={0} /></Form.Item>
          <Form.Item name="toChainageM" label="Đến (m)" rules={[{ required: true }]}><InputNumber min={1} /></Form.Item>
        </Space>
      )}
      <Space wrap size="large">
        <Form.Item name="splitOddEven" label="Tách chẵn/lẻ hai bên" valuePropName="checked"><Switch /></Form.Item>
        {split !== false && (
          <Form.Item name="oddSide" label="Bên số lẻ (theo hướng đánh số)">
            <Radio.Group options={[{ value: 'Left', label: 'Bên trái' }, { value: 'Right', label: 'Bên phải' }]} />
          </Form.Item>
        )}
      </Space>
      <Space wrap size="large">
        <Form.Item name="method" label="Phương pháp">
          <Radio.Group options={[{ value: 'Sequential', label: 'Tuần tự theo thứ tự nhà' }, { value: 'Distance', label: 'Theo khoảng cách (mét)' }]} />
        </Form.Item>
        <Form.Item name="startNumber" label="Số bắt đầu"><InputNumber min={1} /></Form.Item>
        {method !== 'Distance' && <Form.Item name="step" label="Bước nhảy" tooltip="Mặc định 2 nếu tách chẵn/lẻ, 1 nếu không"><InputNumber min={1} placeholder={split === false ? '1' : '2'} /></Form.Item>}
        {method === 'Distance' && <Form.Item name="distanceUnitM" label="Khoảng cách quy ước (m / số)"><InputNumber min={0.5} step={0.5} /></Form.Item>}
      </Space>
    </Form>
  )
}
