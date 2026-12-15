import React from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { Alert, App, Button, Card, Col, Form, Input, InputNumber, Modal, Row, Select, Space, Switch, Tag, Typography } from 'antd'
import { AimOutlined, BulbOutlined, SaveOutlined } from '@ant-design/icons'
import * as maplibregl from 'maplibre-gl'
import type { Map as MlMap } from 'maplibre-gl'
import { api, errCode, errMsg } from '../../api/client'
import { PageHeader } from '../../components/common'
import { BaseMap, setGeoJson } from '../../components/map/BaseMap'
import { useCatalog, useEnums, useHamlets, usePublicConfig, useStreetsLite } from '../../lib/meta'
import { fmtNum } from '../../lib/format'
import { useAuth } from '../../stores/auth'

interface Warning {
  code: string
  message: string
  severity: string
  relatedHouseId?: string
}

interface Suggestion {
  number: string
  reason: string
  alternatives: string[]
  prevNumber?: string
  nextNumber?: string
  isSub: boolean
  parity: string
  chainageM: number
  distanceM: number
  street: string
  streetId: string
}

/** HS-02 Lập / cập nhật hồ sơ số nhà. */
export default function HouseFormPage() {
  const { id } = useParams()
  const [sp] = useSearchParams()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message } = App.useApp()
  const can = useAuth((s) => s.can)
  const [form] = Form.useForm()
  const { options } = useEnums()
  const hamlets = useHamlets()
  const streets = useStreetsLite()
  const buildingTypes = useCatalog('building-types')
  const usage = useCatalog('usage-statuses')
  const { data: cfg } = usePublicConfig()
  const mapRef = React.useRef<MlMap | null>(null)
  const markerRef = React.useRef<maplibregl.Marker | null>(null)
  const [loc, setLoc] = React.useState<{ lng: number; lat: number; acc?: number; source: string } | null>(null)
  const [warnings, setWarnings] = React.useState<Warning[]>([])
  const [suggestion, setSuggestion] = React.useState<Suggestion | null>(null)
  const [nearest, setNearest] = React.useState<{ id: string; name: string; distanceM: number; parity: string }[]>([])
  const [saving, setSaving] = React.useState(false)
  const [fromSuggestion, setFromSuggestion] = React.useState(false)

  const existing = useQuery({
    queryKey: ['houses', 'detail', id],
    enabled: !!id,
    queryFn: async () => (await api.get(`/houses/${id}`)).data,
  })
  const h = existing.data

  React.useEffect(() => {
    if (!h) return
    form.setFieldsValue({ ...h, ownerIdNumber: h.ownerIdNumber, ownerPhone: h.ownerPhone })
    if (h.lng != null) setLoc({ lng: h.lng, lat: h.lat, acc: h.locationAccuracyM, source: h.locationSource ?? 'Map' })
  }, [h, form])

  // Prefill from query (?lng=&lat=&streetId= — "Lập hồ sơ tại đây" from the map).
  React.useEffect(() => {
    if (id) return
    const lng = Number(sp.get('lng'))
    const lat = Number(sp.get('lat'))
    if (lng && lat) setLoc({ lng, lat, source: 'Map' })
    if (sp.get('streetId')) form.setFieldValue('streetId', sp.get('streetId'))
    if (sp.get('hamletId')) form.setFieldValue('hamletId', sp.get('hamletId'))
  }, [id, sp, form])

  // Marker sync
  React.useEffect(() => {
    const map = mapRef.current
    if (!map || !loc) return
    if (!markerRef.current) {
      markerRef.current = new maplibregl.Marker({ color: '#d4380d', draggable: true }).setLngLat([loc.lng, loc.lat]).addTo(map)
      markerRef.current.on('dragend', () => {
        const p = markerRef.current!.getLngLat()
        setLoc({ lng: p.lng, lat: p.lat, source: 'Map' })
      })
    } else markerRef.current.setLngLat([loc.lng, loc.lat])
  }, [loc])

  // Nearest streets for the location (suggest the street from the point).
  React.useEffect(() => {
    if (!loc) return
    api
      .get('/streets/nearest', { params: { lng: loc.lng, lat: loc.lat, take: 4 } })
      .then((r) => {
        setNearest(r.data)
        if (!form.getFieldValue('streetId') && r.data[0] && r.data[0].distanceM < 80) form.setFieldValue('streetId', r.data[0].id)
        if (!form.getFieldValue('hamletId'))
          api.get('/admin-units/locate', { params: { lng: loc.lng, lat: loc.lat } }).then((h) => h.data?.id && form.setFieldValue('hamletId', h.data.id))
      })
      .catch(() => setNearest([]))
  }, [loc, form])

  // Live duplicate / parity check (Nhóm 4: cảnh báo ngay khi nhập).
  const streetId = Form.useWatch('streetId', form)
  const number = Form.useWatch('currentNumber', form)
  const side = Form.useWatch('side', form)
  React.useEffect(() => {
    if (!streetId || !number) {
      setWarnings([])
      return
    }
    const t = setTimeout(() => {
      api
        .post<Warning[]>('/houses/check-number', { houseId: id, streetId, number, side, lng: loc?.lng, lat: loc?.lat })
        .then((r) => setWarnings(r.data))
        .catch(() => undefined)
    }, 350)
    return () => clearTimeout(t)
  }, [streetId, number, side, loc, id])

  const onStyleReady = (map: MlMap) => {
    fetch('/api/v1/streets/geojson', { headers: { Authorization: `Bearer ${useAuth.getState().token}` } })
      .then((r) => r.json())
      .then((fc) => {
        if (!map.getStyle()) return
        setGeoJson(map, 'streets', fc)
        if (!map.getLayer('streets-line'))
          map.addLayer({ id: 'streets-line', type: 'line', source: 'streets', paint: { 'line-color': '#0b5cab', 'line-width': ['match', ['get', 'type'], 'Hem', 2, 4], 'line-opacity': 0.7 } })
        if (!map.getLayer('streets-label'))
          map.addLayer({
            id: 'streets-label',
            type: 'symbol',
            source: 'streets',
            layout: { 'symbol-placement': 'line', 'text-field': ['get', 'name'], 'text-size': 12, 'text-font': ['Open Sans Regular'] },
            paint: { 'text-color': '#0b3d91', 'text-halo-color': '#fff', 'text-halo-width': 1.5 },
          })
      })
      .catch(() => undefined)
  }

  const onMapCreated = (map: MlMap) => {
    mapRef.current = map
    map.on('click', (e) => setLoc({ lng: e.lngLat.lng, lat: e.lngLat.lat, source: 'Map' }))
    if (loc) map.jumpTo({ center: [loc.lng, loc.lat], zoom: 18 })
  }

  React.useEffect(() => {
    if (loc && mapRef.current && !mapRef.current.getBounds().contains([loc.lng, loc.lat])) mapRef.current.easeTo({ center: [loc.lng, loc.lat], zoom: 18 })
  }, [loc])

  const useGps = () => {
    if (!navigator.geolocation) return message.error('Trình duyệt không hỗ trợ định vị')
    navigator.geolocation.getCurrentPosition(
      (p) => {
        setLoc({ lng: p.coords.longitude, lat: p.coords.latitude, acc: p.coords.accuracy, source: 'Gps' })
        if (cfg && p.coords.accuracy > cfg.gpsAccuracyThresholdM) message.warning(`Độ chính xác GPS ${Math.round(p.coords.accuracy)} m — nên chờ tín hiệu tốt hơn hoặc chỉnh trên bản đồ`)
      },
      (e) => message.error('Không lấy được vị trí: ' + e.message),
      { enableHighAccuracy: true, timeout: 15000 },
    )
  }

  const suggest = async () => {
    try {
      const sid = form.getFieldValue('streetId')
      if (!loc) return message.warning('Chọn vị trí nhà trên bản đồ trước')
      const r = await api.post<Suggestion>(id ? `/houses/${id}/suggest-number` : '/houses/suggest-number', { streetId: sid, lng: loc.lng, lat: loc.lat })
      setSuggestion(r.data)
    } catch (e) {
      message.error(errMsg(e))
    }
  }

  const save = async (andSubmit = false) => {
    const v = await form.validateFields()
    setSaving(true)
    const body = {
      ...v,
      lng: loc?.lng,
      lat: loc?.lat,
      locationAccuracyM: loc?.acc,
      locationSource: loc?.source,
      version: h?.version,
      fromSuggestion,
    }
    try {
      const r = id ? await api.put(`/houses/${id}`, body) : await api.post('/houses', body)
      const ws: Warning[] = r.data.warnings ?? []
      if (ws.some((w) => w.code === 'DUPLICATE_NUMBER')) message.warning('Đã lưu, hồ sơ được gắn cờ cảnh báo trùng số')
      else message.success(id ? 'Đã cập nhật hồ sơ' : `Đã lập hồ sơ ${r.data.houseCode}`)
      if (andSubmit) await api.post('/houses/review', { ids: [r.data.id], action: 'Submit' })
      qc.invalidateQueries({ queryKey: ['houses'] })
      // HC-03: house created from an administrative dossier → link it and go back to the dossier.
      const dossierId = sp.get('dossierId')
      if (!id && dossierId) {
        await api.post(`/dossiers/${dossierId}/link-house`, { houseId: r.data.id })
        nav(`/dossiers/${dossierId}`)
        return
      }
      nav(`/houses/${r.data.id}`)
    } catch (e) {
      const code = errCode(e)
      if (code === 'CONCURRENCY_CONFLICT') {
        // Optimistic concurrency: show field-by-field differences and let the user choose which version to keep.
        const current = (e as { response?: { data?: { current?: Record<string, unknown> } } }).response?.data?.current ?? {}
        const diffs = Object.keys(v).filter((k) => (v[k] ?? '') !== (current[k] ?? '') && !String(v[k] ?? '').includes('*'))
        Modal.confirm({
          width: 640,
          title: 'Hồ sơ đã được người khác cập nhật',
          content: (
            <div>
              <p>Dữ liệu trên máy chủ đã thay đổi kể từ khi bạn mở hồ sơ. Các trường khác nhau:</p>
              <table style={{ width: '100%', fontSize: 13, borderCollapse: 'collapse' }}>
                <thead>
                  <tr>
                    <th style={{ textAlign: 'left' }}>Trường</th>
                    <th style={{ textAlign: 'left' }}>Trên máy chủ</th>
                    <th style={{ textAlign: 'left' }}>Của bạn</th>
                  </tr>
                </thead>
                <tbody>
                  {diffs.map((k) => (
                    <tr key={k}>
                      <td>{k}</td>
                      <td>{String(current[k] ?? '')}</td>
                      <td>
                        <b>{String(v[k] ?? '')}</b>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ),
          okText: 'Giữ dữ liệu của tôi',
          cancelText: 'Dùng dữ liệu máy chủ',
          onOk: async () => {
            try {
              await api.put(`/houses/${id}`, { ...body, version: current.version })
              message.success('Đã lưu dữ liệu của bạn')
              qc.invalidateQueries({ queryKey: ['houses'] })
              nav(`/houses/${id}`)
            } catch (err) {
              message.error(errMsg(err))
            }
          },
          onCancel: () => {
            existing.refetch().then((r) => form.setFieldsValue(r.data))
          },
        })
      } else if (code === 'HS_REASON_REQUIRED') {
        message.error(errMsg(e))
        form.scrollToField('reason')
      } else message.error(errMsg(e))
    } finally {
      setSaving(false)
    }
  }

  const locked = !!h && h.numberLocked
  const canEditNumber = !h || h.canEditNumber

  return (
    <div>
      <PageHeader
        title={id ? `Cập nhật hồ sơ ${h?.houseCode ?? ''}` : 'Lập hồ sơ số nhà'}
        sub={id ? h?.newAddress : 'Nhập thông tin hiện trạng, chọn vị trí trên bản đồ hoặc lấy GPS'}
        extra={
          <>
            <Button onClick={() => nav(-1)}>Hủy</Button>
            <Button icon={<SaveOutlined />} loading={saving} onClick={() => save(false)}>
              Lưu
            </Button>
            <Button type="primary" loading={saving} onClick={() => save(true)}>
              Lưu và chuyển kiểm tra
            </Button>
          </>
        }
      />
      {h?.needsResurvey && <Alert style={{ marginBottom: 12 }} type="warning" showIcon message="Hồ sơ đang được đánh dấu cần khảo sát lại" description={h.resurveyReason} />}
      <Row gutter={12}>
        <Col xs={24} lg={13}>
          <Card size="small">
            <Form form={form} layout="vertical" initialValues={{ needsPlate: true, numberStatus: 'HasNumber' }} requiredMark>
              <Row gutter={12}>
                <Col xs={24} md={12}>
                  <Form.Item name="hamletId" label="Khu phố" rules={[{ required: true, message: 'Chọn khu phố' }]}>
                    <Select options={hamlets.map((x) => ({ value: x.id, label: x.name }))} placeholder="Chọn khu phố" />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="streetId" label="Tuyến đường / hẻm" rules={[{ required: true, message: 'Chọn tuyến' }]} extra={nearest.length > 0 && 'Gần vị trí: ' + nearest.slice(0, 3).map((n) => `${n.name} (${Math.round(n.distanceM)} m)`).join(', ')}>
                    <Select showSearch optionFilterProp="label" placeholder="Chọn tuyến" options={(streets.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item
                    name="currentNumber"
                    label="Số nhà hiện tại"
                    extra={locked && (canEditNumber ? 'Đã quá hạn sửa — cần nhập lý do' : 'Đã khóa sửa số')}
                  >
                    <Input disabled={!canEditNumber} placeholder="VD: 15, 15A, 15/1" />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item label=" ">
                    <Button icon={<BulbOutlined />} onClick={suggest} block>
                      Gợi ý số
                    </Button>
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="side" label="Phía" extra={h?.suggestedSide && `Theo vị trí: ${h.suggestedSide === 'Odd' ? 'lẻ' : 'chẵn'}`}>
                    <Select allowClear options={options('Parity')} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="numberStatus" label="Trạng thái số">
                    <Select options={options('NumberStatus')} />
                  </Form.Item>
                </Col>
                {locked && (
                  <Col span={24}>
                    <Form.Item name="reason" label="Lý do điều chỉnh số (bắt buộc khi sửa số sau thời hạn khóa)">
                      <Input />
                    </Form.Item>
                  </Col>
                )}
                {suggestion && (
                  <Col span={24}>
                    <Alert
                      type="info"
                      showIcon
                      style={{ marginBottom: 12 }}
                      message={
                        <Space wrap>
                          <span>
                            Đề xuất số <b style={{ fontSize: 16 }}>{suggestion.number}</b> — {suggestion.street}
                          </span>
                          <Button
                            size="small"
                            type="primary"
                            disabled={!canEditNumber}
                            onClick={() => {
                              form.setFieldsValue({ currentNumber: suggestion.number, side: suggestion.parity, streetId: suggestion.streetId })
                              setFromSuggestion(true)
                            }}
                          >
                            Dùng số này
                          </Button>
                          {suggestion.alternatives.map((a) => (
                            <Tag key={a} style={{ cursor: 'pointer' }} onClick={() => form.setFieldsValue({ currentNumber: a })}>
                              {a}
                            </Tag>
                          ))}
                        </Space>
                      }
                      description={suggestion.reason}
                    />
                  </Col>
                )}
                {warnings.length > 0 && (
                  <Col span={24}>
                    {warnings.map((w) => (
                      <Alert
                        key={w.code}
                        style={{ marginBottom: 8 }}
                        type={w.severity === 'error' ? 'error' : 'warning'}
                        showIcon
                        message={w.message}
                        action={
                          w.relatedHouseId && (
                            <Button size="small" onClick={() => window.open(`/houses/${w.relatedHouseId}`, '_blank')}>
                              Xem hồ sơ trùng
                            </Button>
                          )
                        }
                      />
                    ))}
                  </Col>
                )}
                <Col xs={24} md={12}>
                  <Form.Item name="ownerName" label="Chủ hộ">
                    <Input />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="representativeName" label="Người đại diện">
                    <Input />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item
                    name="ownerIdNumber"
                    label="Số CCCD"
                    rules={[{ pattern: /^(\d{12}|.*\*.*)$/, message: 'CCCD gồm 12 chữ số' }]}
                    extra={h?.piiMasked && 'Đang che — để nguyên nếu không thay đổi, nhập lại toàn bộ nếu cần sửa'}
                  >
                    <Input maxLength={12} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="ownerPhone" label="Điện thoại" rules={[{ pattern: /^(0\d{9}|.*\*.*)$/, message: 'Số điện thoại 10 số, bắt đầu bằng 0' }]}>
                    <Input maxLength={10} />
                  </Form.Item>
                </Col>
                <Col span={24}>
                  <Form.Item name="oldAddress" label="Địa chỉ cũ">
                    <Input />
                  </Form.Item>
                </Col>
                <Col span={24}>
                  <Form.Item name="newAddress" label="Địa chỉ mới" extra="Để trống để hệ thống tự sinh: {Số nhà} {Tên đường}, {Khu phố}, {Phường}, {Tỉnh}">
                    <Input />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="positionType" label="Vị trí">
                    <Select allowClear options={options('PositionType')} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="householdCount" label="Số hộ">
                    <InputNumber min={0} style={{ width: '100%' }} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="floors" label="Số tầng">
                    <InputNumber min={0} max={200} style={{ width: '100%' }} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="needsPlate" label="Cần gắn biển" valuePropName="checked">
                    <Switch />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="landAreaM2" label="Diện tích đất (m²)">
                    <InputNumber min={0} style={{ width: '100%' }} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="floorAreaM2" label="Diện tích sàn (m²)">
                    <InputNumber min={0} style={{ width: '100%' }} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="buildingTypeId" label="Loại công trình">
                    <Select allowClear options={(buildingTypes.data ?? []).filter((b) => b.isActive).map((b) => ({ value: b.id, label: b.name }))} />
                  </Form.Item>
                </Col>
                <Col xs={12} md={6}>
                  <Form.Item name="usageStatusId" label="Hiện trạng sử dụng">
                    <Select allowClear options={(usage.data ?? []).filter((b) => b.isActive).map((b) => ({ value: b.id, label: b.name }))} />
                  </Form.Item>
                </Col>
                <Col span={24}>
                  <Form.Item name="notes" label="Ghi chú">
                    <Input.TextArea rows={2} />
                  </Form.Item>
                </Col>
              </Row>
            </Form>
          </Card>
        </Col>
        <Col xs={24} lg={11}>
          <Card
            size="small"
            title="Vị trí nhà"
            extra={
              <Button size="small" icon={<AimOutlined />} onClick={useGps}>
                Lấy GPS
              </Button>
            }
          >
            <BaseMap height={460} zoom={loc ? 18 : 15} center={loc ? [loc.lng, loc.lat] : undefined} onStyleReady={onStyleReady} onMapCreated={onMapCreated} />
            <Typography.Paragraph type="secondary" style={{ marginTop: 8, marginBottom: 0 }}>
              {loc ? (
                <>
                  Tọa độ: {loc.lat.toFixed(6)}, {loc.lng.toFixed(6)} {loc.acc != null && `— độ chính xác ${fmtNum(loc.acc)} m`} ({loc.source === 'Gps' ? 'GPS' : 'chọn trên bản đồ'}). Kéo
                  điểm đỏ để hiệu chỉnh.
                </>
              ) : (
                'Bấm vào bản đồ để đặt vị trí nhà, hoặc dùng "Lấy GPS".'
              )}
            </Typography.Paragraph>
            {!can('house.location.edit') && id && <Alert type="info" showIcon message="Bạn không có quyền hiệu chỉnh vị trí hồ sơ đã lập" />}
          </Card>
        </Col>
      </Row>
    </div>
  )
}
