// Tra cứu kết quả xử lý theo mã phản ánh (PA…) hoặc mã tra cứu / số hồ sơ hành chính.
import React from 'react'
import { useSearchParams } from 'react-router-dom'
import { Alert, Card, Descriptions, Input, Steps, Tag } from 'antd'
import dayjs from 'dayjs'
import { api, errMsg } from '../api'
import { useNoIndex, useTitle } from '../config'

interface Track {
  kind: 'feedback' | 'dossier'; code: string; title: string; status: string; statusLabel: string; createdAt: string; dueDate?: string; completedAt?: string
  result?: string; currentStep?: string; steps?: { step: string; startedAt: string; completedAt?: string }[]
}
const COLOR: Record<string, string> = { New: 'red', Processing: 'blue', Resolved: 'green', Completed: 'green', Rejected: 'default' }
const fmt = (v?: string) => (v ? dayjs(v).format('HH:mm DD/MM/YYYY') : '')

export default function TrackPage() {
  useNoIndex()
  useTitle('Tra cứu kết quả')
  const [sp, setSp] = useSearchParams()
  const code = sp.get('ma') ?? ''
  const [t, setT] = React.useState<Track | null>(null)
  const [err, setErr] = React.useState<string | null>(null)
  const [loading, setLoading] = React.useState(false)
  React.useEffect(() => {
    setT(null)
    setErr(null)
    if (!code) return
    setLoading(true)
    api.get<Track>(`/public/track/${encodeURIComponent(code)}`).then((r) => setT(r.data)).catch((e) => setErr(errMsg(e))).finally(() => setLoading(false))
  }, [code])
  return (
    <Card title="Tra cứu kết quả xử lý" style={{ maxWidth: 760, margin: '0 auto' }}>
      <Input.Search size="large" enterButton="Tra cứu" defaultValue={code} loading={loading} placeholder="Mã phản ánh (PA…) hoặc mã tra cứu trên phiếu tiếp nhận"
        onSearch={(v) => setSp(v.trim() ? { ma: v.trim().toUpperCase() } : {})} />
      {err && <Alert type="warning" showIcon style={{ marginTop: 16 }} message={err} />}
      {t && (
        <div style={{ marginTop: 20 }}>
          <Descriptions bordered size="small" column={1} items={[
            { key: 'k', label: t.kind === 'dossier' ? 'Số hồ sơ' : 'Mã phản ánh', children: <b>{t.code}</b> },
            { key: 't', label: t.kind === 'dossier' ? 'Thủ tục' : 'Loại', children: t.title },
            { key: 's', label: 'Tình trạng', children: <Tag color={COLOR[t.status]}>{t.statusLabel}</Tag> },
            ...(t.currentStep && t.status === 'Processing' ? [{ key: 'cs', label: 'Đang ở bước', children: t.currentStep }] : []),
            { key: 'c', label: t.kind === 'dossier' ? 'Ngày tiếp nhận' : 'Ngày gửi', children: fmt(t.createdAt) },
            ...(t.dueDate ? [{ key: 'd', label: 'Ngày hẹn trả', children: dayjs(t.dueDate).format('DD/MM/YYYY') }] : []),
            ...(t.completedAt ? [{ key: 'f', label: 'Ngày có kết quả', children: fmt(t.completedAt) }] : []),
            { key: 'r', label: 'Kết quả', children: t.result ?? (t.status === 'New' ? 'Đã tiếp nhận, đang chờ xử lý' : 'Đang xử lý') },
          ]} />
          {t.steps && t.steps.length > 0 && (
            <Steps direction="vertical" size="small" style={{ marginTop: 20 }} current={t.steps.length - 1}
              status={t.status === 'Rejected' ? 'error' : t.status === 'Completed' ? 'finish' : 'process'}
              items={t.steps.map((s) => ({ title: s.step, description: s.completedAt ? `Hoàn thành ${fmt(s.completedAt)}` : `Bắt đầu ${fmt(s.startedAt)}` }))} />
          )}
        </div>
      )}
    </Card>
  )
}
