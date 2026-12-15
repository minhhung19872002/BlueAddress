// KS / TC shared types and tags.
import React from 'react'
import { Progress, Tag, Tooltip } from 'antd'

export interface TaskRow {
  id: string; campaignId: string; campaign: string; type: 'Survey' | 'Install'; zoneId?: string; zone?: string; assigneeUserId: string; assignee?: string
  quotaHouses: number; dueDate?: string; notes?: string; status: string; createdAt: string; startedAt?: string; submittedAt?: string; completedAt?: string
  done: number; passed: number; resurvey: number; pending: number; overdue: boolean
}

export const CAMPAIGN_TYPE: Record<string, string> = { Survey: 'Khảo sát', Install: 'Thi công gắn biển' }
export const CAMPAIGN_STATUS: Record<string, { label: string; color: string }> = {
  Planned: { label: 'Kế hoạch', color: 'default' },
  Running: { label: 'Đang triển khai', color: 'processing' },
  Closed: { label: 'Đã kết thúc', color: 'success' },
}
export const TASK_STATUS: Record<string, { label: string; color: string }> = {
  Assigned: { label: 'Được giao', color: 'default' },
  InProgress: { label: 'Đang thực hiện', color: 'processing' },
  Submitted: { label: 'Đã gửi', color: 'gold' },
  Completed: { label: 'Hoàn thành', color: 'success' },
  Redo: { label: 'Cần làm lại', color: 'error' },
}
export const RESULT: Record<string, { label: string; color: string }> = {
  Pending: { label: 'Chờ nghiệm thu', color: 'default' },
  Passed: { label: 'Đạt', color: 'success' },
  Resurvey: { label: 'Làm lại', color: 'error' },
}
export const EVENT_LABEL: Record<string, string> = {
  Assigned: 'Giao nhiệm vụ', Updated: 'Cập nhật', Started: 'Bắt đầu', Submitted: 'Gửi kết quả', Issue: 'Báo cáo vấn đề', Reviewed: 'Nghiệm thu', Completed: 'Hoàn thành', Redo: 'Yêu cầu làm lại',
}

export function TaskStatusTag({ status, overdue }: { status: string; overdue?: boolean }) {
  const s = TASK_STATUS[status] ?? { label: status, color: 'default' }
  return (
    <>
      <Tag color={s.color}>{s.label}</Tag>
      {overdue && <Tag color="red">Trễ hạn</Tag>}
    </>
  )
}

/** Progress = done / quota (KS-03), with passed share as success segment. */
export function TaskProgress({ t, width }: { t: Pick<TaskRow, 'done' | 'passed' | 'quotaHouses'>; width?: number }) {
  const quota = Math.max(t.quotaHouses, 1)
  const pct = Math.min(100, Math.round((t.done * 100) / quota))
  const ok = Math.min(100, Math.round((t.passed * 100) / quota))
  return (
    <Tooltip title={`${t.done}/${t.quotaHouses} nhà, ${t.passed} đã nghiệm thu đạt`}>
      <div style={{ width: width ?? 160 }}>
        <Progress percent={pct} success={{ percent: ok }} size="small" format={() => `${t.done}/${t.quotaHouses}`} />
      </div>
    </Tooltip>
  )
}

export const typeLabel = (t?: string) => (t ? CAMPAIGN_TYPE[t] ?? t : '')
export const ResultTag = ({ r }: { r: string }) => <Tag color={RESULT[r]?.color}>{RESULT[r]?.label ?? r}</Tag>
