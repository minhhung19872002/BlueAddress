# Tài liệu API

- **OpenAPI**: `docs/openapi.json` (sinh từ hệ thống đang chạy, `python tools/docs-gen/gen_docs.py`); giao diện thử: `https://<máy chủ>/api/docs`.
- **Postman**: `docs/BlueAddress.postman_collection.json` (biến `baseUrl`, `token`, `apiKey`, `clientId`, `clientSecret`).
- Dữ liệu JSON UTF-8 (Unicode dựng sẵn NFC, TCVN 6909:2001); thời gian ISO-8601 UTC; enum dạng chuỗi tiếng Anh, nhãn tiếng Việt ở `GET /api/v1/meta/enums`.

## 1. API nội bộ `/api/v1` (web, app di động)

### Xác thực (QT-01)
```http
POST /api/v1/auth/login
X-BA-Client: mobile
Content-Type: application/json

{ "username": "diachinh", "password": "…", "device": "Pixel 7" }
```
```json
{ "accessToken": "eyJ…", "accessExpiresAt": "2026-12-15T10:15:00Z", "refreshToken": "…", "refreshExpiresAt": "…", "mustChangePassword": false }
```
- Gọi API: `Authorization: Bearer <accessToken>`.
- Làm mới: `POST /api/v1/auth/refresh` — web dùng cookie HttpOnly + header `X-BA-Client` (chống CSRF); app gửi `refreshToken` trong body. Refresh token xoay vòng; dùng lại token cũ → thu hồi cả chuỗi phiên.
- Quyền kiểm tra theo từng endpoint (`MA_TRAN_PHAN_QUYEN.md`) và phạm vi dữ liệu theo địa bàn của người dùng (QT-06).

### Nhóm chính
| Nhóm | Endpoint tiêu biểu |
|---|---|
| Hồ sơ nhà (HS) | `GET /houses` (lọc, phân trang), `GET /houses/{id}`, `POST /houses`, `PUT /houses/{id}`, `POST /houses/review`, `POST /houses/check-number`, `POST /houses/suggest-number`, `GET /houses/{id}/history`, `POST /houses/{id}/photos`, `GET /houses/{id}/pii` (ghi nhật ký), `GET /houses/export`, `GET /houses/export.geojson` |
| Danh mục (DM) | `/admin-units`, `/admin-units/locate`, `/streets`, `/streets/nearest`, `/streets/geojson`, `/streets/import-geojson`, `/catalogs/*`, `/imports/*`, `/street-reconcile` |
| Bản đồ (BD) | `/houses/map`, `/map/nearby`, `/map/zones`, `/map/route`, `/map/choropleth`, `/map/export?layer=&format=geojson|kml` |
| Quy tắc, phương án | `/warnings`, `/warnings/run`, `/warnings/handle`, `/plans/*` |
| Hiện trường (KS, TC, BS) | `/campaigns`, `/tasks`, `/plates`, `/plates/{id}/install`, `/mobile/bootstrap`, `/mobile/houses?since=&after=` |
| Báo cáo | `/reports/dashboard`, `/reports`, `/reports/{key}`, `/reports/{key}/export` |
| Hồ sơ hành chính | `/dossiers/*` (luồng 7 bước `advance/reject/reopen`, `receipt.pdf`, `certificate.pdf`, `sign`, `signature`) |
| Hệ thống | `/users`, `/roles`, `/settings`, `/audit-logs`, `/notifications`, `/backups`, `/system/status`, `/api-clients` |
| Công khai | `/public/*` (không đăng nhập, rate limit, chỉ 9 trường không PII) |

### Ghi từ app ngoại tuyến (DD-06)
Mọi yêu cầu ghi có thể kèm `Idempotency-Key: <uuid>`; gửi lại cùng khóa trả cùng kết quả, không tạo bản ghi trùng.
Xung đột phiên bản (`version` = `xmin`) trả **409** `CONCURRENCY_CONFLICT` kèm `current` để app/web cho người dùng chọn.

### Mã lỗi (RFC 7807 ProblemDetails)
```json
{ "type": "https://blueaddress.vn/errors/HS_NUMBER_LOCKED", "title": "Đã quá thời hạn sửa số nhà…", "status": 400, "code": "HS_NUMBER_LOCKED", "traceId": "…" }
```
| HTTP | Ý nghĩa |
|---|---|
| 400 | Dữ liệu không hợp lệ / vi phạm nghiệp vụ (`code` cụ thể, `errors` theo trường) |
| 401 | Chưa đăng nhập / token hết hạn |
| 403 | Không có quyền hoặc ngoài phạm vi dữ liệu |
| 404 | Không tìm thấy |
| 409 | Xung đột phiên bản, trùng dữ liệu, trạng thái không cho phép |
| 429 | Vượt giới hạn tần suất |
| 500 | Lỗi hệ thống (không lộ chi tiết; tra `traceId` trong log) |

## 2. API tích hợp LGSP / CSDL quốc gia về dân cư `/api/integration/v1` (§18)

Khóa cấp tại **Quản trị → API tích hợp LGSP**. Mỗi khóa có phạm vi (scope):

| Scope | Cho phép |
|---|---|
| `addresses.read` | `GET addresses`, `GET addresses/{houseCode}`, `POST address-lookup` |
| `streets.read` | `GET streets` |
| `admin-units.read` | `GET admin-units` |
| `changes.read` | `GET changes` |

### Xác thực
**Cách 1 — API key**: header `X-Api-Key: <client_id>.<client_secret>`.

**Cách 2 — OAuth2 client credentials**:
```bash
curl -X POST https://<máy chủ>/api/integration/v1/oauth/token \
  -d grant_type=client_credentials -d client_id=lgsp-xxxx -d client_secret=…
```
```json
{ "access_token": "eyJ…", "token_type": "Bearer", "expires_in": 3600, "scope": "addresses.read streets.read" }
```
Sau đó: `Authorization: Bearer <access_token>`. Giới hạn 600 yêu cầu/phút/khóa; mọi lời gọi ghi nhật ký.

### Dịch vụ
| Phương thức | Đường dẫn | Tham số |
|---|---|---|
| GET | `addresses` | `communeCode`, `hamletCode`, `updatedSince` (ISO-8601), `page`, `pageSize` (mặc định 100, ≤ 500) |
| GET | `addresses/{houseCode}` | mã định danh số nhà |
| POST | `address-lookup` | body `{ "address": "15 Hùng Vương, Tân An" }` → tối đa 20 địa chỉ khớp |
| GET | `streets` | `communeCode` |
| GET | `admin-units` | — |
| GET | `changes` | `since` (bắt buộc), `limit` (≤ 1000) → `{ items, nextSince }`; gọi lặp với `since = nextSince` để đồng bộ |

### `NationalAddressDto` — định dạng chia sẻ (Công văn 9537/BXD-QLN)
> **Cần cập nhật theo đặc tả chính thức khi có** (ghi chú tại `IntegrationService.cs`).

```json
{
  "addressId": "TANAN-000001",
  "houseNumber": "1",
  "streetCode": "D01", "streetName": "Hùng Vương",
  "hamletCode": "TANAN-KP5", "hamletName": "Khu phố 5",
  "communeCode": "TANAN", "communeName": "Phường Tân An",
  "provinceCode": "72", "provinceName": "Tỉnh Tây Ninh",
  "fullAddress": "1 Hùng Vương, Khu phố 5, Phường Tân An, Tỉnh Tây Ninh",
  "latitude": 10.5301272, "longitude": 106.403063, "coordinateSystem": "EPSG:4326",
  "numberStatus": "HasNumber", "reviewStage": "Approved",
  "effectiveDate": "2026-11-02", "updatedAt": "2026-12-01T03:20:00Z"
}
```
Không có trường thông tin cá nhân (chủ hộ, CCCD, SĐT).

### Ví dụ đồng bộ biến động
```bash
curl -H "X-Api-Key: $KEY" "https://<máy chủ>/api/integration/v1/changes?since=2026-12-01T00:00:00Z&limit=500"
```
```json
{ "items": [ { "addressId": "TANAN-000105", "changeType": "Change", "oldNumber": "183", "newNumber": "185",
  "oldAddress": "183 Hùng Vương, …", "newAddress": "185 Hùng Vương, …", "decisionNo": "12/QĐ-UBND",
  "effectiveDate": "2026-12-05", "changedAt": "2026-12-05T02:10:00Z" } ],
  "nextSince": "2026-12-05T02:10:00Z" }
```

### Lỗi
| HTTP | Mã | Ý nghĩa |
|---|---|---|
| 400 | `unsupported_grant_type` | `grant_type` khác `client_credentials` |
| 401 | `invalid_client` (OAuth) / không có nội dung (API key) | Sai khóa, khóa đã ngừng hoặc bị đổi |
| 403 | `type` …/`SCOPE_REQUIRED` | Khóa không có phạm vi cho dịch vụ |
| 404 | `NOT_FOUND` | Không có mã định danh |
| 429 | — | Vượt 600 yêu cầu/phút |
