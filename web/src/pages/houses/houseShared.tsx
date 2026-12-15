import React from 'react'
import { App, Input, Modal, Tag, Tooltip } from 'antd'
import { WarningOutlined } from '@ant-design/icons'
import { api, errMsg } from '../../api/client'
import { useEnums } from '../../lib/meta'

export const REVIEW_COLORS: Record<string, string> = {
  Proposed: 'default',
  Checked: 'processing',
  Approved: 'cyan',
  Signed: 'success',
  Rejected: 'error',
}

export const PLATE_COLORS: Record<string, string> = {
  Issued: 'blue',
  Installed: 'green',
  NotInstalled: 'orange',
  Revoked: 'default',
}

export const REVIEW_ACTIONS: { action: string; label: string; perms: string[]; needReason?: boolean; danger?: boolean }[] = [
  { action: 'Submit', label: 'Chuyển kiểm tra', perms: ['house.create', 'house.update', 'survey.task.execute'] },
  { action: 'Check', label: 'Kiểm tra đạt', perms: ['house.review.check'] },
  { action: 'Approve', label: 'Phê duyệt', perms: ['house.review.approve'] },
  { action: 'Sign', label: 'Ký duyệt', perms: ['house.review.sign'] },
  { action: 'Return', label: 'Trả lại để hiệu chỉnh', perms: ['house.review.reject', 'house.mark_resurvey', 'house.review.check'], needReason: true },
  { action: 'Reject', label: 'Từ chối', perms: ['house.review.reject'], needReason: true, danger: true },
]

export function ReviewTag({ stage, submitted }: { stage?: string; submitted?: string | null }) {
  const { label } = useEnums()
  if (!stage) return null
  const text = stage === 'Proposed' && submitted ? 'Chờ kiểm tra' : label('ReviewStage', stage)
  return <Tag color={stage === 'Proposed' && submitted ? 'gold' : REVIEW_COLORS[stage]}>{text}</Tag>
}

export function StatusTag({ name, color }: { name?: string | null; color?: string | null }) {
  if (!name) return null
  return (
    <Tag color={color ?? undefined} style={{ color: '#fff', marginInlineEnd: 0 }}>
      {name}
    </Tag>
  )
}

export function Flags({ resurvey, warning, reason }: { resurvey?: boolean; warning?: boolean; reason?: string | null }) {
  return (
    <>
      {resurvey && (
        <Tooltip title={reason ?? 'Cần khảo sát lại'}>
          <Tag color="magenta">Khảo sát lại</Tag>
        </Tooltip>
      )}
      {warning && (
        <Tooltip title="Trùng số hoặc sai quy tắc đánh số">
          <Tag color="red" icon={<WarningOutlined />}>
            Cảnh báo
          </Tag>
        </Tooltip>
      )}
    </>
  )
}

/** Prompt for a reason (required for return / reject / resurvey / delete). */
export function askReason(modal: ReturnType<typeof App.useApp>['modal'], title: string, placeholder = 'Nhập lý do'): Promise<string | null> {
  return new Promise((resolve) => {
    let value = ''
    modal.confirm({
      title,
      icon: null,
      content: <Input.TextArea autoFocus rows={3} placeholder={placeholder} onChange={(e) => (value = e.target.value)} />,
      okText: 'Xác nhận',
      cancelText: 'Hủy',
      onOk: () => {
        if (!value.trim()) {
          return Promise.reject(new Error('Phải nhập lý do'))
        }
        resolve(value.trim())
      },
      onCancel: () => resolve(null),
    })
  })
}

/** Runs a review action on houses, handling reason prompts and messages. */
export function useReview(onDone: () => void) {
  const { modal, message } = App.useApp()
  return async (ids: string[], action: string) => {
    const def = REVIEW_ACTIONS.find((a) => a.action === action)!
    let reason: string | null = null
    if (def.needReason) {
      reason = await askReason(modal, `${def.label} ${ids.length} hồ sơ`)
      if (!reason) return
    } else {
      const ok = await new Promise<boolean>((r) =>
        Modal.confirm({ title: `${def.label} ${ids.length} hồ sơ?`, okText: def.label, cancelText: 'Hủy', onOk: () => r(true), onCancel: () => r(false) }),
      )
      if (!ok) return
    }
    try {
      const r = await api.post<{ updated: number }>('/houses/review', { ids, action, reason })
      message.success(`${def.label}: ${r.data.updated} hồ sơ`)
      onDone()
    } catch (e) {
      message.error(errMsg(e))
    }
  }
}
