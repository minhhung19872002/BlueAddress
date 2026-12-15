import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { Alert, App, Button, Card, Col, Descriptions, Dropdown, Empty, Image, Row, Select, Space, Spin, Table, Tabs, Tag, Timeline, Typography, Upload } from 'antd'
import { DownOutlined, EditOutlined, EyeOutlined, PrinterOutlined, UploadOutlined } from '@ant-design/icons'
import * as maplibregl from 'maplibre-gl'
import type { Map as MlMap } from 'maplibre-gl'
import { api, errMsg, postDownload } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap } from '../../components/map/BaseMap'
import { useEnums } from '../../lib/meta'
import { fmtDateTime, fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'
import { askReason, Flags, PLATE_COLORS, REVIEW_ACTIONS, ReviewTag, StatusTag, useReview } from './houseShared'

/** Authenticated image (photos need the bearer token). */
function AuthImage({ src, ...rest }: { src: string } & React.ComponentProps<typeof Image>) {
  const [url, setUrl] = React.useState<string>()
  React.useEffect(() => {
    let u: string | undefined
    api
      .get(src, { responseType: 'blob' })
      .then((r) => {
        u = URL.createObjectURL(r.data)
        setUrl(u)
      })
      .catch(() => undefined)
    return () => {
      if (u) URL.revokeObjectURL(u)
    }
  }, [src])
  return url ? <Image src={url} {...rest} /> : <div style={{ width: rest.width ?? 160, height: 120, background: 'rgba(128,128,128,.15)', borderRadius: 6 }} />
}

function PhotoPreview({ id }: { id: string }) {
  const [full, setFull] = React.useState<string>()
  return (
    <AuthImage
      src={`/houses/photos/${id}?thumb=true`}
      width={160}
      height={120}
      style={{ objectFit: 'cover', borderRadius: 6 }}
      preview={{
        src: full,
        onVisibleChange: (v) => {
          if (v && !full) api.get(`/houses/photos/${id}`, { responseType: 'blob' }).then((r) => setFull(URL.createObjectURL(r.data)))
        },
      }}
    />
  )
}

/** HS-02 xem chi tiết, HS-04 ảnh, HS-06 lịch sử, HS-07 duyệt, HS-08 QR. */
export default function HouseDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message, modal } = App.useApp()
  const can = useAuth((s) => s.can)
  const { label, options } = useEnums()
  const [photoType, setPhotoType] = React.useState('Facade')
  const [pii, setPii] = React.useState<{ ownerIdNumber?: string; ownerPhone?: string } | null>(null)
  const mapRef = React.useRef<MlMap | null>(null)

  const q = useQuery({ queryKey: ['houses', 'detail', id], queryFn: async () => (await api.get(`/houses/${id}`)).data })
  const hist = useQuery({ queryKey: ['houses', 'history', id], queryFn: async () => (await api.get(`/houses/${id}/history`)).data })
  const [qr, setQr] = React.useState<string>()
  React.useEffect(() => {
    api.get(`/houses/${id}/qr.png`, { responseType: 'blob' }).then((r) => setQr(URL.createObjectURL(r.data)))
  }, [id])
  const refresh = () => qc.invalidateQueries({ queryKey: ['houses'] })
  const review = useReview(refresh)
  const h = q.data

  React.useEffect(() => {
    const map = mapRef.current
    if (!map || !h?.lng) return
    const m = new maplibregl.Marker({ color: h.status?.colorHex ?? '#d4380d' }).setLngLat([h.lng, h.lat]).addTo(map)
    map.jumpTo({ center: [h.lng, h.lat], zoom: 18 })
    return () => {
      m.remove()
    }
  }, [h?.lng, h?.lat, h?.status?.colorHex])

  if (q.isLoading) return <Spin />
  if (q.isError) return <Alert type="error" showIcon message={errMsg(q.error)} />
  if (!h) return null

  const actions = REVIEW_ACTIONS.filter((a) => can(...a.perms)).map((a) => ({ key: a.action, label: a.label, danger: a.danger }))

  const showPii = async () => {
    try {
      setPii((await api.get(`/houses/${id}/pii`)).data)
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const changes = (hist.data?.changes ?? []) as { id: string; field: string; oldValue?: string; newValue?: string; changedAt: string; changedByName?: string; source?: string }[]
  const addr = (hist.data?.address ?? []) as { id: string; oldNumber?: string; newNumber?: string; oldAddress?: string; newAddress?: string; changeType: string; reason?: string; decisionNo?: string; changedAt: string; changedByName?: string }[]
  const rev = (hist.data?.review ?? []) as { id: string; fromStage?: string; toStage: string; action: string; byUserName?: string; at: string; reason?: string }[]
  const plates = (hist.data?.plates ?? []) as { id: string; plateNumber: string; fromStatus?: string; toStatus: string; note?: string; byUserName?: string; at: string }[]

  return (
    <div>
      <PageHeader
        title={
          <Space wrap>
            <span>
              {h.currentNumber ? `Số ${h.currentNumber}` : 'Chưa có số'} — {h.street ?? h.rawStreetName}
            </span>
            <StatusTag name={h.status?.name} color={h.status?.colorHex} />
            <ReviewTag stage={h.reviewStage} submitted={h.submittedAt} />
            <Flags resurvey={h.needsResurvey} warning={h.hasRuleWarning} reason={h.resurveyReason} />
          </Space>
        }
        sub={
          <>
            {h.houseCode} · {h.newAddress}
          </>
        }
        extra={
          <>
            {(can('house.update') || (h.needsResurvey && can('survey.task.execute'))) && (
              <Button icon={<EditOutlined />} onClick={() => nav(`/houses/${id}/edit`)}>
                Sửa
              </Button>
            )}
            {actions.length > 0 && (
              <Dropdown menu={{ items: actions, onClick: ({ key }) => review([h.id], key) }}>
                <Button type="primary">
                  Duyệt hồ sơ <DownOutlined />
                </Button>
              </Dropdown>
            )}
            {can('house.mark_resurvey') && (
              <Button
                onClick={async () => {
                  const reason = await askReason(modal, 'Đánh dấu cần khảo sát lại')
                  if (!reason) return
                  await api.post('/houses/mark-resurvey', { ids: [h.id], reason })
                  message.success('Đã đánh dấu và thông báo cán bộ phụ trách')
                  refresh()
                }}
              >
                Khảo sát lại
              </Button>
            )}
            <Button onClick={() => nav(`/map?focus=${h.id}`)}>Xem trên bản đồ</Button>
          </>
        }
      />
      {h.needsResurvey && <Alert style={{ marginBottom: 12 }} type="warning" showIcon message="Cần khảo sát lại" description={h.resurveyReason} />}
      {h.numberNeedsReconfirm && <Alert style={{ marginBottom: 12 }} type="info" showIcon message="Số nhà được gợi ý khi ngoại tuyến — cần xác nhận lại theo dữ liệu mới nhất" />}
      <Row gutter={12}>
        <Col xs={24} lg={15}>
          <Card size="small">
            <Tabs
              items={[
                {
                  key: 'info',
                  label: 'Thông tin',
                  children: (
                    <Descriptions size="small" column={{ xs: 1, md: 2 }} bordered>
                      <Descriptions.Item label="Mã định danh">{h.houseCode}</Descriptions.Item>
                      <Descriptions.Item label="Số nhà">
                        <b>{h.currentNumber ?? '—'}</b> {h.numberType === 'Sub' && <Tag>Số phụ</Tag>}{' '}
                        {h.numberLocked ? <Tag>Đã khóa sửa số</Tag> : <Tag color="green">Còn sửa được đến {fmtDateTime(h.numberEditableUntil)}</Tag>}
                      </Descriptions.Item>
                      <Descriptions.Item label="Tuyến">{h.street ?? h.rawStreetName}</Descriptions.Item>
                      <Descriptions.Item label="Tuyến cha (hẻm)">{h.parentStreet}</Descriptions.Item>
                      <Descriptions.Item label="Khu phố">{h.hamlet}</Descriptions.Item>
                      <Descriptions.Item label="Phía">
                        {label('Parity', h.side)} {h.suggestedSide && h.suggestedSide !== h.side && <Tag color="orange">Theo vị trí: {label('Parity', h.suggestedSide)}</Tag>}
                      </Descriptions.Item>
                      <Descriptions.Item label="Địa chỉ mới" span={2}>
                        {h.newAddress}
                      </Descriptions.Item>
                      <Descriptions.Item label="Địa chỉ cũ" span={2}>
                        {h.oldAddress}
                      </Descriptions.Item>
                      <Descriptions.Item label="Chủ hộ">{h.ownerName}</Descriptions.Item>
                      <Descriptions.Item label="Người đại diện">{h.representativeName}</Descriptions.Item>
                      <Descriptions.Item label="CCCD">
                        {pii?.ownerIdNumber ?? h.ownerIdNumber}{' '}
                        {(h.ownerIdNumber || h.ownerPhone) && !pii && h.canViewPii && (
                          <Button size="small" type="link" icon={<EyeOutlined />} onClick={showPii}>
                            Xem đầy đủ (ghi nhật ký)
                          </Button>
                        )}
                      </Descriptions.Item>
                      <Descriptions.Item label="Điện thoại">{pii?.ownerPhone ?? h.ownerPhone}</Descriptions.Item>
                      <Descriptions.Item label="Số hộ">{h.householdCount}</Descriptions.Item>
                      <Descriptions.Item label="Số tầng">{h.floors}</Descriptions.Item>
                      <Descriptions.Item label="Diện tích đất / sàn">
                        {h.landAreaM2 != null && `${fmtNum(h.landAreaM2, 1)} m²`} {h.floorAreaM2 != null && ` / ${fmtNum(h.floorAreaM2, 1)} m²`}
                      </Descriptions.Item>
                      <Descriptions.Item label="Cần gắn biển">{h.needsPlate ? 'Có' : 'Không'}</Descriptions.Item>
                      <Descriptions.Item label="Biển số">
                        {h.plate ? (
                          <>
                            {h.plate.plateNumber} <Tag color={PLATE_COLORS[h.plate.status]}>{label('PlateStatus', h.plate.status)}</Tag>
                          </>
                        ) : (
                          'Chưa cấp'
                        )}
                      </Descriptions.Item>
                      <Descriptions.Item label="Vị trí">
                        {h.lat != null ? `${h.lat.toFixed(6)}, ${h.lng.toFixed(6)}` : 'Chưa có'} {h.locationAccuracyM != null && `(±${fmtNum(h.locationAccuracyM)} m, ${label('LocationSource', h.locationSource)})`}
                      </Descriptions.Item>
                      <Descriptions.Item label="Cách điểm đầu tuyến">{h.chainageM != null && `${fmtNum(h.chainageM)} m (cách tim đường ${fmtNum(h.distanceToStreetM)} m)`}</Descriptions.Item>
                      <Descriptions.Item label="Nguồn gốc">{label('RecordSource', h.source)}</Descriptions.Item>
                      <Descriptions.Item label="Người lập">
                        {h.createdByName} — {fmtDateTime(h.createdAt)}
                      </Descriptions.Item>
                      <Descriptions.Item label="Cập nhật">
                        {h.updatedByName} {fmtDateTime(h.updatedAt)}
                      </Descriptions.Item>
                      <Descriptions.Item label="Ghi chú" span={2}>
                        <Typography.Paragraph style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{h.notes}</Typography.Paragraph>
                      </Descriptions.Item>
                    </Descriptions>
                  ),
                },
                {
                  key: 'photos',
                  label: `Ảnh (${h.photos.length})`,
                  children: (
                    <div>
                      {can('house.photo.add') && (
                        <Space style={{ marginBottom: 12 }} wrap>
                          <Select value={photoType} onChange={setPhotoType} options={options('PhotoType')} style={{ width: 140 }} />
                          <Upload
                            accept="image/*"
                            multiple
                            showUploadList={false}
                            customRequest={async ({ file, onSuccess, onError }) => {
                              const fd = new FormData()
                              fd.append('file', file as Blob)
                              fd.append('photoType', photoType)
                              try {
                                await api.post(`/houses/${id}/photos`, fd)
                                message.success('Đã tải ảnh lên')
                                refresh()
                                onSuccess?.({})
                              } catch (e) {
                                message.error(errMsg(e))
                                onError?.(e as Error)
                              }
                            }}
                          >
                            <Button icon={<UploadOutlined />}>Tải ảnh lên</Button>
                          </Upload>
                          <Typography.Text type="secondary">Ảnh được nén ≤ 1920 px, tự đọc tọa độ và thời gian chụp (EXIF)</Typography.Text>
                        </Space>
                      )}
                      {h.photos.length === 0 ? (
                        <Empty description="Chưa có ảnh" />
                      ) : (
                        <Image.PreviewGroup>
                          <Space wrap align="start">
                            {h.photos.map((p: { id: string; photoType: string; takenAt?: string; uploadedAt: string; lat?: number }) => (
                              <Card key={p.id} size="small" style={{ width: 180 }} bodyStyle={{ padding: 8 }}>
                                <PhotoPreview id={p.id} />
                                <div style={{ fontSize: 12, marginTop: 4 }}>
                                  <Tag>{label('PhotoType', p.photoType)}</Tag>
                                  <div>{fmtDateTime(p.takenAt ?? p.uploadedAt)}</div>
                                  {p.lat != null && <div style={{ opacity: 0.7 }}>Có tọa độ</div>}
                                  {can('house.photo.delete') && (
                                    <Button
                                      size="small"
                                      danger
                                      type="link"
                                      style={{ padding: 0 }}
                                      onClick={() =>
                                        modal.confirm({
                                          title: 'Xóa ảnh này?',
                                          okText: 'Xóa',
                                          cancelText: 'Hủy',
                                          okButtonProps: { danger: true },
                                          onOk: async () => {
                                            await api.delete(`/houses/photos/${p.id}`)
                                            refresh()
                                          },
                                        })
                                      }
                                    >
                                      Xóa
                                    </Button>
                                  )}
                                </div>
                              </Card>
                            ))}
                          </Space>
                        </Image.PreviewGroup>
                      )}
                    </div>
                  ),
                },
                {
                  key: 'history',
                  label: 'Lịch sử',
                  children: (
                    <Tabs
                      size="small"
                      items={[
                        {
                          key: 'addr',
                          label: `Số nhà, địa chỉ (${addr.length})`,
                          children: (
                            <Timeline
                              items={addr.map((a) => ({
                                children: (
                                  <div>
                                    <b>{label('AddressChangeType', a.changeType)}</b>: {a.oldNumber ? `${a.oldNumber} → ` : ''}
                                    <b>{a.newNumber}</b> — {fmtDateTime(a.changedAt)} — {a.changedByName}
                                    {a.reason && <div>Lý do: {a.reason}</div>}
                                    {a.decisionNo && <div>Quyết định: {a.decisionNo}</div>}
                                    {a.newAddress && <div style={{ opacity: 0.75 }}>{a.newAddress}</div>}
                                  </div>
                                ),
                              }))}
                            />
                          ),
                        },
                        {
                          key: 'fields',
                          label: `Thay đổi trường (${changes.length})`,
                          children: (
                            <Table
                              size="small"
                              rowKey="id"
                              dataSource={changes}
                              pagination={{ pageSize: 20 }}
                              columns={[
                                { title: 'Thời gian', dataIndex: 'changedAt', render: fmtDateTime, width: 140 },
                                { title: 'Người sửa', dataIndex: 'changedByName', width: 150 },
                                { title: 'Trường', dataIndex: 'field', width: 160 },
                                { title: 'Giá trị cũ', dataIndex: 'oldValue', ellipsis: true },
                                { title: 'Giá trị mới', dataIndex: 'newValue', ellipsis: true },
                              ]}
                            />
                          ),
                        },
                        {
                          key: 'review',
                          label: `Duyệt (${rev.length})`,
                          children: (
                            <Timeline
                              items={rev.map((r) => ({
                                color: r.toStage === 'Rejected' ? 'red' : r.action === 'Return' || r.action === 'MarkResurvey' ? 'orange' : 'blue',
                                children: (
                                  <div>
                                    <b>{REVIEW_ACTIONS.find((a) => a.action === r.action)?.label ?? (r.action === 'MarkResurvey' ? 'Đánh dấu khảo sát lại' : r.action)}</b>
                                    {r.fromStage && ` (${label('ReviewStage', r.fromStage)} → ${label('ReviewStage', r.toStage)})`} — {r.byUserName} — {fmtDateTime(r.at)}
                                    {r.reason && <div>Lý do: {r.reason}</div>}
                                  </div>
                                ),
                              }))}
                            />
                          ),
                        },
                        {
                          key: 'plates',
                          label: `Biển số (${plates.length})`,
                          children: (
                            <Timeline
                              items={plates.map((p) => ({
                                children: (
                                  <div>
                                    Biển <b>{p.plateNumber}</b>: {p.fromStatus ? `${label('PlateStatus', p.fromStatus)} → ` : ''}
                                    {label('PlateStatus', p.toStatus)} — {fmtDateTime(p.at)} {p.byUserName && `— ${p.byUserName}`}
                                    {p.note && <div>{p.note}</div>}
                                  </div>
                                ),
                              }))}
                            />
                          ),
                        },
                        {
                          key: 'audit',
                          label: 'Nhật ký đầy đủ',
                          children: <Link to={`/admin/audit?entityType=House&entityId=${h.id}`}>Mở nhật ký hệ thống của hồ sơ này</Link>,
                        },
                      ]}
                    />
                  ),
                },
              ]}
            />
          </Card>
        </Col>
        <Col xs={24} lg={9}>
          <Card size="small" title="Vị trí" style={{ marginBottom: 12 }}>
            {h.lng != null ? <BaseMap height={260} zoom={18} center={[h.lng, h.lat]} compact onMapCreated={(m) => (mapRef.current = m)} /> : <Empty description="Chưa có tọa độ" />}
          </Card>
          <Card
            size="small"
            title="Mã QR"
            extra={
              can('house.qr.print') && (
                <Space>
                  <Button size="small" icon={<PrinterOutlined />} onClick={() => postDownload('/houses/qr-labels', { ids: [h.id] }, 'tem-qr.pdf')}>
                    In tem
                  </Button>
                  <Button size="small" onClick={() => postDownload('/houses/plate-designs', { ids: [h.id] }, 'mau-bien.pdf')}>
                    Mẫu biển
                  </Button>
                </Space>
              )
            }
          >
            <Space align="start">
              {qr && <img src={qr} alt="Mã QR hồ sơ" width={140} height={140} />}
              <div style={{ fontSize: 12, wordBreak: 'break-all' }}>
                Quét mã để tra cứu thông tin công khai của số nhà:
                <br />
                <a href={h.qrUrl} target="_blank" rel="noreferrer">
                  {h.qrUrl}
                </a>
              </div>
            </Space>
          </Card>
        </Col>
      </Row>
    </div>
  )
}
