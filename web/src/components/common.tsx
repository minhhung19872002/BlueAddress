import React from 'react'
import { Button, Checkbox, Dropdown, Space, Tag, Typography } from 'antd'
import { SettingOutlined } from '@ant-design/icons'
import type { ColumnsType } from 'antd/es/table'

export function PageHeader({ title, extra, sub }: { title: React.ReactNode; extra?: React.ReactNode; sub?: React.ReactNode }) {
  return (
    <div className="ba-page-header">
      <div>
        <h2>{title}</h2>
        {sub && <Typography.Text type="secondary">{sub}</Typography.Text>}
      </div>
      <Space wrap>{extra}</Space>
    </div>
  )
}

/** Column chooser (SPEC §3.2 "chọn cột"). Returns visible columns and a picker button. */
export function useColumnPicker<T>(storageKey: string, columns: ColumnsType<T>) {
  const all = columns.map((c) => String(c.key ?? (c as { dataIndex?: string }).dataIndex))
  const [hidden, setHidden] = React.useState<string[]>(() => {
    try {
      return JSON.parse(localStorage.getItem('cols:' + storageKey) ?? '[]')
    } catch {
      return []
    }
  })
  React.useEffect(() => localStorage.setItem('cols:' + storageKey, JSON.stringify(hidden)), [hidden, storageKey])
  const visible = columns.filter((c) => !hidden.includes(String(c.key ?? (c as { dataIndex?: string }).dataIndex)))
  const picker = (
    <Dropdown
      trigger={['click']}
      dropdownRender={() => (
        <div style={{ background: 'var(--ant-color-bg-elevated, #fff)', padding: 10, borderRadius: 8, boxShadow: '0 4px 14px rgba(0,0,0,.15)', maxHeight: 360, overflow: 'auto' }}>
          <Space direction="vertical">
            {columns.map((c, i) => {
              const k = all[i]
              return (
                <Checkbox key={k} checked={!hidden.includes(k)} onChange={(e) => setHidden((h) => (e.target.checked ? h.filter((x) => x !== k) : [...h, k]))}>
                  {typeof c.title === 'string' ? c.title : k}
                </Checkbox>
              )
            })}
          </Space>
        </div>
      )}
    >
      <Button icon={<SettingOutlined />}>Chọn cột</Button>
    </Dropdown>
  )
  return { visible, picker, visibleKeys: all.filter((k) => !hidden.includes(k)) }
}

export function ColorTag({ color, children }: { color?: string; children: React.ReactNode }) {
  return (
    <Tag color={color} style={{ marginInlineEnd: 0 }}>
      {children}
    </Tag>
  )
}

/** Before/after diff table for audit logs (QT-07) and house history. */
export function DiffView({ before, after }: { before?: string | null; after?: string | null }) {
  const b = safeParse(before)
  const a = safeParse(after)
  const keys = Array.from(new Set([...Object.keys(b), ...Object.keys(a)]))
  if (!keys.length) return <Typography.Text type="secondary">Không có chi tiết thay đổi</Typography.Text>
  return (
    <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 13 }}>
      <thead>
        <tr>
          <th style={th}>Trường</th>
          <th style={th}>Giá trị trước</th>
          <th style={th}>Giá trị sau</th>
        </tr>
      </thead>
      <tbody>
        {keys.map((k) => (
          <tr key={k}>
            <td style={td}>
              <code>{k}</code>
            </td>
            <td style={td} className={k in b ? 'diff-before' : ''}>
              {fmt(b[k])}
            </td>
            <td style={td} className={k in a ? 'diff-after' : ''}>
              {fmt(a[k])}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

const th: React.CSSProperties = { textAlign: 'left', borderBottom: '1px solid rgba(128,128,128,.3)', padding: 6 }
const td: React.CSSProperties = { borderBottom: '1px solid rgba(128,128,128,.15)', padding: 6, verticalAlign: 'top', wordBreak: 'break-word' }

function safeParse(s?: string | null): Record<string, unknown> {
  if (!s) return {}
  try {
    return JSON.parse(s)
  } catch {
    return { value: s }
  }
}
function fmt(v: unknown) {
  if (v === undefined) return ''
  if (v === null) return <i style={{ opacity: 0.6 }}>(trống)</i>
  if (typeof v === 'object') return JSON.stringify(v)
  return String(v)
}
